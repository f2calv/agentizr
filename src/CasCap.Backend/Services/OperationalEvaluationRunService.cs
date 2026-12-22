using CasCap.AgentRuntime.Contracts.V1;
using CasCap.AgentRuntime.Contracts.V1.Constants;
using Microsoft.EntityFrameworkCore;
using System.Data.Common;
using Status = CasCap.AgentRuntime.Contracts.V1.Constants.EvaluationExecutionStatus;

namespace CasCap.Services;

/// <summary>Scoped connected execution for assigned app administrators and authenticated machine callers.</summary>
public sealed class OperationalEvaluationRunService
{
    private readonly TimeProvider _clock;
    private readonly ITenantContext _tenant;
    private readonly IActorContext _actor;
    private readonly OperationalEvaluationPreviewService _previews;
    private readonly AgentDefinitionComparisonService _comparisons;
    private readonly EvaluationEvidenceService _evidence;

    internal OperationalEvaluationRunService(
        TimeProvider timeProvider,
        ITenantContext tenant,
        IActorContext actor,
        OperationalEvaluationPreviewService previews,
        AgentDefinitionComparisonService comparisons,
        EvaluationEvidenceService evidence)
        => (_clock, _tenant, _actor, _previews, _comparisons, _evidence) =
            (timeProvider, tenant, actor, previews, comparisons, evidence);

    /// <summary>Return only the shared reviewed catalog descriptors.</summary>
    public IReadOnlyList<EvaluationSuiteResponse> List() => _previews.List();

    /// <summary>A missing definition is distinct from an invalid request or blocked preview.</summary>
    public Task<(EvaluationPreview? Preview, bool Missing)> PreviewAsync(
        string agentName, bool administration, EvaluationRequest request, CancellationToken token) =>
        _previews.PreviewAsync(Scope(agentName), Owner(administration), request, token);

    /// <summary>Request a cooperative stop for the authenticated owner, never a caller-supplied actor.</summary>
    public Task<bool> CancelAsync(string agentName, bool administration, string runId, CancellationToken token) =>
        _evidence.CancelAsync(Scope(agentName), Owner(administration), runId, token);

    /// <summary>Return a rejection status before streaming, or 200 after the connected lifecycle has been written.</summary>
    public async Task<int> RunAsync(
        string agentName,
        bool administration,
        RunEvaluationRequest run,
        Func<EvaluationEvent, CancellationToken, Task> emit,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (run?.Request is null || string.IsNullOrWhiteSpace(run.PreviewDigest))
            return StatusCodes.Status400BadRequest;
        var scope = Scope(agentName);
        var owner = Owner(administration);
        OperationalEvaluationPreviewService.Plan? plan;
        EvaluationReservation? reservation;
        try
        {
            plan = await _previews.RevalidateAsync(scope, owner, run, token);
            if (plan is null)
                return StatusCodes.Status409Conflict;
            if (!_evidence.CanClaim)
                return StatusCodes.Status503ServiceUnavailable;
            reservation = await _evidence.AcceptAsync(scope, owner, plan.Preview, run.Request.Selection.Kind,
                run.Request.Retention, token);
            if (reservation is null)
                return StatusCodes.Status409Conflict;
        }
        catch (KeyNotFoundException)
        {
            return StatusCodes.Status404NotFound;
        }
        catch (Exception ex) when (Unavailable(ex))
        {
            return StatusCodes.Status503ServiceUnavailable;
        }
        var projection = await ExecuteAsync(reservation, plan, emit, token);
        if (token.IsCancellationRequested)
            projection = projection with { ExecutionStatus = Status.Interrupted };
        // Finalization must survive a closed request; the store only updates the original pending reservation.
        var report = await _evidence.CompleteAsync(reservation, projection, CancellationToken.None);
        if (!token.IsCancellationRequested && report.ExecutionStatus != Status.Interrupted)
            await emit(Event(reservation, EvaluationEventType.Terminal, report.ExecutionStatus, report), token);
        return StatusCodes.Status200OK;
    }

    private async Task<OperationalEvaluationProjection> ExecuteAsync(
        EvaluationReservation reservation,
        OperationalEvaluationPreviewService.Plan plan,
        Func<EvaluationEvent, CancellationToken, Task> emit,
        CancellationToken token)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        var status = Status.Cancelled;
        async Task<bool> CanDispatchAsync(CancellationToken cancellationToken)
        {
            if (await DispatchStopReasonAsync(reservation, cancellationToken) is not { } reason)
                return true;
            if (reason != Status.Cancelled)
                status = reason;
            await stop.CancelAsync();
            return false;
        }

        try
        {
            await emit(Event(reservation, EvaluationEventType.RunAccepted, Status.Accepted), token);
            await emit(Event(reservation, EvaluationEventType.Progress, Status.Running), token);
            if (!await CanDispatchAsync(token))
                return new(status, [], [], null);
            var limits = reservation.Admission.Limits;
            var guard = new OperationalEvaluationDispatch(limits.MaxRetries, CanDispatchAsync, limits.MaxAudioUnits);
            var work = _comparisons.RunConnectedAsync(new(plan.Execution, reservation.ExecutionDeadline), guard, stop.Token);
            await MonitorAsync(work, reservation, CanDispatchAsync, emit, stop, token);
            if (await work is not { } completed)
                return new(Status.Partial, [], [], null);
            var projection = OperationalEvaluationReport.Project(completed.Report, completed.Attempts, guard.Retries, guard.AudioUnits);
            if (stop.IsCancellationRequested || !await CanDispatchAsync(token))
                return projection with { ExecutionStatus = status };
            return guard.Refused ? projection with { ExecutionStatus = Status.Partial } : projection;
        }
        catch (Exception ex) when (token.IsCancellationRequested || ex is IOException)
        {
            return new(Status.Interrupted, [], [], null);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            return new(status, [], [], null);
        }
        catch (Exception ex) when (Unavailable(ex) || ex is InvalidOperationException or HttpRequestException
            or NotSupportedException or OperationCanceledException or System.ClientModel.ClientResultException or Azure.RequestFailedException)
        {
            return new(Status.Unavailable, [], [], null);
        }
    }

    private async Task<string?> DispatchStopReasonAsync(EvaluationReservation reservation, CancellationToken token)
    {
        try
        {
            if (await _evidence.CanDispatchAsync(reservation, token))
                return null;
            return _clock.GetUtcNow() >= reservation.ExecutionDeadline ? Status.Partial : Status.Cancelled;
        }
        catch (Exception ex) when (Unavailable(ex))
        {
            return Status.Unavailable;
        }
    }

    private async Task MonitorAsync(
        Task work,
        EvaluationReservation reservation,
        Func<CancellationToken, Task<bool>> canDispatch,
        Func<EvaluationEvent, CancellationToken, Task> emit,
        CancellationTokenSource stop,
        CancellationToken token
    )
    {
        using var watch = CancellationTokenSource.CreateLinkedTokenSource(token);
        try
        {
            while (!work.IsCompleted && !stop.IsCancellationRequested)
            {
                var tick = Task.Delay(TimeSpan.FromSeconds(1), _clock, watch.Token);
                if (await Task.WhenAny(work, tick) == work || !await canDispatch(stop.Token))
                    break;
                await emit(Event(reservation, EvaluationEventType.Progress, Status.Running), token);
            }
        }
        finally
        {
            await watch.CancelAsync();
            if (!work.IsCompleted)
                await stop.CancelAsync();
            await work.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private EvaluationEvent Event(EvaluationReservation run, string name, string status, EvaluationEvidence? report = null) =>
        new()
        {
            Event = name,
            RunId = run.RunId,
            ExecutionStatus = status,
            Stage = status == Status.Running ? "comparison" : status,
            ElapsedMilliseconds = Math.Max(0, (long)(_clock.GetUtcNow() - run.AcceptedAt).TotalMilliseconds),
            RetentionStatus = report?.RetentionStatus ?? (run.ExpiresAt is null
                ? EvaluationRetentionStatus.NotRequested : EvaluationRetentionStatus.Pending),
            Report = report,
        };

    private EvaluationScope Scope(string agentName) => new(_tenant.TenantId, _tenant.TenantId, agentName);

    private string Owner(bool administration) => EvaluationApproval.Digest(new { _actor.ActorId, administration });

    private static bool Unavailable(Exception error) => error is DbException or DbUpdateException or TimeoutException;
}

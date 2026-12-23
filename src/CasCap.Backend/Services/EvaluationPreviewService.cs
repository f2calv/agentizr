using CasCap.AgentRuntime.Contracts.V1;
using System.Text.Json;

namespace CasCap.Services;

/// <summary>Issues approval only after a complete, scoped no-inference plan.</summary>
internal sealed class EvaluationPreviewService(EvaluationComparisonPlanner planner, EvaluationApproval approval,
    ITenantContext tenant, IActorContext actor, TimeProvider clock, IOptions<EvaluationComparisonOptions> options)
{
    private string Scope<T>(string agentName, bool administration, T request) =>
        EvaluationApproval.Digest(new { tenant.TenantId, actor.ActorId, agentName, administration, request });

    /// <summary>Only a fully supported selection can receive approval for the scoped plan.</summary>
    internal async Task<(ExperimentPreview? Preview, string? Error, bool Unsupported)> PreviewExperimentAsync(
        string agentName, bool administration, ExperimentRequest request, CancellationToken token)
    {
        if (request is null)
            return (null, "Invalid experiment request.", false);
        if (request.InspectSyntheticAnswers && (administration || !options.Value.AllowSyntheticAnswerInspection
            || request.Factor?.Kind != ExperimentFactor.Instructions))
            return (null, "Answer inspection requires an enabled synthetic machine draft.", false);
        try
        {
            var resolved = await planner.ResolveExperimentAsync(agentName, request, token);
            if (resolved is null)
                return (null, null, false);
            if (!resolved.Preview.Ready || resolved.Execution is null)
                return (resolved.Preview, null, true);
            var expiry = clock.GetUtcNow().AddSeconds(options.Value.ApprovalSeconds);
            var digest = approval.Create(Scope(agentName, administration, request), resolved.Execution.Fingerprint, expiry);
            return (resolved.Preview with { PreviewDigest = digest, ExpiresAt = expiry }, null, false);
        }
        catch (ValidationException ex)
        {
            return (null, ex.Message, false);
        }
        catch (Exception ex) when (ex is ArgumentException or JsonException or OverflowException)
        {
            return (null, "Invalid experiment inputs or tool bindings.", false);
        }
        catch (Exception ex) when (ex is NotSupportedException or OptionsValidationException or HttpRequestException)
        {
            return (null, "Experiment configuration unavailable.", true);
        }
    }

    /// <summary>Recheck scope before resolving tools, then verify effective conditions and expiry.</summary>
    internal async Task<(Approved Plan, ExperimentPreview Preview)?> RevalidateExperimentAsync(
        string agentName, bool administration, RunExperimentRequest run, CancellationToken token)
    {
        if (approval.Read(run.PreviewDigest, Scope(agentName, administration, run.Request)) is not { } proof)
            return null;
        var resolved = await planner.ResolveExperimentAsync(agentName, run.Request, token)
            ?? throw new KeyNotFoundException("A scoped experiment revision is no longer available.");
        if (!resolved.Preview.Ready || resolved.Execution is not { } execution
            || execution.Fingerprint != proof.Plan || proof.ExpiresAt <= clock.GetUtcNow())
            return null;
        return (new(execution, proof.ExpiresAt), resolved.Preview);
    }

    internal async Task<(ComparisonPreview? Preview, string? Error, bool Unsupported)> PreviewAsync(
        string agentName, bool administration, ComparisonRequest request, CancellationToken token)
    {
        try
        {
            var resolved = await planner.ResolveAsync(agentName, request, token);
            if (resolved is null)
                return (null, null, false);
            var expiry = clock.GetUtcNow().AddSeconds(options.Value.ApprovalSeconds);
            var digest = approval.Create(Scope(agentName, administration, request), resolved.Fingerprint, expiry);
            return (new(digest, expiry, resolved.Plan), null, false);
        }
        catch (ValidationException ex)
        {
            return (null, ex.Message, false);
        }
        catch (Exception ex) when (ex is ArgumentException or JsonException or OverflowException)
        {
            return (null, "Invalid comparison inputs or tool bindings.", false);
        }
        catch (Exception ex) when (ex is NotSupportedException or OptionsValidationException or HttpRequestException)
        {
            return (null, null, true);
        }
    }

    internal sealed record Approved(EvaluationComparisonPlanner.Resolution Resolution, DateTimeOffset ExpiresAt)
    {
        internal EvaluationBudget StartBudget(TimeProvider time, CancellationToken token, CancellationToken stop = default)
        {
            var remaining = ExpiresAt - time.GetUtcNow();
            if (remaining <= TimeSpan.Zero)
                throw new TimeoutException("Comparison approval expired.");
            var plan = Resolution.Plan;
            var ceiling = TimeSpan.FromSeconds(plan.MaximumElapsedSeconds);
            return new(plan.MaximumProviderRequests, remaining < ceiling ? remaining : ceiling,
                plan.MaximumEstimatedSpend, time, token, stop);
        }
    }

    internal async Task<Approved?> RevalidateAsync(
        string agentName, bool administration, ComparisonRequest request, string digest, CancellationToken token)
    {
        if (approval.Read(digest, Scope(agentName, administration, request)) is not { } proof)
            return null;
        var resolved = await planner.ResolveAsync(agentName, request, token);
        if (resolved is null)
            throw new KeyNotFoundException("A scoped comparison revision is no longer available.");
        return resolved.Fingerprint == proof.Plan && proof.ExpiresAt > clock.GetUtcNow()
            ? new(resolved, proof.ExpiresAt) : null;
    }
}

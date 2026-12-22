using CasCap.AgentRuntime.Contracts.V1;
using System.Text.Json;

namespace CasCap.Services;

/// <summary>Issues approval only after a complete, scoped no-inference plan.</summary>
internal sealed class EvaluationPreviewService(EvaluationComparisonPlanner planner, EvaluationApproval approval,
    ITenantContext tenant, IActorContext actor, TimeProvider clock, IOptions<EvaluationComparisonOptions> options)
{
    private string Scope(string agentName, bool administration, ComparisonRequest request) =>
        EvaluationApproval.Digest(new { tenant.TenantId, actor.ActorId, agentName, administration, request });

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

using CasCap.AgentRuntime.Contracts.V1;
using CasCap.AgentRuntime.Contracts.V1.Constants;
using Microsoft.AspNetCore.WebUtilities;
using System.Text.Json;
using static CasCap.Services.EvaluationApproval;

namespace CasCap.Services;

/// <summary>Resolves the catalog and current scoped definitions without opening an inference client.</summary>
internal sealed class OperationalEvaluationPreviewService(
    IOptions<OperationalEvaluationOptions> operational,
    IOptions<EvaluationComparisonOptions> comparison,
    TimeProvider timeProvider,
    IApprovedEvaluationSuiteCatalog catalog,
    EvaluationComparisonPlanner planner,
    EvaluationApproval approval)
{
    /// <summary>Private execution inputs paired with their redacted preview.</summary>
    internal sealed record Plan(EvaluationPreview Preview, EvaluationComparisonPlanner.Resolution Execution, string Fingerprint);

    /// <summary>List reviewed descriptors without exposing pack contents.</summary>
    internal IReadOnlyList<EvaluationSuiteResponse> List() => catalog.List();

    /// <summary>Only a fully resolved plan receives a scoped, expiring proof.</summary>
    internal async Task<(EvaluationPreview? Preview, bool Missing)> PreviewAsync(
        EvaluationScope scope, string owner, EvaluationRequest request, CancellationToken token)
    {
        try
        {
            var suite = ResolveSuite(request);
            try
            {
                var plan = await ResolveAsync(scope, request, suite, token);
                if (plan is null)
                    return (null, true);
                if (request.Retention && !operational.Value.HistoryEnabled)
                    return (plan.Preview with { Ready = false, UnsupportedReasons = ["historyDisabled"] }, false);
                var expiry = timeProvider.GetUtcNow().AddSeconds(comparison.Value.ApprovalSeconds);
                return (plan.Preview with
                {
                    PreviewDigest = approval.Create(Binding(scope, owner, request), plan.Fingerprint, expiry),
                    ExpiresAt = expiry,
                }, false);
            }
            catch (Exception ex) when (ex is NotSupportedException or OptionsValidationException or HttpRequestException)
            {
                return (new()
                {
                    Ready = false,
                    Budget = request.Limits,
                    UnsupportedReasons = ["providerOrPricingUnavailable"],
                    Conditions = Conditions(request, suite, null),
                }, false);
            }
        }
        catch (Exception ex) when (Invalid(ex))
        {
            return (null, false);
        }
    }

    /// <summary>Authenticate the request before any resolution, then compare the exact fresh fingerprint.</summary>
    internal async Task<Plan?> RevalidateAsync(
        EvaluationScope scope, string owner, RunEvaluationRequest run, CancellationToken token)
    {
        try
        {
            var request = run.Request;
            if (approval.Read(run.PreviewDigest, Binding(scope, owner, request)) is not { } proof
                || WebEncoders.Base64UrlEncode(WebEncoders.Base64UrlDecode(run.PreviewDigest)) != run.PreviewDigest
                || request.Retention && !operational.Value.HistoryEnabled)
                return null;
            var plan = await ResolveAsync(scope, request, ResolveSuite(request), token)
                ?? throw new KeyNotFoundException("A scoped definition is no longer available.");
            if (proof.Plan != plan.Fingerprint || proof.ExpiresAt <= timeProvider.GetUtcNow())
                return null;
            return plan with { Preview = plan.Preview with { PreviewDigest = run.PreviewDigest, ExpiresAt = proof.ExpiresAt } };
        }
        catch (Exception ex) when (Invalid(ex) || ex is NotSupportedException or OptionsValidationException or HttpRequestException or FormatException)
        {
            return null;
        }
    }

    private static string Binding(EvaluationScope scope, string owner, EvaluationRequest request) =>
        Digest(new { operation = "operational-v1", scope, owner, request });

    private static bool Invalid(Exception ex) => ex is ValidationException or ArgumentException or JsonException or OverflowException;

    private ApprovedEvaluationSuite ResolveSuite(EvaluationRequest request)
    {
        if (request is null || !EvaluationRedaction.Safe(request.Limits)
            || !EvaluationRedaction.Id(request.BaselineVersion) || !EvaluationRedaction.Id(request.CandidateVersion))
            throw new ValidationException("Invalid operational comparison.");
        return catalog.Resolve(request);
    }

    private async Task<Plan?> ResolveAsync(
        EvaluationScope scope, EvaluationRequest request, ApprovedEvaluationSuite suite, CancellationToken token)
    {
        var limits = request.Limits;
        var replay = request.Modality == EvaluationModality.Chat ? null : RealtimeTextEvaluationAdapter.Create(request, suite);
        var execution = await planner.ResolveAsync(scope.AgentName, new(request.BaselineVersion, request.CandidateVersion,
            suite.Pack, new(limits.MaxRequests, limits.MaxElapsedSeconds, limits.MaxEstimatedSpend, limits.Currency),
            suite.TrialsPerCase, request.ProfileId), token, fixtureOnly: true, replay: replay);
        if (execution is null)
            return null;
        var preview = new EvaluationPreview
        {
            Ready = true,
            Budget = limits with
            {
                MaxElapsedSeconds = execution.Plan.MaximumElapsedSeconds,
                MaxEstimatedSpend = execution.Plan.MaximumEstimatedSpend,
                MaxRequests = execution.Plan.MaximumProviderRequests,
                MaxAudioUnits = replay?.AudioUnits ?? 0,
                MaxRetries = replay is null ? limits.MaxRetries : 0,
            },
            Conditions = Conditions(request, suite, execution),
            PricingAssumptions = replay is null ? execution.Plan.PricingAssumptions
                : ["Offline replay uses no billable model calls. Audio includes preparation, input and transcription."],
            UnsupportedReasons = [],
        };
        var retentionDays = request.Retention ? operational.Value.RetentionDays : 0;
        return new(preview, execution, Digest(new { execution.Fingerprint, preview, suite.Descriptor, retentionDays }));
    }

    private EvaluationConditions Conditions(
        EvaluationRequest request, ApprovedEvaluationSuite suite, EvaluationComparisonPlanner.Resolution? execution)
    {
        var plan = execution?.Plan;
        var differences = plan is null ? ["unresolved"] : EvaluationPairMatcher.Differences(plan.Conditions[0],
            plan.Conditions[1], plan.PackDigest, plan.PackDigest, suite.FixtureDigest, suite.FixtureDigest);
        var prices = plan?.PricingRevision.Split(',').Distinct(StringComparer.Ordinal).ToArray();
        return EvaluationRedaction.Normalize(new()
        {
            SuiteId = suite.Descriptor.SuiteId,
            SuiteRevision = suite.Descriptor.SuiteRevision,
            SelectedCaseIds = [.. suite.Pack.Cases.Select(c => c.Id)],
            FixtureDigest = suite.FixtureDigest,
            GraderRevision = suite.Descriptor.GraderRevision,
            Modality = request.Modality,
            EvidenceOrigin = EvaluationReportBuilder.Origin(request.Modality, request.Modality == EvaluationModality.Chat
                ? operational.Value.ScriptedChatEnabled : request.ProfileId == RealtimeTextEvaluationAdapter.Profile),
            Baseline = Definition(request.BaselineVersion, plan?.Conditions[0], execution?.Revisions[0]),
            Candidate = Definition(request.CandidateVersion, plan?.Conditions[1], execution?.Revisions[1]),
            ProfileId = request.ProfileId,
            PricingRevision = prices is [var price] ? price : prices is null ? null : Digest(prices),
            Compatible = differences.Count == 0,
            ConditionDifferences = differences,
        }) ?? throw new ValidationException("Unsafe comparison identity.");
    }

    private static EvaluationDefinitionConditions Definition(string version, ComparisonPreview.Condition? condition,
        EvaluationComparisonPlanner.Revision? revision) =>
        new()
        {
            Version = version,
            Provider = condition?.Provider,
            Model = condition?.Model,
            ModelRevision = condition?.ModelRevision,
            SettingsDigest = condition?.SettingsDigest,
            ToolCatalogDigest = condition?.ToolSurfaceDigest,
            RealtimeInstructionsDigest = revision is { ChatProfile: null } ? Digest(revision.Definition.Agent.Instructions) : null,
        };
}

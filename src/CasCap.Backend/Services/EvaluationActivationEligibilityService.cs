using CasCap.AgentRuntime.Contracts.V1;
using CasCap.AgentRuntime.Contracts.V1.Constants;
using CasCap.Entities;
using Microsoft.EntityFrameworkCore;
using Pair = CasCap.AgentRuntime.Contracts.V1.Constants.EvaluationPairClassification;
using Verdict = CasCap.AgentRuntime.Contracts.V1.Constants.EvaluationVerdict;

namespace CasCap.Services;

/// <summary>Read-only app-scoped review. Activation repeats the same checks using the pointer transaction.</summary>
public sealed class EvaluationActivationEligibilityService
{
    private readonly ITenantContext _tenant;
    private readonly IAgentDefinitionAdministrationStore _definitions;
    private readonly EvaluationActivationPolicyProjectionService _projection;

    /// <summary>Uses the assigned app, not an identifier from a request body.</summary>
    internal EvaluationActivationEligibilityService(ITenantContext tenant, IAgentDefinitionAdministrationStore definitions,
        EvaluationActivationPolicyProjectionService projection) =>
        (_tenant, _definitions, _projection) = (tenant, definitions, projection);

    /// <summary>Returns the applied version, including an explicit removal.</summary>
    public async Task<ActivationPolicyState> GetPolicyAsync(string agentName, CancellationToken token)
    {
        if (_projection.Factory is not { } factory)
            return new() { Configured = false, PolicyVersion = null };
        await using var db = await factory.CreateDbContextAsync(token);
        return (await EvaluationActivationPolicyProjectionService.ReadAsync(db, Scope(agentName), _projection, token)).State;
    }

    /// <summary>Returns advisory eligibility or null when the scoped candidate does not exist.</summary>
    public async Task<ActivationEligibility?> GetEligibilityAsync(string agentName, string candidateVersion, CancellationToken token)
    {
        if (await _definitions.GetVersionAsync(agentName, candidateVersion, token) is null)
            return null;
        var active = (await _definitions.GetActiveAsync(agentName, token))?.Definition.Version;
        if (_projection.Factory is not { } factory)
            return new()
            {
                CandidateVersion = candidateVersion,
                ObservedActiveVersion = active,
                PolicyVersion = null,
                Eligible = true,
                Requirements = []
            };
        await using var db = await factory.CreateDbContextAsync(token);
        return (await EvaluateAsync(db, Scope(agentName), candidateVersion, active, _projection, _projection.Clock, token)).Review;
    }

    private EvaluationScope Scope(string agentName) => new(_tenant.TenantId, _tenant.TenantId, agentName);

    /// <summary>Keep server-selected evidence references and decision time off the public response.</summary>
    internal sealed record Decision(ActivationEligibility Review, List<string> RunIds, string? Failure, DateTimeOffset At);

    /// <summary>Use admission order even for a newer run that never produced retained evidence.</summary>
    internal static IQueryable<long> LatestAttempt(IQueryable<EvaluationAttemptBarrierEntity> barriers,
        EvaluationScope scope, string candidate, ActivationPolicyRequirement rule) =>
        barriers.Where(b => b.TenantId == scope.TenantId && b.AppId == scope.AppId && b.AgentName == scope.AgentName
            && b.CandidateVersion == candidate && b.SuiteId == rule.SuiteId && b.SuiteRevision == rule.SuiteRevision
            && b.Modality == rule.Modality && b.ConditionsDigest == rule.ConditionsDigest).Select(b => b.AcceptanceSequence);

    private static async Task<EvaluationEvidence?> LoadAsync(AgentRuntimeDbContext db, EvaluationScope scope,
        string candidate, ActivationPolicyRequirement rule, DateTimeOffset now, CancellationToken token)
    {
        var latest = LatestAttempt(db.EvaluationAttemptBarriers, scope, candidate, rule);
        var row = await db.EvaluationRuns.AsNoTracking().Include(r => r.Evidence)
            .SingleOrDefaultAsync(r => r.TenantId == scope.TenantId && r.AppId == scope.AppId && r.AgentName == scope.AgentName
                && latest.Contains(r.AcceptanceSequence) && r.DeletedAtUtc == null && r.ExpiresAtUtc > now
                && r.RetentionStatus == EvaluationRetentionStatus.Retained && r.TerminalAtUtc != null
                && r.Evidence != null && r.Evidence.EvidenceSchemaVersion == 1, token);
        return row is null ? null : PostgresEvaluationEvidenceStore.Read(row);
    }

    /// <summary>Read every applicable barrier and check all expiries at a single decision instant after the reads.</summary>
    internal static async Task<Decision> EvaluateAsync(AgentRuntimeDbContext db, EvaluationScope scope, string candidate,
        string? active, EvaluationActivationPolicyProjectionService? projection, TimeProvider clock, CancellationToken token)
    {
        var current = await EvaluationActivationPolicyProjectionService.ReadAsync(db, scope, projection, token);
        var policy = current.State.Policy;
        var inputs = new List<(ActivationPolicyRequirement Rule, EvaluationEvidence? Report, ApprovedEvaluationSuite? Suite)>();
        foreach (var rule in policy?.RequiredSuites ?? [])
        {
            var report = current.Failure is null ? await LoadAsync(db, scope, candidate, rule, clock.GetUtcNow(), token) : null;
            ApprovedEvaluationSuite? suite = null;
            if (report is not null)
            {
                try
                {
                    suite = projection!.Suite(rule, report);
                }
                catch (ValidationException)
                {
                    suite = null;
                }
            }
            inputs.Add((rule, report, suite));
        }

        var now = clock.GetUtcNow();
        var requirements = new List<ActivationEligibilityRequirement>();
        var runIds = new List<string>();
        foreach (var (rule, report, suite) in inputs)
        {
            if (report?.ExpiresAt > now)
                runIds.Add(report.RunId);
            IReadOnlyList<string> reasons = current.Failure is { } failure ? [failure]
                : Assess(rule, suite, candidate, report, now, policy!.FreshnessDays);
            requirements.Add(new()
            {
                SuiteId = rule.SuiteId,
                SuiteRevision = rule.SuiteRevision,
                Modality = rule.Modality,
                Eligible = reasons.Count == 0,
                ReasonCodes = reasons,
            });
        }
        return new(new()
        {
            CandidateVersion = candidate,
            ObservedActiveVersion = active,
            PolicyVersion = current.State.PolicyVersion,
            Eligible = current.Failure is null && requirements.All(x => x.Eligible),
            Requirements = requirements,
        }, runIds, current.Failure, now);
    }

    /// <summary>Full means the exact approved case, turn and check set, including mandatory transport dimensions.</summary>
    internal static IReadOnlyList<string> Assess(ActivationPolicyRequirement rule, ApprovedEvaluationSuite? suite,
        string candidate, EvaluationEvidence? report, DateTimeOffset now, int freshnessDays)
    {
        if (report is null || report.ExpiresAt <= now)
            return ["evidenceUnavailable"];
        if (report.AcceptedAt > now || report.AcceptedAt <= now.AddDays(-freshnessDays))
            return ["staleEvidence"];
        if (!EvaluationEvidenceService.IsEligibleForPolicyReview(report, now) || report.CompletedAt is null
            || report.CompletedAt < report.AcceptedAt || report.CompletedAt > now
            || report.Pairs?.Any(p => !p.Matched || p.Classification is not (Pair.Improvement or Pair.Regression or Pair.Unchanged)) == true)
            return ["incompleteEvidence"];
        var conditions = report.Conditions;
        if (suite is null || conditions.SuiteId != rule.SuiteId || conditions.SuiteRevision != rule.SuiteRevision
            || conditions.Modality != rule.Modality || conditions.Candidate.Version != candidate
            || report.ConditionsDigest != rule.ConditionsDigest || conditions.EvidenceOrigin != rule.EvidenceOrigin
            || conditions.FixtureDigest != suite.FixtureDigest || conditions.GraderRevision != suite.Descriptor.GraderRevision
            || !conditions.SelectedCaseIds.SequenceEqual(suite.Pack.Cases.Select(c => c.Id)))
            return ["conditionsMismatch"];
        if (!Covered(suite, report))
            return ["incompleteChecks"];
        return AssessChecks(rule, report);
    }

    private static List<string> AssessChecks(ActivationPolicyRequirement rule, EvaluationEvidence report)
    {
        var reasons = new List<string>();
        if (report.Checks.Any(c => c.Mandatory && c.Verdict != Verdict.Pass)
            || rule.MandatoryCheckIds.Any(id => !report.Checks.Any(c => c.CheckId == id)
                || report.Checks.Any(c => c.CheckId == id && c.Verdict != Verdict.Pass)))
            reasons.Add("mandatoryCheckFailed");
        if (report.Checks.Count(c => c.Verdict == Verdict.Pass) < rule.MinimumPassRate * report.Checks.Count)
            reasons.Add("thresholdNotMet");
        return reasons;
    }

    private static bool Covered(ApprovedEvaluationSuite suite, EvaluationEvidence report)
    {
        var expected = new Dictionary<(string, int?, string), bool>();
        foreach (var item in EvaluationComparisonPlanner.Map(suite.Pack).Cases)
            foreach (var (index, turn) in item.Turns.Index())
            {
                var expanded = report.Modality == EvaluationModality.Chat ? turn : RealtimeTextEvaluationAdapter.Expand(turn, item.Id, index);
                foreach (var check in expanded.Checks)
                    expected.Add((item.Id, index, check.Id), check.Importance == "mandatory");
            }
        return expected.Count == report.Checks.Count && report.Checks.All(check =>
            check.Verdict is Verdict.Pass or Verdict.Fail
            && expected.Remove((check.CaseId, check.TurnIndex, check.CheckId), out var mandatory)
            && check.Mandatory == mandatory);
    }
}

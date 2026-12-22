using CasCap.AgentRuntime.Contracts.V1;
using CasCap.AgentRuntime.Contracts.V1.Constants;
using CasCap.Entities;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CasCap.Services;

/// <summary>Apply only trusted startup revisions. No read or activation request mutates policy history.</summary>
internal sealed class EvaluationActivationPolicyProjectionService(
    IOptions<OperationalEvaluationOptions> config,
    TimeProvider timeProvider,
    IApprovedEvaluationSuiteCatalog catalog,
    IDbContextFactory<AgentRuntimeDbContext>? dbContextFactory = null) : IHostedService
{
    private const string Removal = "remove";

    /// <summary>Applied state plus a fail-closed reason for any configuration or retention drift.</summary>
    internal sealed record Current(ActivationPolicyState State, string? Failure);

    /// <summary>Optional database for read-only administration on configuration-only hosts.</summary>
    internal IDbContextFactory<AgentRuntimeDbContext>? Factory => dbContextFactory;

    /// <summary>Clock shared by eligibility and pointer decisions.</summary>
    internal TimeProvider Clock => timeProvider;

    private OperationalEvaluationOptions Settings => config.Value;

    /// <inheritdoc/>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var revisions = config.Value.ActivationPolicies;
        if (revisions is null || revisions.Any(x => x is null || !Valid(x))
            || revisions.DistinctBy(x => (x.AppId, x.AgentName)).Count() != revisions.Length)
            throw new ValidationException("Invalid or duplicate activation policy configuration.");
        foreach (var revision in revisions)
            await ProjectAsync(revision, cancellationToken);
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Resolve the reviewed full pack, not an exploratory selection supplied by a caller.</summary>
    internal ApprovedEvaluationSuite Suite(ActivationPolicyRequirement rule, EvaluationEvidence report) =>
        catalog.Resolve(new()
        {
            SuiteId = rule.SuiteId,
            SuiteRevision = rule.SuiteRevision,
            Modality = rule.Modality,
            Selection = new() { Kind = EvaluationSelectionKind.Full },
            BaselineVersion = report.BaselineVersion,
            CandidateVersion = report.CandidateVersion,
            ProfileId = report.Conditions.ProfileId,
            Limits = report.Limits!,
        });

    private bool Valid(EvaluationActivationPolicyConfig revision)
    {
        if (!Validator.TryValidateObject(revision, new(revision), null, true) || !EvaluationRedaction.Id(revision.Reason)
            || revision.ActorId.Any(char.IsControl) || revision.RequiredSuites is not { } rules)
            return false;
        if (revision.ChangeKind == Removal)
            return rules.Length == 0 && revision.FreshnessDays is null;
        return revision.FreshnessDays is not null && rules.Length > 0 && rules.All(ValidRule)
            && rules.DistinctBy(r => (r.SuiteId, r.SuiteRevision, r.Modality)).Count() == rules.Length;
    }

    private bool ValidRule(ActivationPolicyRequirement rule) =>
        rule is { MinimumPassRate: >= 0 and <= 1, ConditionsDigest.Length: 64, MandatoryCheckIds: not null }
        && rule.ConditionsDigest.All(char.IsAsciiHexDigitUpper)
        && rule.MandatoryCheckIds.All(EvaluationRedaction.Id)
        && rule.MandatoryCheckIds.Distinct(StringComparer.Ordinal).Count() == rule.MandatoryCheckIds.Count
        && (rule.EvidenceOrigin == EvaluationEvidenceOrigin.Scripted
            || rule.EvidenceOrigin == (rule.Modality == EvaluationModality.SyntheticAudio
                ? EvaluationEvidenceOrigin.LiveAudio : EvaluationEvidenceOrigin.LiveText))
        && catalog.List().Any(s => s.SuiteId == rule.SuiteId && s.SuiteRevision == rule.SuiteRevision
            && s.Modalities.Contains(rule.Modality));

    private async Task ProjectAsync(EvaluationActivationPolicyConfig revision, CancellationToken token)
    {
        if (dbContextFactory is null)
            throw new ValidationException("Activation policies require PostgreSQL.");
        var scope = new EvaluationScope(revision.AppId, revision.AppId, revision.AgentName);
        await using var db = await dbContextFactory.CreateDbContextAsync(token);
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        await PostgresEvaluationEvidenceStore.LockAgentAsync(db, scope, token);
        var previous = await LatestAsync(db, scope, token);
        if (previous is not null && Matches(previous, revision))
            return;
        if (previous?.PolicyVersion >= revision.PolicyVersion || !(revision.ChangeKind switch
        {
            "create" => previous is null,
            "update" or Removal => previous is { ChangeKind: not Removal },
            "recover" => previous is not null,
            _ => false,
        }))
            throw new ValidationException("Stale, conflicting or invalid activation policy revision.");
        db.EvaluationActivationPolicies.Add(new()
        {
            TenantId = scope.TenantId,
            AppId = scope.AppId,
            AgentName = scope.AgentName,
            PolicyVersion = revision.PolicyVersion,
            PreviousVersion = previous?.PolicyVersion,
            ChangeKind = revision.ChangeKind,
            ActorId = revision.ActorId,
            Reason = revision.Reason,
            RecordedAtUtc = timeProvider.GetUtcNow(),
            FreshnessDays = revision.FreshnessDays,
            RequiredSuitesJson = JsonSerializer.Serialize(revision.RequiredSuites, JsonSerializerOptions.Web),
            ThresholdsJson = Thresholds(revision),
        });
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
    }

    private static string Thresholds(EvaluationActivationPolicyConfig revision) =>
        JsonSerializer.Serialize(revision.RequiredSuites.Select(r => new { r.MinimumPassRate, r.MandatoryCheckIds }),
            JsonSerializerOptions.Web);

    private static bool Matches(EvaluationActivationPolicyEntity row, EvaluationActivationPolicyConfig revision) =>
        row.PolicyVersion == revision.PolicyVersion && row.ChangeKind == revision.ChangeKind
        && row.ActorId == revision.ActorId && row.Reason == revision.Reason && row.FreshnessDays == revision.FreshnessDays
        && JsonNode.DeepEquals(JsonNode.Parse(row.RequiredSuitesJson),
            JsonSerializer.SerializeToNode(revision.RequiredSuites, JsonSerializerOptions.Web))
        && JsonNode.DeepEquals(JsonNode.Parse(row.ThresholdsJson), JsonNode.Parse(Thresholds(revision)));

    private static Task<EvaluationActivationPolicyEntity?> LatestAsync(
        AgentRuntimeDbContext db, EvaluationScope scope, CancellationToken token) =>
        db.EvaluationActivationPolicies.AsNoTracking().Where(p => p.TenantId == scope.TenantId
            && p.AppId == scope.AppId && p.AgentName == scope.AgentName).OrderByDescending(p => p.PolicyVersion)
            .FirstOrDefaultAsync(token);

    /// <summary>Never infer absence from local settings; a persisted policy survives stale and unconfigured replicas.</summary>
    internal static async Task<Current> ReadAsync(AgentRuntimeDbContext db, EvaluationScope scope,
        EvaluationActivationPolicyProjectionService? projection, CancellationToken token)
    {
        var revision = projection?.Settings.ActivationPolicies.SingleOrDefault(x =>
            x.AppId == scope.AppId && x.AgentName == scope.AgentName);
        var row = await LatestAsync(db, scope, token);
        if (row is null || row.ChangeKind == Removal)
            return new(new() { Configured = false, PolicyVersion = row?.PolicyVersion },
                revision is null || row is not null && Matches(row, revision) ? null : "policyNotApplied");

        var policy = new ActivationPolicy
        {
            FreshnessDays = row.FreshnessDays ?? 0,
            Reason = row.Reason,
            RequiredSuites = JsonSerializer.Deserialize<ActivationPolicyRequirement[]>(row.RequiredSuitesJson,
                JsonSerializerOptions.Web) ?? throw new ValidationException("Invalid persisted activation policy."),
        };
        var failure = revision is null || !Matches(row, revision) ? "policyConfigurationMismatch"
            : !projection!.Settings.HistoryEnabled ? "historyDisabled" : null;
        return new(new() { Configured = true, PolicyVersion = row.PolicyVersion, Policy = policy }, failure);
    }
}

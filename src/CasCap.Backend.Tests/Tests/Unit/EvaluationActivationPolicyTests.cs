using CasCap.AgentRuntime.Contracts.V1.Constants;
using CasCap.Entities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Time.Testing;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using static CasCap.TestData.EvaluationActivationPolicyTestData;
using static CasCap.Services.EvaluationActivationEligibilityService;

namespace CasCap.Tests.Unit;

/// <summary>Policy decisions require exact provenance and complete approved coverage.</summary>
[Trait("Category", "Evaluation")]
public sealed class EvaluationActivationPolicyTests
{
    private readonly ActivationPolicyRequirement _rule = Policy("agent").RequiredSuites.Single();
    private readonly FakeTimeProvider _clock = new();

    [Fact]
    public async Task Configuration_RejectsInvalidAndDuplicateRevisions()
    {
        var revision = Policy("agent");
        using var stream = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(new { ActivationPolicies = new[] { revision } }));
        using var configuration = new ConfigurationManager();
        configuration.AddJsonStream(stream);
        var bound = Assert.Single(configuration.Get<OperationalEvaluationOptions>()!.ActivationPolicies);
        Assert.Equal("response", Assert.Single(Assert.Single(bound.RequiredSuites).MandatoryCheckIds));
        foreach (var policies in new EvaluationActivationPolicyConfig[][]
        {
            [bound, bound],
            [bound with { Reason = "unsafe\ntext" }],
            [bound with { FreshnessDays = 0 }],
            [bound with { RequiredSuites = [] }],
            [bound with { RequiredSuites = [_rule with { MinimumPassRate = 1.1m }] }],
            [bound with { RequiredSuites = [_rule with { SuiteRevision = "unknown" }] }],
        })
        {
            var options = Options.Create(new OperationalEvaluationOptions { ActivationPolicies = policies });
            var projection = new EvaluationActivationPolicyProjectionService(options, _clock, new ApprovedEvaluationSuiteCatalog(options));
            var error = await Assert.ThrowsAsync<ValidationException>(() => projection.StartAsync(TestContext.Current.CancellationToken));
            Assert.Contains("Invalid or duplicate", error.Message);
        }
    }

    [Fact]
    public void LatestAttempt_ExactScopeAndHighWater()
    {
        var scope = new EvaluationScope("tenant", "app", "agent");
        var barrier = new EvaluationAttemptBarrierEntity
        {
            TenantId = scope.TenantId,
            AppId = scope.AppId,
            AgentName = scope.AgentName,
            CandidateVersion = "v2",
            SuiteId = _rule.SuiteId,
            SuiteRevision = _rule.SuiteRevision,
            Modality = _rule.Modality,
            ConditionsDigest = _rule.ConditionsDigest,
            AcceptanceSequence = 1,
        };
        IQueryable<long> Match(EvaluationScope target, ActivationPolicyRequirement rule, string candidate = "v2")
        {
            return LatestAttempt(new[] { barrier }.AsQueryable(), target, candidate, rule);
        }
        Assert.Equal(1, Match(scope, _rule).Single());
        Assert.Empty(Match(scope with { TenantId = "other" }, _rule));
        Assert.Empty(Match(scope with { AppId = "other" }, _rule));
        Assert.Empty(Match(scope with { AgentName = "other" }, _rule));
        Assert.Empty(Match(scope, _rule, "v1"));
        Assert.Empty(Match(scope, _rule with { SuiteId = "other" }));
        Assert.Empty(Match(scope, _rule with { SuiteRevision = "2" }));
        Assert.Empty(Match(scope, _rule with { Modality = "other" }));
        Assert.Empty(Match(scope, _rule with { ConditionsDigest = new string('D', 64) }));
        barrier.AcceptanceSequence = 2;
        Assert.DoesNotContain(1L, Match(scope, _rule));
    }

    [Fact]
    public void Assess_ProvenanceAndAvailability()
    {
        var report = Evidence();
        Assert.Empty(Reasons(report));
        Assert.NotEmpty(Reasons(null));
        Assert.NotEmpty(Reasons(report with { SelectionKind = EvaluationSelectionKind.ExploratorySubset }));
        Assert.NotEmpty(Reasons(report with { ExecutionStatus = EvaluationExecutionStatus.Partial }));
        Assert.NotEmpty(Reasons(report with { RetentionStatus = EvaluationRetentionStatus.Deleted }));
        Assert.NotEmpty(Reasons(report with { ExpiresAt = _clock.GetUtcNow() }));
        Assert.NotEmpty(Reasons(report with { Conditions = report.Conditions with { GraderRevision = "different" } }));
        Assert.NotEmpty(Reasons(report with { Conditions = report.Conditions with { FixtureDigest = new string('F', 64) } }));
        Assert.NotEmpty(Reasons(report with
        {
            Conditions = report.Conditions with { Candidate = report.Conditions.Candidate with { SettingsDigest = new string('D', 64) } },
        }));
        Assert.NotEmpty(Reasons(report, _rule with { EvidenceOrigin = EvaluationEvidenceOrigin.LiveText }));
        _clock.Advance(TimeSpan.FromDays(1));
        Assert.Contains("staleEvidence", Reasons(report));
    }

    [Fact]
    public void Assess_ThresholdAndMandatoryChecks()
    {
        var report = Evidence();
        var check = report.Checks.Single();
        var optional = check with { CheckId = "optional", Verdict = "fail", Mandatory = false };
        var suite = Suite();
        var item = suite.Pack.Cases.Single();
        var turn = item.Turns.Single();
        var extra = turn.Checks.Single() with { Id = optional.CheckId, Importance = "optional" };
        var pack = suite.Pack with { Cases = [item with { Turns = [turn with { Checks = [.. turn.Checks, extra] }] }] };
        suite = suite with { Pack = pack, FixtureDigest = EvaluationApproval.Digest(pack) };
        var conditions = report.Conditions with { FixtureDigest = suite.FixtureDigest };
        report = report with { Checks = [check, optional], Conditions = conditions, ConditionsDigest = EvaluationApproval.Digest(conditions) };
        var rule = _rule with { MinimumPassRate = .5m, ConditionsDigest = report.ConditionsDigest };
        Assert.Empty(Reasons(report, rule, suite));
        Assert.Contains("thresholdNotMet", Reasons(report, rule with { MinimumPassRate = .51m }, suite));
        Assert.Contains("mandatoryCheckFailed", Reasons(report, rule with { MandatoryCheckIds = ["optional"] }, suite));
        Assert.NotEmpty(Reasons(report with { Checks = [check] }, rule, suite));
        Assert.NotEmpty(Reasons(report with { Checks = [check, optional with { Verdict = "inconclusive" }] }, rule, suite));
    }

    private IReadOnlyList<string> Reasons(EvaluationEvidence? report, ActivationPolicyRequirement? rule = null,
        ApprovedEvaluationSuite? suite = null) => Assess(rule ?? _rule, suite ?? Suite(), "v2", report, _clock.GetUtcNow(), 1);

    private EvaluationEvidence Evidence()
    {
        var preview = Preview(_clock);
        return new()
        {
            EvidenceSchemaVersion = 1,
            RunId = "run",
            SuiteId = _rule.SuiteId,
            SuiteRevision = _rule.SuiteRevision,
            Modality = _rule.Modality,
            EvidenceOrigin = _rule.EvidenceOrigin,
            SelectionKind = EvaluationSelectionKind.Full,
            BaselineVersion = "v1",
            CandidateVersion = "v2",
            ConditionsDigest = _rule.ConditionsDigest,
            Conditions = preview.Conditions,
            Limits = preview.Budget,
            ExecutionStatus = EvaluationExecutionStatus.Complete,
            RetentionStatus = EvaluationRetentionStatus.Retained,
            AcceptedAt = _clock.GetUtcNow(),
            CompletedAt = _clock.GetUtcNow(),
            ExpiresAt = _clock.GetUtcNow().AddDays(2),
            Checks = Result().Checks,
            Pairs = [],
        };
    }
}

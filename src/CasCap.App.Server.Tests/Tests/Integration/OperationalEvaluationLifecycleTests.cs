using CasCap.AgentRuntime.Contracts.V1.Constants;
using CasCap.Client.Models;
using CasCap.Client.Services;
using CasCap.Tests.Integration;

namespace CasCap.IntegrationTests;

/// <summary>The same typed browser client sees the streamed report, stored report and activation decision.</summary>
[Collection(HostIntegrationCollection.Name)]
[Trait("Category", "Integration")]
[Trait("Category", "PostgreSQL")]
public sealed class OperationalEvaluationLifecycleTests(PostgreSqlFixture fixture) : IClassFixture<PostgreSqlFixture>
{
    private const string Agent = "lifecycle";
    private const string App = "default";
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task EvaluateAsync_RegressionCorrectionAndExplicitActivation()
    {
        EvaluationEvidence broken;
        EvaluationEvidence corrected;
        using (var host = new EvaluationPolicyHost(fixture) { Reply = attempt => attempt is 1 or 4 ? "hello" : "wrong" })
        using (var http = host.CreateClient())
        {
            var machine = new AgentDefinitionAdminClient(http);
            foreach (var version in new[] { "base", "broken", "corrected" })
                await machine.PublishAsync(Agent, AgentDefinitionTestData.CreatePublishRequest(version, "model"), Token);
            var admin = Client(http);
            Assert.True((await admin.ActivateAsync(App, Agent, "base", new() { ChangeReason = "initial" }, Token)).IsSuccess);
            broken = await CompareAsync(admin, "broken", EvaluationPairClassification.Regression, "fail");
            corrected = await CompareAsync(admin, "corrected", EvaluationPairClassification.Improvement, "pass");
            Assert.Equal(4, host.ComparisonAttempts);
            Assert.Equal("base", (await machine.GetActiveAsync(Agent, Token))!.DefinitionVersion);
        }
        await ReviewAsync(broken, 1, false);
        await ReviewAsync(corrected, 2, true);
    }

    private static AdministrationApiClient Client(HttpClient http)
    {
        http.DefaultRequestHeaders.Add(AdministrationSignInWebApplicationFactory.AdministratorHeader,
            AdministrationSignInWebApplicationFactory.DefaultAppAdministrator);
        return new(http, new());
    }

    private static async Task<EvaluationEvidence> CompareAsync(AdministrationApiClient admin, string candidate,
        string classification, string verdict)
    {
        var request = new EvaluationRequest
        {
            SuiteId = "chat-smoke",
            SuiteRevision = "1",
            Selection = new() { Kind = EvaluationSelectionKind.Full },
            BaselineVersion = "base",
            CandidateVersion = candidate,
            Modality = EvaluationModality.Chat,
            Retention = true,
            Limits = new()
            {
                MaxRequests = 2,
                MaxRetries = 0,
                MaxElapsedSeconds = 30,
                MaxAudioUnits = 0,
                MaxEstimatedSpend = 0,
                Currency = "USD",
            },
        };
        var preview = await admin.PreviewEvaluationAsync(App, Agent, request, Token);
        Assert.NotNull(preview.Value);
        Assert.True(preview.Value.Ready);
        var run = new RunEvaluationRequest { Request = request, PreviewDigest = preview.Value.PreviewDigest! };
        var result = await admin.RunEvaluationAsync(App, Agent, run, _ => Task.CompletedTask, Token);
        Assert.Equal(ApiStatus.Success, result.Status);
        var report = result.Value!;
        Assert.Equal(EvaluationRetentionStatus.Retained, report.RetentionStatus);
        Assert.Equal(EvaluationEvidenceOrigin.Scripted, report.EvidenceOrigin);
        Assert.Equal(classification, Assert.Single(report.Pairs!).Classification);
        Assert.Equal(verdict, Assert.Single(report.Checks).Verdict);
        var saved = await admin.GetEvaluationEvidenceAsync(App, Agent, report.RunId, Token);
        Assert.Equal(report.ConditionsDigest, saved.Value?.ConditionsDigest);
        Assert.Equal(report.Checks.ToArray(), saved.Value!.Checks.ToArray());
        Assert.Equal(report.Pairs!.ToArray(), saved.Value.Pairs!.ToArray());
        return report;
    }

    private async Task ReviewAsync(EvaluationEvidence report, int revision, bool expected)
    {
        var template = EvaluationActivationPolicyTestData.Policy(Agent);
        var policy = template with
        {
            AppId = App,
            PolicyVersion = revision,
            ChangeKind = revision == 1 ? "create" : "update",
            RequiredSuites = [template.RequiredSuites.Single() with { ConditionsDigest = report.ConditionsDigest }],
        };
        using var host = new EvaluationPolicyHost(fixture, policy);
        using var http = host.CreateClient();
        var admin = Client(http);
        var review = await admin.GetEvaluationActivationEligibilityAsync(App, Agent, report.CandidateVersion, Token);
        Assert.Equal("base", review.Value?.ObservedActiveVersion);
        Assert.Equal(expected, review.Value!.Eligible);
        if (!expected)
            Assert.Contains("mandatoryCheckFailed", Assert.Single(review.Value.Requirements).ReasonCodes);
        var change = await admin.ActivateAsync(App, Agent, report.CandidateVersion,
            new() { ExpectedActiveVersion = "base", ChangeReason = "reviewed" }, Token);
        Assert.Equal(expected ? ApiStatus.Success : ApiStatus.ValidationFailed, change.Status);
        var active = await new AgentDefinitionAdminClient(http).GetActiveAsync(Agent, Token);
        Assert.Equal(expected ? report.CandidateVersion : "base", active!.DefinitionVersion);
        Assert.Equal(0, host.ComparisonAttempts);
    }
}

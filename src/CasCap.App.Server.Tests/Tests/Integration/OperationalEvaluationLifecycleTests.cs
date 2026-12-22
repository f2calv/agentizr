using CasCap.AgentRuntime.Contracts.V1.Constants;
using CasCap.Client.Models;
using CasCap.Client.Services;
using CasCap.Tests.Integration;
using System.Text.Json;
using Pair = CasCap.AgentRuntime.Contracts.V1.Constants.EvaluationPairClassification;
using Verdict = CasCap.AgentRuntime.Contracts.V1.Constants.EvaluationVerdict;

namespace CasCap.IntegrationTests;

/// <summary>The same typed browser client sees the streamed report, stored report and activation decision.</summary>
[Collection(HostIntegrationCollection.Name)]
[Trait("Category", "Integration")]
[Trait("Category", "PostgreSQL")]
public sealed class OperationalEvaluationLifecycleTests(PostgreSqlFixture fixture) : IClassFixture<PostgreSqlFixture>
{
    private const string Agent = "lifecycle";
    private const string App = "default";
    private const string PackAgent = "pack-review";
    private const string ToolSuite = "clock-tools";
    private const string ChatSuite = "colour-memory";
    private const string Clock = "get_current_datetime_state";
    private const string Remember = "Remember violet.";
    private const string Recall = "Which colour?";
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

    [Fact]
    public async Task EvaluateAsync_ToolAndConversationRegressionReviewAndActivation()
    {
        var suites = new[]
        {
            Suite(ToolSuite, new("clock", [new("Read the fixture clock.",
                [new("lookup", "tool", "mandatory", JsonSerializer.SerializeToElement(new
                {
                    requiredNames = new[] { Clock },
                    maximumCalls = 1,
                    requiredFixtureResponses = new[] { new { toolName = Clock, invocation = 1 } },
                })),
                new("time", "answer", "mandatory", JsonElement.Parse("""{"containsAny":["04:17"]}"""))],
                new Dictionary<string, JsonElement[]> { [Clock] = [JsonElement.Parse("""{"time":"04:17"}""")] })])),
            Suite(ChatSuite, new("memory", [
                new(Remember, [new("ack", "answer", "mandatory", JsonElement.Parse("""{"containsAny":["noted"]}"""))]),
                new(Recall, [new("recall", "answer", "mandatory", JsonElement.Parse("""{"containsAny":["violet"]}"""))]),
            ])),
        };
        using (var host = new EvaluationPolicyHost(fixture) { Suites = suites, ConversationReply = Respond })
        using (var http = host.CreateClient())
        {
            var machine = new AgentDefinitionAdminClient(http);
            foreach (var version in new[] { "base", "broken", "corrected" })
            {
                var publication = AgentDefinitionTestData.CreatePublishRequest(version, "model") with
                {
                    Definition = JsonSerializer.SerializeToElement(new
                    {
                        agent = AgentDefinitionTestData.CreateAgent() with
                        {
                            IncludeRuntimeContext = true,
                            Instructions = $"Use script-{version}.",
                        },
                        provider = AgentDefinitionTestData.CreateProvider("model"),
                    }, JsonSerializerOptions.Web),
                };
                await machine.PublishAsync(PackAgent, publication, Token);
            }
            Assert.True((await Client(http).ActivateAsync(App, PackAgent, "base", new() { ChangeReason = "initial" }, Token)).IsSuccess);
        }

        await ComparePacksAsync(suites, "broken", 1, 3,
            [("clock", 0, "lookup", Verdict.Fail, Pair.Regression), ("clock", 0, "time", Verdict.Fail, Pair.Regression)],
            [("memory", 0, "ack", Verdict.Pass, Pair.Unchanged), ("memory", 1, "recall", Verdict.Fail, Pair.Unchanged)]);
        await ComparePacksAsync(suites, "corrected", 2, 4,
            [("clock", 0, "lookup", Verdict.Pass, Pair.Unchanged), ("clock", 0, "time", Verdict.Pass, Pair.Unchanged)],
            [("memory", 0, "ack", Verdict.Pass, Pair.Unchanged), ("memory", 1, "recall", Verdict.Pass, Pair.Improvement)]);
    }

    private static ApprovedEvaluationSuite Suite(string id, CasePack.Case item)
    {
        var pack = new CasePack(1, id, "1", [item]);
        return new(new()
        {
            SuiteId = id,
            SuiteRevision = pack.Revision,
            DisplayName = id,
            GraderRevision = "evaluation-v1",
            Modalities = [EvaluationModality.Chat],
        }, "Synthetic lifecycle fixtures", pack, EvaluationApproval.Digest(pack));
    }

    private static (bool CallTool, string Text) Respond(JsonElement messages)
    {
        var history = messages.EnumerateArray().ToArray();
        var script = string.Join(" ", history.Where(x => x.GetProperty("role").GetString() == "system")
            .Select(x => x.GetProperty("content").GetString()));
        var last = history[^1];
        var text = last.GetProperty("content").GetString();
        if (last.GetProperty("role").GetString() == "tool")
            return (false, text!.Contains("04:17", StringComparison.Ordinal) ? "04:17" : "unknown");
        if (text == Remember)
            return (false, "noted");
        if (text == Recall)
            return (false, script.Contains("script-corrected", StringComparison.Ordinal)
                && history.Any(x => x.GetProperty("content").GetString() == Remember)
                && history.Any(x => x.GetProperty("content").GetString() == "noted") ? "violet" : "unknown");
        return script.Contains("script-broken", StringComparison.Ordinal) ? (false, "unknown") : (true, "");
    }

    private async Task ComparePacksAsync(
        ApprovedEvaluationSuite[] suites,
        string candidate,
        int revision,
        int toolRequests,
        (string Case, int Turn, string Check, string Verdict, string Pair)[] tools,
        (string Case, int Turn, string Check, string Verdict, string Pair)[] chat
    )
    {
        var template = EvaluationActivationPolicyTestData.Policy(PackAgent);
        var rules = new List<ActivationPolicyRequirement>();
        using (var host = new EvaluationPolicyHost(fixture) { Suites = suites, ConversationReply = Respond })
        using (var http = host.CreateClient())
        {
            var admin = Client(http);
            foreach (var (suite, expected, requests) in new[] { (suites[0], tools, toolRequests), (suites[1], chat, 4) })
            {
                var report = await RunAsync(admin, PackAgent, candidate, suite.Descriptor.SuiteId, requests);
                Assert.Equal(suite.FixtureDigest, report.Conditions.FixtureDigest);
                Assert.Equal(requests, report.Usage!.Requests);
                Assert.Equal(0, report.Usage.Retries);
                Assert.Equal(0m, report.Usage.EstimatedCost);
                Assert.Equal(expected.Length, report.Checks.Count);
                Assert.Equal(expected.Length, report.Pairs!.Count);
                foreach (var (id, turn, check, verdict, pair) in expected)
                {
                    var row = Assert.Single(report.Checks, x => x.CaseId == id && x.TurnIndex == turn && x.CheckId == check);
                    Assert.True(row.Mandatory);
                    Assert.Equal(verdict, row.Verdict);
                    var match = Assert.Single(report.Pairs, x => x.CaseId == id && x.TurnIndex == turn && x.CheckId == check);
                    Assert.Equal(1, match.MatchedSamples);
                    Assert.Equal(pair, match.Classification);
                }
                rules.Add(template.RequiredSuites.Single() with
                {
                    SuiteId = suite.Descriptor.SuiteId,
                    SuiteRevision = suite.Descriptor.SuiteRevision,
                    MandatoryCheckIds = [.. expected.Select(x => x.Check)],
                    ConditionsDigest = report.ConditionsDigest,
                });
            }
            Assert.Equal(toolRequests + 4, host.ComparisonAttempts);
        }
        var policy = template with
        {
            AppId = App,
            PolicyVersion = revision,
            ChangeKind = revision == 1 ? "create" : "update",
            RequiredSuites = [.. rules],
        };
        using var reviewHost = new EvaluationPolicyHost(fixture, policy) { Suites = suites };
        using var client = reviewHost.CreateClient();
        var reviewer = Client(client);
        var eligible = candidate == "corrected";
        var review = (await reviewer.GetEvaluationActivationEligibilityAsync(App, PackAgent, candidate, Token)).Value!;
        Assert.Equal(revision, review.PolicyVersion);
        Assert.Equal("base", review.ObservedActiveVersion);
        Assert.Equal(eligible, review.Eligible);
        Assert.Equal(2, review.Requirements.Count);
        foreach (var rule in rules)
        {
            var requirement = Assert.Single(review.Requirements, x => x.SuiteId == rule.SuiteId);
            Assert.Equal(eligible, requirement.Eligible);
            Assert.Equal(eligible ? Array.Empty<string>() : ["mandatoryCheckFailed", "thresholdNotMet"], requirement.ReasonCodes);
        }
        var machine = new AgentDefinitionAdminClient(client);
        Assert.Equal("base", (await machine.GetActiveAsync(PackAgent, Token))!.DefinitionVersion);
        const string reason = "Reviewed both synthetic suites";
        var change = await reviewer.ActivateAsync(App, PackAgent, candidate,
            new() { ExpectedActiveVersion = "base", ChangeReason = reason }, Token);
        Assert.Equal(eligible ? ApiStatus.Success : ApiStatus.ValidationFailed, change.Status);
        Assert.Equal(eligible ? candidate : "base", (await machine.GetActiveAsync(PackAgent, Token))!.DefinitionVersion);
        var audit = (await reviewer.GetActivationsAsync(App, PackAgent, Token)).Value!;
        Assert.Equal(eligible ? 2 : 1, audit.Count);
        Assert.DoesNotContain(audit, x => x.DefinitionVersion == "broken");
        if (eligible)
            Assert.Equal(reason, Assert.Single(audit, x => x.DefinitionVersion == candidate).ChangeReason);
        Assert.Equal(0, reviewHost.ComparisonAttempts);
    }

    private static async Task<EvaluationEvidence> CompareAsync(AdministrationApiClient admin, string candidate,
        string classification, string verdict)
    {
        var report = await RunAsync(admin, Agent, candidate, "chat-smoke", 2);
        Assert.Equal(classification, Assert.Single(report.Pairs!).Classification);
        Assert.Equal(verdict, Assert.Single(report.Checks).Verdict);
        Assert.Equal(1d, Assert.Single(report.Checks).MinimumPassRate);
        return report;
    }

    private static async Task<EvaluationEvidence> RunAsync(AdministrationApiClient admin, string agent, string candidate,
        string suiteId, int requests)
    {
        var request = new EvaluationRequest
        {
            SuiteId = suiteId,
            SuiteRevision = "1",
            Selection = new() { Kind = EvaluationSelectionKind.Full },
            BaselineVersion = "base",
            CandidateVersion = candidate,
            Modality = EvaluationModality.Chat,
            Retention = true,
            Limits = new()
            {
                MaxRequests = requests,
                MaxRetries = 0,
                MaxElapsedSeconds = 30,
                MaxAudioUnits = 0,
                MaxEstimatedSpend = 0,
                Currency = "USD",
            },
        };
        var preview = await admin.PreviewEvaluationAsync(App, agent, request, Token);
        Assert.NotNull(preview.Value);
        Assert.True(preview.Value.Ready);
        var run = new RunEvaluationRequest { Request = request, PreviewDigest = preview.Value.PreviewDigest! };
        var updates = new List<EvaluationEvent>();
        var result = await admin.RunEvaluationAsync(App, agent, run, update =>
        {
            updates.Add(update);
            return Task.CompletedTask;
        }, Token);
        Assert.Equal(ApiStatus.Success, result.Status);
        var report = result.Value!;
        Assert.Equal(EvaluationEventType.RunAccepted, updates.First().Event);
        Assert.Contains(updates, update => update.Event == EvaluationEventType.Progress);
        Assert.All(updates, update => Assert.Equal(report.RunId, update.RunId));
        Assert.Equal(EvaluationExecutionStatus.Complete, report.ExecutionStatus);
        Assert.Equal(suiteId, report.SuiteId);
        Assert.Equal(request.SuiteRevision, report.SuiteRevision);
        Assert.Equal(request.BaselineVersion, report.BaselineVersion);
        Assert.Equal(candidate, report.CandidateVersion);
        Assert.Equal(EvaluationRetentionStatus.Retained, report.RetentionStatus);
        Assert.Equal(EvaluationEvidenceOrigin.Scripted, report.EvidenceOrigin);
        var saved = await admin.GetEvaluationEvidenceAsync(App, agent, report.RunId, Token);
        Assert.Equal(report.RunId, saved.Value?.RunId);
        Assert.Equal(report.Usage, saved.Value?.Usage);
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

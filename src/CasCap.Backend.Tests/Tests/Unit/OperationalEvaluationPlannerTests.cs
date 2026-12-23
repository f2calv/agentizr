using CasCap.AgentRuntime.Contracts.V1.Constants;
using CasCap.AgentRuntime.Evaluation.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace CasCap.Tests.Unit;

/// <summary>Checks approved fixture resolution, admission binding and pre-transport ceilings without inference.</summary>
[Trait("Category", "Agent Runtime")]
public sealed class OperationalEvaluationPlannerTests
{
    [Fact]
    public void Project_NoUsage()
    {
        ComparisonReport report = new(1, "source", "sample", "1", "digest", "v1", "v2", [], [], [], [], 0, "partial");
        var projection = OperationalEvaluationReport.Project(report, 1, 0);
        Assert.Null(projection.Usage?.EstimatedCost);
    }

    private readonly FakeTimeProvider _clock = new();
    private readonly EphemeralDataProtectionProvider _keys = new();
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private static readonly EvaluationScope Scope = new("tenant", "tenant", "assistant");
    private static readonly EvaluationRequest Request = new()
    {
        SuiteId = "chat-smoke",
        SuiteRevision = "1",
        Selection = new() { Kind = EvaluationSelectionKind.Full },
        BaselineVersion = "v1",
        CandidateVersion = "v2",
        Modality = EvaluationModality.Chat,
        Limits = new()
        {
            MaxRequests = 3,
            MaxRetries = 1,
            MaxElapsedSeconds = 30,
            MaxAudioUnits = 0,
            MaxEstimatedSpend = 3,
            Currency = "USD",
        },
    };

    [Fact]
    public async Task Preview_ScriptedChatOrigin()
    {
        var preview = (await Planner(scriptedChat: true).PreviewAsync(Scope, "owner", Request, Token)).Preview!;
        Assert.Contains(preview.PricingAssumptions, text => text.Contains("per attempt", StringComparison.Ordinal));
        Assert.Equal(EvaluationEvidenceOrigin.Scripted, preview.Conditions.EvidenceOrigin);
        var live = Planner();
        Assert.Equal(EvaluationEvidenceOrigin.LiveText, (await live.PreviewAsync(Scope, "owner", Request, Token)).Preview!.Conditions.EvidenceOrigin);
        Assert.Null(await live.RevalidateAsync(Scope, "owner", new() { Request = Request, PreviewDigest = preview.PreviewDigest! }, Token));
    }

    [Fact]
    public async Task Preview_ReplaySubset()
    {
        var request = Replay(EvaluationModality.SyntheticAudio) with
        {
            Selection = new() { Kind = EvaluationSelectionKind.ExploratorySubset, CaseIds = ["intact"] },
        };
        var planner = Planner(history: true);
        var preview = (await planner.PreviewAsync(Scope, "owner", request, Token)).Preview!;
        Assert.Equal(6, preview.Budget.MaxRequests);
        Assert.Equal(6000, preview.Budget.MaxAudioUnits);
        Assert.Equal(["intact"], preview.Conditions.SelectedCaseIds);
        Assert.Null(await planner.RevalidateAsync(Scope, "owner", new()
        {
            Request = request with { Modality = EvaluationModality.RealtimeText },
            PreviewDigest = preview.PreviewDigest!,
        }, Token));
    }

    [Fact]
    public async Task Dispatch_AudioLimit()
    {
        using var budget = new EvaluationBudget(3, TimeSpan.FromSeconds(30), 0, _clock, Token);
        var dispatch = new OperationalEvaluationDispatch(0, _ => Task.FromResult(true), 100);
        var calls = 0;
        await dispatch.AudioAsync<int>(budget, 100, () => (++calls, null));
        Assert.Null(dispatch.AudioUnits);
        await Assert.ThrowsAsync<InvalidOperationException>(() => dispatch.AudioAsync<int>(budget, 1, () => (++calls, 1)));
        Assert.Equal(1, calls);
        Assert.Equal(1, budget.Attempts);
    }

    [Fact]
    public async Task Preview_RejectsUnboundedRealtime()
    {
        var request = Replay(EvaluationModality.SyntheticAudio);
        var planner = Planner();
        var unsupported = (await planner.PreviewAsync(Scope, "owner", request with { ProfileId = null }, Token)).Preview;
        Assert.NotNull(unsupported);
        Assert.False(unsupported.Ready);
        Assert.Null(unsupported.PreviewDigest);
        foreach (var limits in new[] { request.Limits with { MaxAudioUnits = 1 }, request.Limits with { MaxRequests = 1 } })
            Assert.Null((await planner.PreviewAsync(Scope, "owner", request with { Limits = limits }, Token)).Preview);
    }

    [Theory]
    [InlineData(EvaluationModality.RealtimeText, 18, 0)]
    [InlineData(EvaluationModality.SyntheticAudio, 54, 54000)]
    public async Task Run_Replay(string modality, int requests, long audio)
    {
        var host = new OfflineHost();
        var store = new EvaluationEvidenceTests.Store();
        var service = Service(host, store);
        var request = Replay(modality);
        var preview = (await service.PreviewAsync(Scope.AgentName, false, request, Token)).Preview!;
        Assert.True(preview.Ready);
        Assert.NotNull(preview.Conditions.Candidate.RealtimeInstructionsDigest);
        Assert.Equal(EvaluationEvidenceOrigin.Scripted, preview.Conditions.EvidenceOrigin);
        Assert.Equal(audio, preview.Budget.MaxAudioUnits);
        var run = new RunEvaluationRequest { Request = request, PreviewDigest = preview.PreviewDigest! };
        Assert.Equal(200, await service.RunAsync(Scope.AgentName, false, run, (_, _) => Task.CompletedTask, Token));
        Assert.Equal(409, await service.RunAsync(Scope.AgentName, false, run, (_, _) => Task.CompletedTask, Token));
        Assert.Equal(0, host.Attempts);
        var report = store.Saved!;
        Assert.Equal(requests, report.Usage!.Requests);
        Assert.Equal(audio, report.Usage.AudioUnits);
        Assert.Null(report.Usage.TotalTokens);
        Assert.Equal(modality, report.Modality);
        Assert.Equal(EvaluationEvidenceOrigin.Scripted, report.EvidenceOrigin);
        Assert.Contains(report.Checks, x => x.ReasonCode == "earlyBoundary" && x.RelativeMilliseconds == 400);
        Assert.Contains(report.Checks, x => x.ReasonCode == "interrupted");
        Assert.Contains(report.Checks, x => x.ReasonCode == "silence");
        Assert.Contains(report.Checks, x => x.ReasonCode == "fabricatedFeedback");
        Assert.Contains(report.Checks, x => x.ReasonCode == "successfulCorrection");
        Assert.Contains(report.Checks, x => x.ReasonCode == "inconsistentAcceptance");
        Assert.Contains(report.Checks, x => x.CaseId == "missing" && x.ReasonCode == "missingRecognition");
        Assert.Contains(report.Checks, x => x.CaseId == "altered" && x.ReasonCode == "recognitionMismatch");
        Assert.DoesNotContain("amber", JsonSerializer.Serialize(report), StringComparison.OrdinalIgnoreCase);
    }

    private static EvaluationRequest Replay(string modality) => Request with
    {
        SuiteId = "realtime-replay",
        Modality = modality,
        ProfileId = "scripted",
        Retention = true,
        Limits = Request.Limits with { MaxRequests = 100, MaxRetries = 0, MaxAudioUnits = 60000, MaxEstimatedSpend = 0 },
    };

    [Fact]
    public void SuitesFile_BindsAndSnapshotsTheApprovedArray()
    {
        var directory = Directory.CreateTempSubdirectory();
        const string file = "evaluation-suites.json";
        var path = Path.Combine(directory.FullName, file);
        try
        {
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"{OperationalEvaluationOptions.ConfigurationSectionName}:SuitesFile"] = file,
            }).Build();
            var options = configuration.GetSection(OperationalEvaluationOptions.ConfigurationSectionName).Get<OperationalEvaluationOptions>()!;
            Assert.Throws<FileNotFoundException>(() => options.LoadSuitesFile(directory.FullName));
            Assert.Throws<ValidationException>(() => (options with { SuitesJson = "[]" }).LoadSuitesFile(directory.FullName));
            Assert.Throws<ValidationException>(() => (options with { SuitesFile = "../outside.json" }).LoadSuitesFile(directory.FullName));
            File.WriteAllText(path, "[");
            Assert.Throws<JsonException>(() => options.LoadSuitesFile(directory.FullName));

            var suite = ApprovedEvaluationSuiteCatalog.Sample();
            File.WriteAllText(path, JsonSerializer.Serialize(new[] { suite }, JsonSerializerOptions.Web));
            options.LoadSuitesFile(directory.FullName);
            File.Delete(path);
            var catalog = new ApprovedEvaluationSuiteCatalog(Options.Create(options));
            Assert.Equal(suite.Descriptor.SuiteId, Assert.Single(catalog.List()).SuiteId);
            Assert.Equal(EvaluationApproval.Digest(suite.Pack), catalog.Resolve(Request).FixtureDigest);
        }
        finally
        {
            File.Delete(path);
            directory.Delete();
        }
    }

    [Fact]
    public void Resolve_ApprovedJsonSnapshot()
    {
        var sample = new ApprovedEvaluationSuiteCatalog(Options.Create(new OperationalEvaluationOptions())).Resolve(Request);
        var first = sample.Pack.Cases[0];
        var turn = first.Turns[0] with
        {
            ToolResponses = new Dictionary<string, JsonElement[]> { ["query"] = [JsonElement.Parse("""{"ok":true}""")] },
        };
        var pack = sample.Pack with { Cases = [first, new("second", [turn])] };
        var suite = sample with { Pack = pack, Descriptor = sample.Descriptor with { CaseIds = null }, FixtureDigest = EvaluationApproval.Digest(pack) };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"{OperationalEvaluationOptions.ConfigurationSectionName}:Suites"] = JsonSerializer.Serialize(new[] { suite }, JsonSerializerOptions.Web),
        }).Build();
        var options = configuration.GetSection(OperationalEvaluationOptions.ConfigurationSectionName).Get<OperationalEvaluationOptions>()!;
        Assert.Single(options.Suites);
        var catalog = new ApprovedEvaluationSuiteCatalog(Options.Create(options));
        Assert.Equal(["greeting", "second"], Assert.Single(catalog.List()).CaseIds);
        Assert.NotEmpty(Assert.Single(catalog.List()).CaseDescriptions!["greeting"]);
        var invalid = suite with { Descriptor = suite.Descriptor with { CaseDescriptions = new Dictionary<string, string> { ["missing"] = "Unknown case" } } };
        Assert.Throws<ValidationException>(() => new ApprovedEvaluationSuiteCatalog(Options.Create(options with
        {
            SuitesJson = JsonSerializer.Serialize(new[] { invalid }),
        })));
        var subset = Request with { Selection = new() { Kind = EvaluationSelectionKind.ExploratorySubset, CaseIds = ["second"] } };
        var selected = Assert.Single(Assert.Single(catalog.Resolve(subset).Pack.Cases).Turns);
        Assert.True(selected.ToolResponses!["query"][0].GetProperty("ok").GetBoolean());
        Assert.Equal(JsonValueKind.Object, selected.Checks[0].Constraint.ValueKind);
        Assert.Throws<ValidationException>(() => catalog.Resolve(subset with { Selection = subset.Selection with { CaseIds = ["missing"] } }));
        Assert.Throws<ValidationException>(() => catalog.Resolve(Request with { SuiteRevision = "2" }));
        Assert.Throws<ValidationException>(() => catalog.Resolve(Request with { Modality = EvaluationModality.SyntheticAudio }));
        Assert.Throws<ValidationException>(() => new ApprovedEvaluationSuiteCatalog(Options.Create(options with
        {
            SuitesJson = JsonSerializer.Serialize(new[] { suite, suite }),
        })));
    }

    [Fact]
    public async Task Preview_BindsInputsAndExpiry()
    {
        var planner = Planner();
        var preview = (await planner.PreviewAsync(Scope, "owner", Request, Token)).Preview!;
        Assert.True(preview.Ready);
        Assert.True(preview.Conditions.Compatible);
        Assert.Equal(["greeting"], preview.Conditions.SelectedCaseIds);
        Assert.DoesNotContain("prompt", JsonSerializer.Serialize(preview), StringComparison.OrdinalIgnoreCase);
        var run = new RunEvaluationRequest { Request = Request, PreviewDigest = preview.PreviewDigest! };
        Assert.NotNull(await planner.RevalidateAsync(Scope, "owner", run, Token));
        Assert.Null(await planner.RevalidateAsync(Scope, "other", run, Token));
        Assert.Null(await planner.RevalidateAsync(Scope with { AppId = "other" }, "owner", run, Token));
        Assert.Null(await Planner(price: "updated").RevalidateAsync(Scope, "owner", run, Token));
        Assert.Null(await planner.RevalidateAsync(Scope, "owner", run with { Request = Request with { Retention = true } }, Token));
        Assert.Null(await planner.RevalidateAsync(Scope, "owner", run with
        {
            Request = Request with { Limits = Request.Limits with { MaxRetries = 0 } },
        }, Token));
        _clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Null(await planner.RevalidateAsync(Scope, "owner", run, Token));
    }

    [Fact]
    public async Task Preview_RejectsUnboundedOrUnavailableWork()
    {
        var planner = Planner();
        Assert.True((await planner.PreviewAsync(Scope, "owner", Request with { CandidateVersion = "missing" }, Token)).Missing);
        Assert.Null((await planner.PreviewAsync(Scope, "owner", Request with { Limits = Request.Limits with { MaxRequests = 1 } }, Token)).Preview);
        Assert.Null((await planner.PreviewAsync(Scope, "owner", Request with { Limits = Request.Limits with { MaxEstimatedSpend = 1 } }, Token)).Preview);
        foreach (var preview in new[]
        {
            (await planner.PreviewAsync(Scope, "owner", Request with { Retention = true }, Token)).Preview,
            (await Planner(cost: null).PreviewAsync(Scope, "owner", Request, Token)).Preview,
        })
        {
            Assert.False(preview!.Ready);
            Assert.NotEmpty(preview.UnsupportedReasons);
            Assert.Null(preview.PreviewDigest);
        }
    }

    [Fact]
    public async Task Run_ConnectedAndReplay()
    {
        var transport = new OfflineHost();
        var service = Service(transport, new());
        var preview = (await service.PreviewAsync(Scope.AgentName, false, Request, Token)).Preview!;
        var run = new RunEvaluationRequest { Request = Request, PreviewDigest = preview.PreviewDigest! };
        Assert.Equal(0, transport.Attempts);
        var events = new List<EvaluationEvent>();
        Task Emit(EvaluationEvent item, CancellationToken token)
        {
            events.Add(item);
            return Task.CompletedTask;
        }
        Assert.Equal(409, await service.RunAsync(Scope.AgentName, true, run, Emit, Token));
        Assert.Equal(200, await service.RunAsync(Scope.AgentName, false, run, Emit, Token));
        Assert.Equal(409, await service.RunAsync(Scope.AgentName, false, run, Emit, Token));
        Assert.Equal([EvaluationEventType.RunAccepted, EvaluationEventType.Progress, EvaluationEventType.Terminal],
            events.Select(x => x.Event));
        Assert.Equal(2, transport.Attempts);
        var report = events[^1].Report!;
        Assert.Equal(EvaluationExecutionStatus.Complete, report.ExecutionStatus);
        Assert.Equal(EvaluationRetentionStatus.NotRequested, report.RetentionStatus);
        Assert.Equal(EvaluationPairClassification.Improvement, Assert.Single(report.Pairs!).Classification);
        Assert.Equal(0, Assert.Single(report.Checks).TurnIndex);
        Assert.DoesNotContain("private-output", JsonSerializer.Serialize(events), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, EvaluationExecutionStatus.Interrupted)]
    [InlineData(false, EvaluationExecutionStatus.Cancelled)]
    public async Task Run_StopAtAcceptance(bool disconnected, string expected)
    {
        var transport = new OfflineHost();
        var store = new EvaluationEvidenceTests.Store();
        var service = Service(transport, store);
        var request = Request with { Retention = true };
        var preview = (await service.PreviewAsync(Scope.AgentName, true, request, Token)).Preview!;
        var run = new RunEvaluationRequest { Request = request, PreviewDigest = preview.PreviewDigest! };
        using var connection = CancellationTokenSource.CreateLinkedTokenSource(Token);
        async Task Emit(EvaluationEvent item, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (item.Event != EvaluationEventType.RunAccepted)
                return;
            if (disconnected)
                await connection.CancelAsync();
            else
            {
                Assert.False(await service.CancelAsync(Scope.AgentName, false, item.RunId, token));
                Assert.True(await service.CancelAsync(Scope.AgentName, true, item.RunId, token));
            }
        }
        Assert.Equal(200, await service.RunAsync(Scope.AgentName, true, run, Emit, connection.Token));
        Assert.Equal(0, transport.Attempts);
        Assert.Equal(expected, store.Saved!.ExecutionStatus);
    }

    [Fact]
    public void Project_MatchedRegressionAndUnrun()
    {
        var check = new TrialSummary.Check("answer", 1, "pass", true, "matched");
        var summary = new ComparisonReport.Summary("v1", "provider", "greeting", 1, "answer", "mandatory",
            null, "pass", 1, 1, 0, 0, 0, 0, 0, null);
        var candidate = summary with { Revision = "v2", Passed = 0, Failed = 1, Verdict = "fail" };
        var pair = new ComparisonReport.Pair("greeting", 1, new("passed", [check], 4),
            new("failed", [check with { Verdict = "fail", Reason = "mismatch" }], 5), true, [], "regression");
        var report = new ComparisonReport(1, "revision", "pack", "1", "digest", "v1", "v2", [], [pair],
            [summary, candidate], [new("v1", "provider", null, null, 1, "USD", "1")], 9, "complete");
        var result = OperationalEvaluationReport.Project(report, 2, 0);
        Assert.Equal("fail", Assert.Single(result.Checks).Verdict);
        Assert.Equal(EvaluationPairClassification.Regression, Assert.Single(result.Pairs).Classification);
        Assert.Equal(1, result.Pairs[0].MatchedSamples);
        Assert.Null(result.Usage!.TotalTokens);
        var cancelled = OperationalEvaluationReport.Project(report with
        {
            Status = "cancelled",
            Pairs = [pair with { Candidate = new("unrun", [], null) }],
            Summaries = [summary, candidate with { Verdict = "inconclusive", Unrun = 1, Failed = 0 }],
        }, 1, 0);
        Assert.Equal(EvaluationExecutionStatus.Cancelled, cancelled.ExecutionStatus);
        Assert.Equal(EvaluationPairClassification.Unrun, Assert.Single(cancelled.Pairs).Classification);
        Assert.Equal(0, cancelled.Pairs[0].MatchedSamples);
    }

    [Fact]
    public async Task Dispatch_ReservesRetriesAcrossClients()
    {
        using var budget = new EvaluationBudget(5, TimeSpan.FromSeconds(30), 5, _clock, Token);
        var guard = new OperationalEvaluationDispatch(1, _ => Task.FromResult(true));
        var transport = new Transport();
        var profile = new EvaluationComparisonOptions.Profile(AgentType.Ollama, "model", "1", new("https://example.com"),
            1024, 128, 1, "price");
        using var first = new HttpClient(new EvaluationBudgetHandler(budget, profile, transport, guard));
        using var second = new HttpClient(new EvaluationBudgetHandler(budget, profile, transport, guard));
        foreach (var client in new[] { first, first, second })
        {
            using var response = await client.PostAsJsonAsync(profile.Endpoint, new { max_tokens = 10 }, Token);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        }
        await Assert.ThrowsAsync<InvalidOperationException>(() => second.PostAsJsonAsync(profile.Endpoint, new { max_tokens = 10 }, Token));
        Assert.Equal(3, transport.Attempts);
        Assert.Equal(3, budget.Attempts);
        Assert.Equal(1, guard.Retries);
    }

    private OperationalEvaluationRunService Service(OfflineHost host, EvaluationEvidenceTests.Store store)
    {
        var operational = Options.Create(new OperationalEvaluationOptions { HistoryEnabled = true });
        var factory = new EvaluationAgentFactory(null!, host, NullLoggerFactory.Instance, new AgentDefinitionEvaluatorTests.NullCredentialStore());
        var runner = new EvaluationTrialRunner(factory, AgentDefinitionEvaluatorTests.CreateBinder(), NullLoggerFactory.Instance);
        return new(_clock, host, new ConfiguredActorContext(), Planner(history: true),
            new(null!, runner, factory, Options.Create(new EvaluationComparisonOptions()), _clock, host),
            new(operational, _clock, store));
    }

    private OperationalEvaluationPreviewService Planner(string price = "price", decimal? cost = 1, bool history = false,
        bool scriptedChat = false)
    {
        var original = AgentDefinitionTestData.CreateDefinition();
        var baseline = original with { Version = "v1", Agent = original.Agent with { IncludeRuntimeContext = false } };
        var store = new EvaluationExperimentPlannerTests.ScopedStore(baseline, baseline with { Version = "v2" });
        var credentials = new AgentDefinitionEvaluatorTests.NullCredentialStore();
        var config = Options.Create(new EvaluationComparisonOptions
        {
            MaximumSpend = 10,
            Profiles = new()
            {
                ["test"] = new(AgentType.Ollama, baseline.Provider.ModelName, "1", baseline.Provider.Endpoint!,
                    4096, 512, cost, price),
            },
        });
        var operational = Options.Create(new OperationalEvaluationOptions { HistoryEnabled = history, ScriptedChatEnabled = scriptedChat });
        return new(operational, config, _clock, new ApprovedEvaluationSuiteCatalog(operational),
            new(store, new(null!, null!, credentials, store, null!), AgentDefinitionEvaluatorTests.CreateBinder(), config, credentials),
            new(_keys, _clock));
    }

    private sealed class OfflineHost : IHttpMessageHandlerFactory, IHostApplicationLifetime, ITenantContext
    {
        public string TenantId => Scope.TenantId;
        public CancellationToken ApplicationStarted => default;
        public CancellationToken ApplicationStopping => default;
        public CancellationToken ApplicationStopped => default;
        internal int Attempts { get; private set; }

        public void StopApplication() => throw new NotSupportedException();
        public HttpMessageHandler CreateHandler(string name) => new Chat(this);

        private sealed class Chat(OfflineHost host) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new
                    {
                        model = "test-model",
                        created_at = "2026-01-01T00:00:00Z",
                        message = new { role = "assistant", content = ++host.Attempts == 1 ? "private-output" : "hello" },
                        done = true,
                        done_reason = "stop",
                        prompt_eval_count = 3,
                        eval_count = 1,
                    }),
                });
        }
    }

    private sealed class Transport : HttpMessageHandler
    {
        internal int Attempts { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Attempts++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        }
    }
}

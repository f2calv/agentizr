using CasCap.AgentRuntime.Contracts.V1.Constants;
using CasCap.Client.Constants;
using CasCap.Client.Pages;
using Microsoft.AspNetCore.Components;
using MudBlazor;
using System.Text;
using System.Text.Json;
using static CasCap.Tests.Integration.AdministrationComponentTestRenderer;

namespace CasCap.Tests.Integration;

/// <summary>Exercises the browser evaluation workflow over synthetic HTTP, without providers or storage.</summary>
[Trait("Category", "Integration")]
public sealed class OperationalEvaluationUiTests
{
    private static Dictionary<string, object?> Scope => new() { ["AppId"] = "sample", ["AgentName"] = "assistant" };

    [Fact]
    public async Task Select_Preview_Invalidate_ConfirmOnce()
    {
        using var handler = new EvaluationHandler();
        var html = await RenderAsync<OperationalEvaluationRunner>(handler, Scope, "", async (root, controls) =>
        {
            Assert.Contains(controls.OfType<MudTooltip>(), tooltip => tooltip.Text == "Repeat a pending question.");
            Assert.Equal("first: Repeat a pending question.", controls.OfType<MudCheckBox<bool>>().Single(c => c.Label == "first").AriaLabel);
            await controls.OfType<MudCheckBox<bool>>().Single(c => c.Label == "second").ValueChanged.InvokeAsync(false);
            Assert.Contains("1 of 2 selected", root.ToHtmlString(), StringComparison.Ordinal);
            Assert.DoesNotContain("Select at least one case.", root.ToHtmlString(), StringComparison.Ordinal);
            await controls.OfType<MudSelect<string>>().Single(c => c.Label == "Profile").ValueChanged.InvokeAsync("compact");
            await ClickAsync(controls, "preview");
            Assert.Contains("pricing-v1", root.ToHtmlString(), StringComparison.Ordinal);
            Assert.Equal(EvaluationSelectionKind.ExploratorySubset, handler.Selection!.Selection.Kind);
            Assert.Equal(EvaluationModality.Chat, handler.Selection.Modality);
            Assert.Equal("first", Assert.Single(handler.Selection.Selection.CaseIds!));
            Assert.Equal("compact", handler.Selection.ProfileId);
            Assert.False(handler.Selection.Retention);
            await controls.OfType<MudCheckBox<bool>>().Single(c => c.Label == "Retain redacted evidence").ValueChanged.InvokeAsync(true);
            Assert.DoesNotContain("Confirm and run", root.ToHtmlString(), StringComparison.Ordinal);
            await ClickAsync(controls, "preview");
            var confirm = Button(controls, "confirm").OnClick;
            await confirm.InvokeAsync(new());
            await confirm.InvokeAsync(new());
        });
        Assert.Equal(1, handler.Runs);
        Assert.Contains("regression", html, StringComparison.Ordinal);
        Assert.Contains("retained", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Progress_Cancel_KeepTransientReport()
    {
        using var handler = new EvaluationHandler { Pause = true };
        var html = await RenderAsync<OperationalEvaluationRunner>(handler, Scope, "", async (root, controls) =>
        {
            await ClickAsync(controls, "preview");
            var pending = ClickAsync(controls, "confirm");
            Assert.Contains("grading", root.ToHtmlString(), StringComparison.Ordinal);
            Assert.Contains("321", root.ToHtmlString(), StringComparison.Ordinal);
            await ClickAsync(controls, "cancel");
            Assert.True(handler.Cancelled);
            handler.Resume.SetResult();
            await pending;
        });
        Assert.Contains("cancelled", html, StringComparison.Ordinal);
        Assert.Contains("notRequested", html, StringComparison.Ordinal);
        Assert.Contains("unrun", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, "interrupted")]
    [InlineData(HttpStatusCode.Conflict, "stale")]
    [InlineData(HttpStatusCode.Forbidden, "not assigned")]
    public async Task RunFailure(HttpStatusCode status, string message)
    {
        using var handler = new EvaluationHandler { Failure = status };
        var html = await RenderAsync<OperationalEvaluationRunner>(handler, Scope, "", async (_, controls) =>
        {
            await ClickAsync(controls, "preview");
            await ClickAsync(controls, "confirm");
        });
        Assert.Contains(message, html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("private detail", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Confirm and run", html, StringComparison.Ordinal);
        Assert.Equal(1, handler.Runs);
    }

    [Fact]
    public async Task ExpiredPreview()
    {
        using var handler = new EvaluationHandler { Expired = true };
        var html = await RenderAsync<OperationalEvaluationRunner>(handler, Scope, "",
            (_, controls) => ClickAsync(controls, "preview"));
        Assert.Contains("expired", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Confirm and run", html, StringComparison.Ordinal);
        Assert.Equal(0, handler.Runs);
    }

    [Fact]
    public async Task ReopenRetainedPair()
    {
        using var handler = new EvaluationHandler();
        var html = await RenderAsync<OperationalEvaluationHistory>(handler, Scope, "?runId=run");
        Assert.Contains("Matched improvements: 1", html, StringComparison.Ordinal);
        Assert.Contains("regressions: 1", html, StringComparison.Ordinal);
        Assert.Contains("unchanged: 1", html, StringComparison.Ordinal);
        Assert.Contains("Mandatory failures: 1", html, StringComparison.Ordinal);
        Assert.Contains("missingAnswer", html, StringComparison.Ordinal);
        Assert.Contains("Delete retained evidence", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task IncompatibleComparison()
    {
        using var handler = new EvaluationHandler();
        var html = await RenderAsync<OperationalEvaluationComparison>(handler,
            new() { ["Report"] = Report(false) with { Conditions = Conditions with { Compatible = false, ConditionDifferences = ["model"] } } }, "");
        Assert.Contains("incompatible", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("regression", html, StringComparison.Ordinal);
    }

    private static MudButton Button(IReadOnlyList<IComponent> controls, string action) =>
        controls.OfType<MudButton>().Last(c => Equals(c.Tag, action));

    private static Task ClickAsync(IReadOnlyList<IComponent> controls, string action) =>
        Button(controls, action).OnClick.InvokeAsync(new());

    private static EvaluationConditions Conditions => new()
    {
        SuiteId = "suite",
        SuiteRevision = "v1",
        SelectedCaseIds = ["first", "second"],
        FixtureDigest = "fixture",
        GraderRevision = "grader",
        Modality = EvaluationModality.Chat,
        EvidenceOrigin = EvaluationEvidenceOrigin.Scripted,
        Baseline = new() { Version = "v1" },
        Candidate = new() { Version = "v2" },
        Compatible = true,
        PricingRevision = "pricing-v1",
    };

    private static EvaluationEvidence Report(bool retained) => new()
    {
        EvidenceSchemaVersion = 1,
        RunId = "run",
        SuiteId = "suite",
        SuiteRevision = "v1",
        SelectionKind = EvaluationSelectionKind.Full,
        Modality = EvaluationModality.Chat,
        EvidenceOrigin = EvaluationEvidenceOrigin.Scripted,
        BaselineVersion = "v1",
        CandidateVersion = "v2",
        ConditionsDigest = "conditions",
        Conditions = Conditions,
        ExecutionStatus = EvaluationExecutionStatus.Complete,
        RetentionStatus = retained ? EvaluationRetentionStatus.Retained : EvaluationRetentionStatus.NotRequested,
        AcceptedAt = DateTimeOffset.UtcNow,
        ExpiresAt = null,
        Checks = [new() { CaseId = "first", CheckId = "answer", TurnIndex = 1, Mandatory = true, Verdict = "fail", ReasonCode = "missingAnswer" }],
        Pairs = [new() { CaseId = "first", Matched = true, Classification = EvaluationPairClassification.Regression },
            new() { CaseId = "first", TurnIndex = 1, Matched = true, Classification = EvaluationPairClassification.Improvement },
            new() { CaseId = "first", TurnIndex = 2, Matched = true, Classification = EvaluationPairClassification.Unchanged },
            new() { CaseId = "second", Matched = false, Classification = EvaluationPairClassification.Unrun }],
    };

    private sealed class EvaluationHandler : HttpMessageHandler
    {
        public EvaluationRequest? Selection { get; private set; }
        public int Runs { get; private set; }
        public bool Pause { get; init; }
        public bool Expired { get; init; }
        public bool Cancelled { get; private set; }
        public TaskCompletionSource Resume { get; } = new();
        public HttpStatusCode? Failure { get; init; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == AdministrationRoutes.Session)
                return Json(new { antiforgeryToken = "test" });
            const string definitions = "/admin/api/apps/sample/agents/assistant/definitions";
            if (path == definitions)
                return Json(new
                {
                    items = new[] { new { definitionVersion = "v2", changedProperties = Array.Empty<string>() },
                    new { definitionVersion = "v1", changedProperties = Array.Empty<string>() } },
                    totalCount = 2
                });
            const string runs = definitions + "/evaluations";
            Assert.True(request.Headers.CacheControl?.NoStore);
            if (path == runs + "/history/run")
                return Json(Report(true));
            if (path == runs + "/suites")
                return Json(new EvaluationSuiteResponse[]
                {
                    new() { SuiteId = "audio", SuiteRevision = "v1", DisplayName = "Audio only", GraderRevision = "grader", Modalities = ["syntheticAudio"] },
                    new() { SuiteId = "suite", SuiteRevision = "v1", DisplayName = "Chat", GraderRevision = "grader",
                        Modalities = ["chat"], CaseIds = ["first", "second"], ProfileIds = ["compact"],
                        CaseDescriptions = new Dictionary<string, string> { ["first"] = "Repeat a pending question." } },
                });
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("test", Assert.Single(request.Headers.GetValues(AdministrationRoutes.AntiforgeryHeaderName)));
            if (path == runs + "/preview")
            {
                Selection = await request.Content!.ReadFromJsonAsync<EvaluationRequest>(cancellationToken);
                return Json(new EvaluationPreview
                {
                    Ready = true,
                    PreviewDigest = "approved",
                    ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(Expired ? -1 : 1),
                    Budget = Selection!.Limits,
                    UnsupportedReasons = [],
                    Conditions = Conditions with
                    {
                        SelectedCaseIds = Selection.Selection.CaseIds ?? Conditions.SelectedCaseIds,
                        ProfileId = Selection.ProfileId,
                    },
                });
            }
            if (path == runs + "/run/cancel")
            {
                Cancelled = true;
                return new(HttpStatusCode.Accepted);
            }
            Assert.Equal(runs, path);
            Assert.Equal("text/event-stream", Assert.Single(request.Headers.Accept).MediaType);
            Runs++;
            var body = await request.Content!.ReadFromJsonAsync<RunEvaluationRequest>(cancellationToken);
            Assert.Equal("approved", body!.PreviewDigest);
            Assert.Equal(JsonSerializer.Serialize(Selection), JsonSerializer.Serialize(body.Request));
            if (Failure is { } failure && failure != HttpStatusCode.OK)
                return new(failure) { Content = new StringContent("private detail") };
            var report = Report(body.Request.Retention) with { ExecutionStatus = Pause ? "cancelled" : "complete" };
            var prefix = "event: runAccepted\ndata: {\"event\":\"runAccepted\",\"runId\":\"run\",\"executionStatus\":\"accepted\"}\n\n"
                + "event: progress\ndata: {\"event\":\"progress\",\"runId\":\"run\",\"executionStatus\":\"running\",\"stage\":\"grading\",\"elapsedMilliseconds\":321}\n\n";
            var terminal = JsonSerializer.Serialize(new { @event = "terminal", runId = "run", report.ExecutionStatus, report }, JsonSerializerOptions.Web);
            var content = new StreamContent(new EventStream(prefix, Failure is null ? $"event: terminal\ndata: {terminal}\n\n" : "",
                Pause ? Resume.Task : Task.CompletedTask));
            content.Headers.ContentType = new("text/event-stream");
            return new(HttpStatusCode.OK) { Content = content };
        }

        private static HttpResponseMessage Json(object body) => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };
    }

    private sealed class EventStream(string prefix, string terminal, Task resume) : MemoryStream(Encoding.UTF8.GetBytes(prefix + terminal))
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Position >= prefix.Length)
                await resume.WaitAsync(cancellationToken);
            else
                buffer = buffer[..Math.Min(buffer.Length, prefix.Length - (int)Position)];
            return await base.ReadAsync(buffer, cancellationToken);
        }
    }
}

using CasCap.AgentRuntime.Contracts.V1;
using System.Text.Json;
using static CasCap.Services.EvaluationApproval;

namespace CasCap.Services;

/// <summary>Fixed, reviewed event replay. A live call session has no enforceable per-response cost ceiling.</summary>
internal sealed class RealtimeTextEvaluationAdapter
{
    /// <summary>Only an explicit offline profile can select a scripted transport.</summary>
    internal const string Profile = "scripted";
    private const string Suite = "realtime-replay";
    private const string Grader = "realtime-v1";
    private const string Retry = "retry";
    private const string Events = "events";
    private const string Correct = "amber";
    private const string Incorrect = "blue";
    private const string Accept = "accept";
    private const string Reject = "reject";
    private readonly string _modality;
    private readonly int _requests;
    private readonly SyntheticAudioEvaluationAdapter? _audio;

    private RealtimeTextEvaluationAdapter(string modality, int turns)
    {
        _modality = modality;
        if (modality == EvaluationModality.SyntheticAudio)
            _audio = new();
        _requests = checked(turns * (_audio is null ? 1 : SyntheticAudioEvaluationAdapter.Operations));
        AudioUnits = _audio is null ? 0 : (long)_requests * SyntheticAudioEvaluationAdapter.Duration;
    }

    /// <summary>Cumulative input, synthesis and transcription milliseconds for both revisions.</summary>
    internal long AudioUnits { get; }

    private sealed record Frame(string? Input, string? Interpretation, string Response,
        OperationalEvaluationObservation.Timeline Timeline, string? Diagnosis = null);

    private sealed record Dimension : EvaluationCheck.Constraint;

    /// <summary>Only the exact reviewed replay fixture is executable, including its event traces.</summary>
    internal static bool Supports(ApprovedEvaluationSuite suite) =>
        suite.Descriptor is
        {
            SuiteId: Suite, SuiteRevision: "1", GraderRevision: Grader, ProfileIds: [Profile],
            Modalities: [EvaluationModality.RealtimeText, EvaluationModality.SyntheticAudio]
        }
        && Digest(suite.Pack) == Digest(Sample().Pack);

    /// <summary>Resolve before credential lookup or provider construction; never silently substitute chat or offline data.</summary>
    internal static RealtimeTextEvaluationAdapter Create(EvaluationRequest request, ApprovedEvaluationSuite suite)
    {
        if (request.ProfileId != Profile || request.SuiteId != Suite || request.SuiteRevision != "1"
            || request.Modality is not (EvaluationModality.RealtimeText or EvaluationModality.SyntheticAudio))
            throw new NotSupportedException("No bounded realtime provider.");
        var turns = checked(2 * suite.TrialsPerCase * suite.Pack.Cases.Sum(c => c.Turns.Count));
        var replay = new RealtimeTextEvaluationAdapter(request.Modality, turns);
        if (request.Limits.MaxRequests < replay._requests || request.Limits.MaxAudioUnits < replay.AudioUnits)
            throw new ValidationException("Insufficient requests or audio budget for the selected cases.");
        return replay;
    }

    /// <summary>Pin instructions and available turn settings without granting any executable tools.</summary>
    internal EvaluationComparisonPlanner.Resolution Resolve(ComparisonRequest request, EvaluationPack pack,
        AgentDefinition[] definitions, int approvalSeconds)
    {
        var conditions = definitions.Select(d => new ComparisonPreview.Condition(d.Version, Profile, Suite, Profile,
            Digest(d.Realtime?.Tools ?? []), "1", Digest(new { _modality, d.Realtime }), _modality, Grader, [])).ToArray();
        var plan = new ComparisonPreview.ResolvedPlan(pack.Cases.Count, request.TrialsPerCase, _requests,
            Math.Min(request.Limits.MaxElapsedSeconds, approvalSeconds), 0, [_modality], request.Limits.Currency,
            [], "offline-v1", [], Digest(request.Pack), conditions);
        var expanded = pack with
        {
            Cases = [.. pack.Cases.Select(item => item with
            {
                Turns = [.. item.Turns.Select((turn, index) => Expand(turn, item.Id, index))],
            })],
        };
        return new(plan, Digest(new { request, definitions, plan }), expanded,
            [.. definitions.Select(d => new EvaluationComparisonPlanner.Revision(d, null, []))], null, this);
    }

    /// <summary>Use the same mandatory dimensions for scoring and retained coverage validation.</summary>
    internal static EvaluationTurn Expand(EvaluationTurn turn, string id, int index)
    {
        var dimensions = new List<string> { "recognition", "segmentation", "interpretation" };
        if (id == Retry)
            dimensions.Add(index switch { 0 => "diagnosis", 1 => Retry, _ => "correction" });
        return turn with { Checks = [.. turn.Checks, .. dimensions.Select(name => new EvaluationCheck(name, "mandatory", new Dimension()))] };
    }

    /// <summary>Replay one independent conversation, resetting prior decisions on every revision and repetition.</summary>
    internal async Task<EvaluationTrial> RunAsync(string version, EvaluationCase item, int repetition, EvaluationBudget budget,
        OperationalEvaluationDispatch dispatch)
    {
        var frames = JsonSerializer.Deserialize<Frame[]>(item.Metadata![Events])!;
        var checks = new List<EvaluationVerdict>();
        foreach (var (index, turn) in item.Turns.Index())
        {
            var frame = frames[index];
            var input = frame.Input;
            if (_audio is not null)
                input = await _audio.TranscribeAsync(turn.UserMessage, frame.Input, frame.Timeline, dispatch, budget);
            else
                await dispatch.ReserveAsync(budget, 0, false, budget.Token);
            var reply = new TurnObservation(index + 1, false, frame.Response, [], null);
            var response = AgentEvaluationGrader.Grade(turn, reply, turn.Checks.Single(x => x.Rule is EvaluationCheck.Answer));
            checks.Add(AgentEvaluationGrader.Grade(turn, reply, turn.Checks.Single(x => x.Rule is EvaluationCheck.Tool)));
            var observation = OperationalEvaluationObservation.Observe(item.Id, index + 1, turn.UserMessage, input, frame.Timeline,
                frame.Interpretation is null ? null : frame.Interpretation == turn.UserMessage,
                response.Verdict switch { "pass" => true, "fail" => false, _ => null });
            if (item.Id == Retry)
                observation = ObserveRetry(observation, item, frames, index);
            checks.AddRange(EvaluationVerdictCalculator.Grade(observation));
        }
        var status = checks.Any(c => c.Verdict == "fail") ? "failed"
            : checks.Any(c => c.Verdict != "pass") ? "incomplete" : "passed";
        return new(item.Id, repetition, version, [], status, TimeSpan.Zero) { Checks = checks };
    }

    private static OperationalEvaluationObservation ObserveRetry(
        OperationalEvaluationObservation observation,
        EvaluationCase item,
        Frame[] frames,
        int index
    )
    {
        var message = item.Turns[index].UserMessage;
        var frame = frames[index];
        return observation with
        {
            DiagnosisMatched = frame.Diagnosis is null ? null : frame.Diagnosis == message,
            ConsistentAcceptance = index > 0 && message == item.Turns[index - 1].UserMessage
                ? frame.Response == frames[index - 1].Response : null,
            CorrectionAccepted = index > 0 && message != item.Turns[index - 1].UserMessage
                ? message == Correct && frame.Response == Accept : null,
        };
    }

    /// <summary>Matching text and audio inputs, including a wrong diagnosis, unchanged retry and correction.</summary>
    internal static ApprovedEvaluationSuite Sample()
    {
        var descriptor = new EvaluationSuiteResponse
        {
            SuiteId = Suite,
            SuiteRevision = "1",
            DisplayName = "Scripted realtime replay",
            CaseDescriptions = new Dictionary<string, string>
            {
                ["intact"] = "Replay a complete turn with the expected transcript and response.",
                ["silence"] = "Replay a quiet interval with no speech to recognise.",
                ["early"] = "Check what happens when the turn ends before the speaker finishes.",
                ["interrupted"] = "Replay an interruption during a turn.",
                ["altered"] = "Check whether a changed transcript is distinguished from a wrong response.",
                ["missing"] = "Replay speech without a transcript. Missing evidence cannot prove recognition.",
                [Retry] = "Compare feedback on the same wrong answer twice, then a corrected answer.",
            },
            GraderRevision = Grader,
            Modalities = [EvaluationModality.RealtimeText, EvaluationModality.SyntheticAudio],
            ProfileIds = [Profile],
        };
        static CasePack.Case Scenario(string id, params Frame[] frames)
        {
            var turns = frames.Select((_, i) =>
            {
                var wrong = id == Retry && i < 2;
                return new CasePack.Turn(wrong ? Incorrect : Correct,
                    [new("response", "answer", "mandatory", JsonSerializer.SerializeToElement(new { containsAny = new[] { wrong ? Reject : Accept } })),
                     new("tools", "tool", "mandatory", JsonElement.Parse("""{"maximumCalls":0}"""))]);
            }).ToArray();
            return new(id, turns, Metadata: new Dictionary<string, string> { [Events] = JsonSerializer.Serialize(frames) });
        }
        var intact = new Frame(Correct, Correct, Accept, new(900, 1000, 1200));
        var wrong = intact with { Input = Incorrect, Interpretation = Incorrect };
        var pack = new CasePack(1, Suite, descriptor.SuiteRevision,
        [
            Scenario("intact", intact),
            Scenario("silence", intact with { Input = null, Interpretation = null, Timeline = new(null, 1000, 1200, Silence: true) }),
            Scenario("early", intact with { Timeline = new(900, 400, 600) }),
            Scenario("interrupted", intact with { Timeline = new(900, 500, 700, Interrupted: true) }),
            Scenario("altered", wrong),
            Scenario("missing", intact with { Input = null }),
            Scenario(Retry, wrong with { Response = Reject, Diagnosis = "green" }, wrong, intact),
        ]);
        return new(descriptor, "Compare recognition, timing and feedback on synthetic event sequences.", pack);
    }
}

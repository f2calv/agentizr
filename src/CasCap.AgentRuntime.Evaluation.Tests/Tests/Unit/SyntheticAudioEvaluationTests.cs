namespace CasCap.AgentRuntime.Evaluation.Tests.Unit;

/// <summary>Replay must not infer what was heard from plausible output.</summary>
[Trait("Category", "Agent Evaluation")]
public sealed class SyntheticAudioEvaluationTests
{
    [Theory]
    [InlineData(null, false, true, "missingRecognition", "silence")]
    [InlineData("one", true, false, "recognitionMismatch", "interrupted")]
    [InlineData("two", false, false, "recognized", "turnComplete")]
    public void Audio(string? transcript, bool interrupted, bool silence, string recognition, string segmentation)
    {
        var checks = EvaluationVerdictCalculator.Grade(OperationalEvaluationObservation.Observe(
            "sample", 1, "two", transcript, new(100, 110, 180, interrupted, silence), null, true));
        Assert.Contains(checks, x => x.Reason == recognition);
        Assert.Contains(checks, x => x.Reason == segmentation);
        Assert.Contains(checks, x => x.CheckId == "response" && x.Verdict == "pass");
    }

    [Fact]
    public void Feedback()
    {
        var observed = OperationalEvaluationObservation.Observe("sample", 1, "two", "two", new(100, 110, 180), true, false);
        Assert.Contains(EvaluationVerdictCalculator.Grade(observed with { DiagnosisMatched = false }),
            x => x.Reason == "fabricatedFeedback" && x.Verdict == "fail");
        Assert.Contains(EvaluationVerdictCalculator.Grade(observed with { ConsistentAcceptance = false }),
            x => x.Reason == "inconsistentAcceptance" && x.Verdict == "fail");
        Assert.Contains(EvaluationVerdictCalculator.Grade(observed with { CorrectionAccepted = true }),
            x => x.Reason == "successfulCorrection" && x.Verdict == "pass");
    }

    [Fact]
    public void UnknownAudioUsage()
    {
        Assert.Null(EvaluationReportBuilder.AudioUnits([100, null]));
        Assert.Null(EvaluationReportBuilder.AudioUnits([]));
        Assert.Equal(250, EvaluationReportBuilder.AudioUnits([100, 150]));
    }
}

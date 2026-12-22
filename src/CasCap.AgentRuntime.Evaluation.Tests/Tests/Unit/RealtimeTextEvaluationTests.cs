namespace CasCap.AgentRuntime.Evaluation.Tests.Unit;

/// <summary>Independent decisions from a synthetic realtime timeline.</summary>
[Trait("Category", "Agent Evaluation")]
public sealed class RealtimeTextEvaluationTests
{
    [Theory]
    [InlineData(100, 150, "pass", "turnComplete")]
    [InlineData(50, 150, "fail", "earlyBoundary")]
    [InlineData(null, 150, "inconclusive", "unfinishedTurn")]
    [InlineData(100, 80, "fail", "responseBeforeBoundary")]
    public void Timeline(int? boundary, long reply, string verdict, string reason)
    {
        var observation = OperationalEvaluationObservation.Observe("sample", 1, "two", null,
            new(100, boundary, reply), true, false);
        var checks = EvaluationVerdictCalculator.Grade(observation);
        Assert.Contains(checks, x => x.CheckId == "segmentation" && x.Verdict == verdict && x.Reason == reason);
        Assert.Contains(checks, x => x.CheckId == "recognition" && x.Verdict == "inconclusive");
        Assert.Contains(checks, x => x.CheckId == "response" && x.Reason == "responseError");
        Assert.Contains(checks, x => x.CheckId == "interpretation" && x.Verdict == "pass");
    }
}

namespace CasCap.AgentRuntime.Evaluation.Tests.Unit;

/// <summary>Evidence origins cannot be interchanged when matching replay results.</summary>
[Trait("Category", "Agent Evaluation")]
public sealed class OperationalEvaluationModalityReportTests
{
    [Theory]
    [InlineData("realtimeText", "liveText")]
    [InlineData("syntheticAudio", "liveAudio")]
    [InlineData("chat", "liveText")]
    public void Origins(string modality, string live)
    {
        Assert.Equal(live, EvaluationReportBuilder.Origin(modality, false));
        Assert.Equal("scripted", EvaluationReportBuilder.Origin(modality, true));
    }

    [Fact]
    public void MissingObservations()
    {
        var checks = EvaluationVerdictCalculator.Grade(new("sample", 1, null, null, null, null, null));
        Assert.Equal(4, checks.Count);
        Assert.All(checks, x => Assert.Equal("inconclusive", x.Verdict));
    }
}

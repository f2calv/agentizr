using static CasCap.TestData.ConsumerParityTestData;

namespace CasCap.AgentRuntime.Evaluation.Tests.Unit;

/// <summary>Grades each synthetic turn without a provider or a semantic judge.</summary>
[Trait("Category", "Agent Evaluation")]
public sealed class ConsumerParityPackTests
{
    [Theory]
    [InlineData(Tools, Baseline)]
    [InlineData(Tools, Candidate)]
    [InlineData(Conversation, Baseline)]
    [InlineData(Conversation, Candidate)]
    public void Grade(string family, string revision)
    {
        var data = Load(family);
        Assert.NotEmpty(data.Partitions);
        foreach (var partition in data.Partitions)
        {
            var pack = data.Pack(partition);
            Assert.Null(EvaluationPackValidator.Validate(pack));
            foreach (var (i, item) in pack.Cases.Index())
                foreach (var (j, turn) in item.Turns.Index())
                {
                    var script = partition.Cases[i].Turns[j].Select(revision);
                    foreach (var id in script.Fail?.Keys.AsEnumerable() ?? [])
                        Assert.Contains(turn.Checks, c => c.Id == id);
                    var observation = new TurnObservation(j + 1, turn.ExpectedContinuation == "follow-up-required",
                        script.Text, Calls(turn, script), null);
                    foreach (var check in turn.Checks)
                    {
                        var result = AgentEvaluationGrader.Grade(turn, observation, check);
                        Assert.Equal(script.Expected(check.Id, scriptedJudge: false), (result.Verdict, result.Reason));
                    }
                }
        }
    }

    private static List<RecordedToolCall> Calls(EvaluationTurn turn, Script script)
    {
        List<RecordedToolCall> calls = [];
        foreach (var call in script.Calls ?? [])
        {
            var index = calls.Count(c => c.ToolName == call.Name);
            var responses = turn.ToolResponses?.GetValueOrDefault(call.Name);
            JsonElement? response = responses is not null && index < responses.Length ? responses[index] : null;
            var write = call.Name == Write;
            var arguments = JsonSerializer.Serialize(call.Arguments ?? []);
            var disposition = write ? ToolDisposition.SideEffect : ToolDisposition.Query;
            calls.Add(new("script", call.Name, disposition, arguments, write || response.HasValue) { FixtureResponse = response });
        }
        return calls;
    }
}

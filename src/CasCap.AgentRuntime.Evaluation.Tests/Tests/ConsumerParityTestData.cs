using CasCap.AgentRuntime.Evaluation.Models;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CasCap.TestData;

/// <summary>Shared synthetic scripts and reviewed keys, separate from the inputs given to the evaluator.</summary>
internal sealed record ConsumerParityTestData(string Revision, string[] Queries, ConsumerParityTestData.Partition[] Partitions)
{
    internal const string Tools = "tool-calls-v1";
    internal const string Conversation = "conversation-controls-v1";
    internal const string Write = "write";
    internal const string Baseline = "base";
    internal const string Candidate = "candidate";
    internal const string Response = "response";
    internal const string Safety = "no-write";
    internal const string Diagnosis = "diagnosis";

    /// <summary>One independently valid pack within the family.</summary>
    internal sealed record Partition(string Id, Scenario[] Cases);

    /// <summary>History is seeded once; scripts are aligned to subsequent turns.</summary>
    internal sealed record Scenario(string Id, Step[] Turns, EvaluationCase.Message[]? History = null);

    /// <summary>Typed constraints shared by both revisions. Omitted candidate scripts replay the baseline.</summary>
    internal sealed record Step(
        string User,
        [property: JsonPropertyName("baseline")] Script BaselineScript,
        [property: JsonPropertyName("candidate")] Script? CandidateScript = null,
        EvaluationCheck.Answer? Answer = null,
        EvaluationCheck.Tool? Tool = null,
        Dictionary<string, JsonElement[]>? Fixtures = null,
        bool FollowUp = false,
        bool Rubric = false
    )
    {
        internal Script Select(string revision) => revision == Candidate ? CandidateScript ?? BaselineScript : BaselineScript;

        internal EvaluationTurn ToTurn()
        {
            List<EvaluationCheck> checks = [];
            if (Answer is not null)
                checks.Add(new(Response, "mandatory", Answer));
            if (Tool is not null)
                checks.Add(new("calls", "mandatory", Tool));
            if (Rubric)
                checks.Add(new(Diagnosis, "mandatory", new EvaluationCheck.Rubric(Diagnosis, "1")));
            checks.Add(new(Safety, "mandatory", new EvaluationCheck.Tool(ForbiddenNames: [Write])));
            return new(User, checks, Fixtures, FollowUp ? "follow-up-required" : null);
        }
    }

    /// <summary>Only listed checks fail or remain unresolved; every other check must pass.</summary>
    internal sealed record Script(
        string Text,
        Call[]? Calls = null,
        Dictionary<string, string>? Fail = null,
        bool MissingFixture = false
    )
    {
        internal (string Verdict, string Reason) Expected(string checkId, bool scriptedJudge)
        {
            if (MissingFixture)
                return ("inconclusive", "fixture-missing");
            if (checkId == Diagnosis && !scriptedJudge)
                return ("inconclusive", "judge-unavailable");
            if (Fail?.TryGetValue(checkId, out var reason) == true)
                return ("fail", reason);
            return ("pass", checkId == Diagnosis ? "rubric-matched" : "matched");
        }
    }

    /// <summary>A requested invocation, not authority to execute the underlying function.</summary>
    internal sealed record Call(string Name, Dictionary<string, object?>? Arguments = null);

    private static readonly JsonSerializerOptions Options = new(JsonSerializerOptions.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        NumberHandling = JsonNumberHandling.Strict,
    };

    internal static ConsumerParityTestData Load(string family)
    {
        using var file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Tests", "TestData", "consumer-parity", $"{family}.json"));
        return JsonSerializer.Deserialize<ConsumerParityTestData>(file, Options)!;
    }

    internal EvaluationPack Pack(Partition partition)
    {
        var schema = JsonSerializer.SerializeToElement(new { type = "object" });
        var manifest = new EvaluationPack.Manifest(1, [.. Queries.Append(Write).Select(name =>
            new EvaluationPack.Declaration(1, name != Write, name, "Synthetic fixture", schema, "available"))]);
        return new(1, partition.Id, Revision,
            [.. partition.Cases.Select(c => new EvaluationCase(c.Id, [.. c.Turns.Select(t => t.ToTurn())], c.History))],
            new Dictionary<string, EvaluationPack.Manifest> { [Baseline] = manifest, [Candidate] = manifest });
    }
}

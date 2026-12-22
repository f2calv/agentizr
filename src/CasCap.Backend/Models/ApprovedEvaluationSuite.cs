using CasCap.AgentRuntime.Contracts.V1;

namespace CasCap.Models;

/// <summary>Operator-approved synthetic input. Only the descriptor is published to the caller.</summary>
internal sealed record ApprovedEvaluationSuite(
    EvaluationSuiteResponse Descriptor,
    string Summary,
    CasePack Pack,
    string FixtureDigest,
    int TrialsPerCase = 1);

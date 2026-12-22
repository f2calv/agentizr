using CasCap.AgentRuntime.Contracts.V1;

namespace CasCap.Abstractions;

/// <summary>Consumer-owned revisioned synthetic suites. Only descriptors may cross the HTTP boundary.</summary>
public interface IApprovedEvaluationSuiteCatalog
{
    /// <summary>Returns the available approved revisions without fixture data.</summary>
    public IReadOnlyList<EvaluationSuiteResponse> List();

    /// <summary>Resolves a validated selection in catalog order or throws a validation exception.</summary>
    public ApprovedEvaluationSuite Resolve(EvaluationRequest request);
}

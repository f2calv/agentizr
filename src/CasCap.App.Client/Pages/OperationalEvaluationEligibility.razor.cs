using Microsoft.AspNetCore.Components;

namespace CasCap.Client.Pages;

/// <summary>Reviews policy and evidence for a candidate before offering a separate activation confirmation.</summary>
public sealed partial class OperationalEvaluationEligibility(AdministrationApiClient apiClient) : CancellableComponentBase
{
    private (string App, string Agent, string Candidate, string? Active)? _loaded;
    private ApiResult<ActivationPolicyState>? PolicyResult { get; set; }
    private ApiResult<ActivationEligibility>? EligibilityResult { get; set; }
    private ActivationEligibility? Review { get; set; }
    private bool _allowed;

    /// <summary>App being administered.</summary>
    [Parameter, EditorRequired]
    public string AppId { get; set; } = string.Empty;

    /// <summary>Agent being administered.</summary>
    [Parameter, EditorRequired]
    public string AgentName { get; set; } = string.Empty;

    /// <summary>Immutable version selected for review.</summary>
    [Parameter, EditorRequired]
    public string CandidateVersion { get; set; } = string.Empty;

    /// <summary>Active version displayed by the parent, or null when inactive.</summary>
    [Parameter, EditorRequired]
    public string? ObservedActiveVersion { get; set; }

    /// <summary>Whether the parent is busy or unable to accept changes.</summary>
    [Parameter]
    public bool Disabled { get; set; }

    /// <summary>Requests explicit confirmation of the reviewed candidate.</summary>
    [Parameter, EditorRequired]
    public EventCallback<string> OnActivate { get; set; }

    /// <summary>Reloads the parent's observed active version and policy together.</summary>
    [Parameter, EditorRequired]
    public EventCallback OnRefresh { get; set; }

    /// <inheritdoc/>
    protected override Task OnParametersSetAsync()
    {
        var target = (AppId, AgentName, CandidateVersion, ObservedActiveVersion);
        if (_loaded == target)
            return Task.CompletedTask;
        _loaded = target;
        _allowed = false;
        PolicyResult = null;
        EligibilityResult = null;
        Review = null;
        return RunAsync(LoadAsync, renew: true);
    }

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        var policy = await apiClient.GetEvaluationActivationPolicyAsync(AppId, AgentName, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        PolicyResult = policy;
        if (policy.Value is { Configured: false, Policy: null, PolicyVersion: null or > 0 })
        {
            _allowed = true;
            return;
        }
        if (policy.Value is not { Configured: true, PolicyVersion: > 0, Policy.RequiredSuites.Count: > 0 } state)
            return;

        var result = await apiClient.GetEvaluationActivationEligibilityAsync(AppId, AgentName, CandidateVersion, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        EligibilityResult = result;
        if (result.Value is not { Requirements: not null } review || review.CandidateVersion != CandidateVersion
            || review.ObservedActiveVersion != ObservedActiveVersion || review.PolicyVersion != state.PolicyVersion
            || !Matches(state.Policy.RequiredSuites, review.Requirements))
            return;
        Review = review;
        _allowed = review.Eligible && review.Requirements.All(item => item.Eligible);
    }

    private static bool Matches(IReadOnlyList<ActivationPolicyRequirement> required, IReadOnlyList<ActivationEligibilityRequirement> observed)
    {
        if (required.Count != observed.Count)
            return false;
        var keys = new HashSet<(string, string, string)>();
        foreach (var item in required)
            if (item is null || !keys.Add((item.SuiteId, item.SuiteRevision, item.Modality)))
                return false;
        return observed.All(item => item?.ReasonCodes is not null && keys.Remove((item.SuiteId, item.SuiteRevision, item.Modality)));
    }

    private Task RequestActivationAsync() =>
        _allowed && !Disabled ? OnActivate.InvokeAsync(CandidateVersion) : Task.CompletedTask;
}

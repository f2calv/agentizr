using CasCap.AgentRuntime.Contracts.V1.Constants;
using Microsoft.AspNetCore.Components;
using System.Text.Json;

namespace CasCap.Client.Pages;

/// <summary>Previews and confirms one connected evaluation within an assigned app.</summary>
public sealed partial class OperationalEvaluationRunner(AdministrationApiClient apiClient, TimeProvider? timeProvider = null)
    : CancellableComponentBase
{
    private (string AppId, string AgentName)? _loaded;
    private ApiStatus? LoadStatus { get; set; }
    private EvaluationSuiteResponse[] _suites = [];
    private EvaluationSuiteResponse? _suite;
    private readonly HashSet<string> _selected = [];
    private readonly List<string> _versions = [];
    private string? _baseline;
    private string? _candidate;
    private string? _profile;
    private string _modality = EvaluationModality.Chat;
    private long _audioMilliseconds;
    private bool _retain;
    private int _requests;
    private int _seconds;
    private decimal _spend;
    private string _currency = string.Empty;
    private bool _busy;
    private bool _cancelling;
    private string? ErrorMessage { get; set; }
    private EvaluationRequest? _request;
    private EvaluationPreview? _preview;
    private EvaluationEvent? _progress;
    private EvaluationEvidence? _report;

    /// <summary>Gets or sets the requested app.</summary>
    [Parameter]
    public string AppId { get; set; } = string.Empty;

    /// <summary>Gets or sets the requested agent.</summary>
    [Parameter]
    public string AgentName { get; set; } = string.Empty;

    /// <summary>Builds the browser link to the agent's runner.</summary>
    public static string Path(string appId, string agentName) => $"{Agents.AgentPath(appId, agentName)}/evaluations";

    private bool Subset => _suite?.CaseIds is { Count: > 0 } cases && _selected.Count != cases.Count;

    private bool Invalid => _baseline is null || _candidate is null || _candidate == _baseline || Subset && _selected.Count == 0
        || _requests < 1 || _seconds < 1 || _spend < 0 || _currency?.Trim().Length != 3;

    private bool Approved => _preview is { Ready: true, PreviewDigest.Length: > 0, ExpiresAt: { } expiry }
        && expiry > (timeProvider ?? TimeProvider.System).GetUtcNow();

    /// <inheritdoc/>
    protected override Task OnParametersSetAsync() =>
        _loaded == (AppId, AgentName) ? Task.CompletedTask : LoadAsync();

    private Task LoadAsync()
    {
        _loaded = (AppId, AgentName);
        LoadStatus = null;
        _busy = _retain = _cancelling = false;
        _progress = null;
        _report = null;
        _baseline = _candidate = null;
        _requests = 100;
        _seconds = 300;
        _spend = 0;
        _currency = "USD";
        _versions.Clear();
        _suites = [];
        SelectSuite(null);
        return RunAsync(async token =>
        {
            var suites = await ResolveAsync(apiClient.GetEvaluationSuitesAsync(AppId, AgentName, token), token);
            if (!suites.IsSuccess || suites.Value is null)
            {
                LoadStatus = suites.IsSuccess ? ApiStatus.Failed : suites.Status;
                return;
            }
            _suites = [.. suites.Value.Where(s => s.Modalities.Count > 0)
                .OrderByDescending(s => s.Modalities.Contains(EvaluationModality.Chat))];
            SelectSuite(_suites.FirstOrDefault());
            await LoadVersionsAsync(token);
        }, renew: true);
    }

    private async Task LoadVersionsAsync(CancellationToken token)
    {
        var page = 1;
        while (_suite is not null)
        {
            var versions = await ResolveAsync(apiClient.GetHistoryAsync(AppId, AgentName, DefinitionHistoryFilter.All, page, 100, token), token);
            if (!versions.IsSuccess || versions.Value is not { } history)
            {
                LoadStatus = versions.IsSuccess ? ApiStatus.Failed : versions.Status;
                return;
            }
            _versions.AddRange(history.Items.Select(item => item.DefinitionVersion));
            _baseline ??= history.Items.FirstOrDefault(item => item.IsActive)?.DefinitionVersion;
            if (_versions.Count >= history.TotalCount || history.Items.Count == 0)
                break;
            page++;
        }
        _baseline ??= _versions.ElementAtOrDefault(1);
        _candidate = _versions.FirstOrDefault(version => version != _baseline);
        LoadStatus = ApiStatus.Success;
    }

    private void SelectSuite(EvaluationSuiteResponse? suite)
    {
        _suite = suite;
        _modality = suite?.Modalities.FirstOrDefault() ?? EvaluationModality.Chat;
        _profile = _modality != EvaluationModality.Chat && suite?.ProfileIds is ["scripted"] ? "scripted" : null;
        _audioMilliseconds = 60000;
        _selected.Clear();
        _selected.UnionWith(suite?.CaseIds ?? []);
        Invalidate();
    }

    private void SelectCase(string id, bool selected)
    {
        if (selected)
            _selected.Add(id);
        else
            _selected.Remove(id);
        Invalidate();
    }

    private void Invalidate()
    {
        _preview = null;
        _request = null;
        ErrorMessage = null;
    }

    private Task PreviewAsync() => RunAsync(async token =>
    {
        if (_busy || Invalid || _suite is null)
            return;
        Invalidate();
        _busy = true;
        _request = new()
        {
            SuiteId = _suite.SuiteId,
            SuiteRevision = _suite.SuiteRevision,
            Selection = Subset
                ? new() { Kind = EvaluationSelectionKind.ExploratorySubset, CaseIds = [.. _suite.CaseIds!.Where(_selected.Contains)] }
                : new() { Kind = EvaluationSelectionKind.Full },
            Modality = _modality,
            ProfileId = string.IsNullOrWhiteSpace(_profile) ? null : _profile,
            BaselineVersion = _baseline!,
            CandidateVersion = _candidate!,
            Retention = _retain,
            Limits = new()
            {
                MaxRequests = _requests,
                MaxElapsedSeconds = _seconds,
                MaxRetries = 0,
                MaxAudioUnits = _modality == EvaluationModality.SyntheticAudio ? _audioMilliseconds : 0,
                MaxEstimatedSpend = _spend,
                Currency = _currency.Trim().ToUpperInvariant(),
            },
        };
        var result = await ResolveAsync(apiClient.PreviewEvaluationAsync(AppId, AgentName, _request, token), token);
        _busy = false;
        if (_request is null)
            return;
        _preview = result.Value;
        if (_preview is null)
            Fail(result.Status, "Preview unavailable. Check the selected versions, cases, currency and limits.");
    });

    private Task ConfirmAsync() => RunAsync(async token =>
    {
        if (_busy || _request is null)
            return;
        if (!Approved)
        {
            Invalidate();
            ErrorMessage = "Approval expired. Preview again.";
            return;
        }
        var run = new RunEvaluationRequest { Request = _request, PreviewDigest = _preview!.PreviewDigest! };
        Invalidate();
        _busy = true;
        _cancelling = false;
        _report = null;
        var result = await ResolveAsync(apiClient.RunEvaluationAsync(AppId, AgentName, run, update => InvokeAsync(() =>
        {
            token.ThrowIfCancellationRequested();
            _progress = update;
            StateHasChanged();
        }), token), token);
        _busy = false;
        _progress = null;
        _report = result.Value;
        if (_report is null)
            Fail(result.Status, "Run interrupted or not confirmed. Check retained history before starting another run.");
    });

    private Task CancelAsync() => RunAsync(async token =>
    {
        if (_progress is not { } current || _cancelling)
            return;
        _cancelling = true;
        ErrorMessage = null;
        var result = await ResolveAsync(apiClient.CancelEvaluationAsync(AppId, AgentName, current.RunId, token), token);
        if (_progress?.RunId == current.RunId && !result.IsSuccess)
        {
            _cancelling = false;
            Fail(result.Status, "Cancellation not confirmed. The run may still be active.");
        }
    });

    private void Fail(ApiStatus status, string message)
    {
        if (status is ApiStatus.Unauthorized or ApiStatus.Forbidden)
            LoadStatus = status;
        ErrorMessage = status switch
        {
            ApiStatus.Conflict => "Approval is stale or already used. Preview again.",
            ApiStatus.NotFound => "The selected version or run was not found.",
            ApiStatus.ValidationFailed => "Request rejected. Review the selection, limits and session.",
            _ => message,
        };
    }

    private static async Task<ApiResult<T>> ResolveAsync<T>(Task<ApiResult<T>> operation, CancellationToken token)
    {
        try
        {
            var result = await operation;
            token.ThrowIfCancellationRequested();
            return result;
        }
        catch (Exception ex) when (ex is JsonException or IOException or OperationCanceledException)
        {
            token.ThrowIfCancellationRequested();
            return new(ApiStatus.Unavailable);
        }
    }
}

using Microsoft.AspNetCore.Components;
using MudBlazor;
using System.Text.Json;

namespace CasCap.Client.Pages;

/// <summary>Browses retained evaluations and rechecks availability whenever a run is selected.</summary>
public sealed partial class OperationalEvaluationHistory(
    AdministrationApiClient apiClient,
    IDialogService dialogService,
    NavigationManager navigationManager,
    ISnackbar snackbar
) : CancellableComponentBase
{
    private const int PageSize = 25;
    private const string CursorParameter = "cursor";
    private const string RunParameter = "runId";
    private (string AppId, string AgentName, string? Cursor, string? RunId)? _loaded;
    private EvaluationHistoryPage? _history;
    private EvaluationEvidence? _evidence;
    private ApiStatus? _status;
    private bool _deleting;

    /// <summary>Gets or sets the requested app.</summary>
    [Parameter]
    public string AppId { get; set; } = string.Empty;

    /// <summary>Gets or sets the requested agent.</summary>
    [Parameter]
    public string AgentName { get; set; } = string.Empty;

    /// <summary>Gets or sets the current history page's opaque cursor.</summary>
    [SupplyParameterFromQuery(Name = CursorParameter)]
    public string? Cursor { get; set; }

    /// <summary>Gets or sets the run to retrieve independently of the history listing.</summary>
    [SupplyParameterFromQuery(Name = RunParameter)]
    public string? RunId { get; set; }

    /// <summary>Builds the browser link to the agent's evaluation history.</summary>
    public static string Path(string appId, string agentName) => $"{Agents.AgentPath(appId, agentName)}/evaluations/history";

    private List<BreadcrumbItem> Breadcrumbs =>
    [
        new("Apps", href: "/"),
        new(AppId, href: Apps.AppPath(AppId)),
        new(AgentName, href: Agents.AgentPath(AppId, AgentName)),
        new("Evaluation history", href: null, disabled: true),
    ];

    /// <inheritdoc/>
    protected override Task OnParametersSetAsync()
    {
        var selection = (AppId, AgentName, Cursor, RunId);
        if (_loaded == selection)
            return Task.CompletedTask;
        _loaded = selection;
        return ReloadAsync();
    }

    private Task ReloadAsync()
    {
        _status = null;
        _history = null;
        _evidence = null;
        _deleting = false;
        return RunAsync(async token =>
        {
            if (RunId is null)
                _history = await ResolveAsync(apiClient.GetEvaluationHistoryAsync(AppId, AgentName, Cursor, PageSize, token), token);
            else if (RunId is "" or "." or ".." or { Length: > 100 })
                _status = ApiStatus.NotFound;
            else
            {
                var evidence = await ResolveAsync(apiClient.GetEvaluationEvidenceAsync(AppId, AgentName, RunId, token), token);
                if (evidence is not null && evidence.RunId != RunId)
                    _status = ApiStatus.Failed;
                else
                    _evidence = evidence;
            }
        }, renew: true);
    }

    private async Task<T?> ResolveAsync<T>(Task<ApiResult<T>> request, CancellationToken token)
    {
        try
        {
            var result = await request;
            token.ThrowIfCancellationRequested();
            _status = result.IsSuccess && result.Value is null ? ApiStatus.Failed : result.Status;
            return result.Value;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            _status = ApiStatus.Unavailable;
        }
        catch (JsonException)
        {
            token.ThrowIfCancellationRequested();
            _status = ApiStatus.Failed;
        }
        return default;
    }

    private Task DeleteAsync() => RunAsync(async token =>
    {
        if (_deleting || _evidence is not { } evidence)
            return;
        _deleting = true;
        var confirmed = await dialogService.ShowMessageBoxAsync(
            "Delete retained evidence?",
            $"Run {evidence.RunId} will no longer be available for review or activation. This cannot be undone.",
            yesText: "Delete permanently",
            cancelText: "Cancel");
        token.ThrowIfCancellationRequested();
        if (confirmed == true)
        {
            _evidence = null;
            var deleted = await ResolveAsync(apiClient.DeleteEvaluationEvidenceAsync(AppId, AgentName, evidence.RunId, token), token);
            if (_status == ApiStatus.Success && deleted)
            {
                snackbar.Add("Retained evidence deleted.", Severity.Success);
                navigationManager.NavigateTo(Path(AppId, AgentName), replace: true);
            }
            else if (_status is ApiStatus.Unavailable or ApiStatus.Failed or ApiStatus.Success)
            {
                if (_status == ApiStatus.Success)
                    _status = ApiStatus.Failed;
                snackbar.Add("Deletion was not confirmed. Refresh to check availability before trying again.", Severity.Warning);
            }
        }
        _deleting = false;
    });

    private static string Identity(string? value) => string.IsNullOrWhiteSpace(value) ? "unknown" : value;

    private static bool MissingIdentity(EvaluationDefinitionConditions definition) =>
        string.IsNullOrWhiteSpace(definition.Provider) || string.IsNullOrWhiteSpace(definition.Model)
            || string.IsNullOrWhiteSpace(definition.SettingsDigest);
}

using Microsoft.AspNetCore.Components;

namespace CasCap.Client.Pages;

/// <summary>Compares two explicit immutable versions within one administration target.</summary>
public partial class DefinitionComparison(AdministrationApiClient apiClient) : CancellableComponentBase
{
    private (string App, string Agent, string? Left, string? Right)? _loaded;
    private ApiResult<AgentDefinitionSnapshotResponse>? LoadFailure { get; set; }
    private string? UnavailableVersion { get; set; }
    private IReadOnlyList<InstructionVersionDiff.Row>? Rows { get; set; }

    /// <summary>Application selected by the route.</summary>
    [Parameter]
    public string AppId { get; set; } = string.Empty;

    /// <summary>Agent selected by the route.</summary>
    [Parameter]
    public string AgentName { get; set; } = string.Empty;

    /// <summary>Original version.</summary>
    [SupplyParameterFromQuery]
    public string? Left { get; set; }

    /// <summary>Revised version.</summary>
    [SupplyParameterFromQuery]
    public string? Right { get; set; }

    /// <summary>Builds a shareable route containing only identifiers.</summary>
    public static string Path(string app, string agent, string left, string right) =>
        $"{Agents.AgentPath(app, agent)}/compare?left={Uri.EscapeDataString(left)}&right={Uri.EscapeDataString(right)}";

    private string VersionPath(string version) =>
        $"{Agents.AgentPath(AppId, AgentName)}?version={Uri.EscapeDataString(version)}";

    private bool _showWhitespace;

    private string Display(InstructionVersionDiff.Row row) =>
        !_showWhitespace ? row.Text.TrimEnd('\r', '\n')
            : row.Text.Replace(' ', '·').Replace('\t', '→').Replace('\r', '␍').Replace('\n', '␊');

    /// <inheritdoc/>
    protected override Task OnParametersSetAsync() =>
        _loaded == (AppId, AgentName, Left, Right) ? Task.CompletedTask : LoadAsync();

    private Task LoadAsync() => RunAsync(async token =>
    {
        _loaded = (AppId, AgentName, Left, Right);
        Rows = null;
        LoadFailure = null;
        UnavailableVersion = null;
        if (string.IsNullOrWhiteSpace(Left) || string.IsNullOrWhiteSpace(Right))
            return;

        var left = await ReadAsync(Left, token);
        if (left is null)
            return;
        var right = await ReadAsync(Right, token);
        if (right is not null)
            Rows = InstructionVersionDiff.Compare(left, right);
    }, renew: true);

    private async Task<string?> ReadAsync(string version, CancellationToken token)
    {
        var result = await apiClient.GetVersionAsync(AppId, AgentName, version, token);
        token.ThrowIfCancellationRequested();
        if (result.IsSuccess && result.Value is { } snapshot && snapshot.DefinitionVersion == version
            && snapshot.AgentName == AgentName)
            return DefinitionJson.GetText(snapshot.Definition, "agent", "instructions") ?? string.Empty;

        UnavailableVersion = version;
        LoadFailure = result;
        return null;
    }
}

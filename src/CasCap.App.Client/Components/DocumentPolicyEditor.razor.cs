using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Routing;
using MudBlazor;
using CasCap.AgentRuntime.Contracts.V1;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace CasCap.Client.Components;

/// <summary>Edits two document policy choices through the existing administration client, never an ingestion operation.</summary>
public partial class DocumentPolicyEditor(AdministrationApiClient apiClient, IDialogService dialogService) : CancellableComponentBase
{
    private static readonly JsonSerializerOptions MetadataOptions = new() { WriteIndented = true };
    private DocumentCatalogueItemResponse? _loaded;
    private DocumentPolicyResponse _saved = new();
    [SuppressMessage("SonarAnalyzer.CSharp", "S4487", Justification = "Read by DocumentPolicyEditor.razor for the render guard and EditForm.EditContext.")]
    private EditContext? _context;
    private bool _publicReference;
    private bool _retention;
    private bool _busy;
    private bool _dirty;
    private ApiResult<DocumentPolicyResponse>? _result;
    private string _metadata = "{}";
    private string? _metadataError;

    /// <summary>Gets the app selected by the authorized catalogue.</summary>
    [Parameter, EditorRequired]
    public string AppId { get; set; } = string.Empty;

    /// <summary>Gets the document and observed policy.</summary>
    [Parameter, EditorRequired]
    public DocumentCatalogueItemResponse Document { get; set; } = null!;

    /// <summary>Gets the callback protecting catalogue refresh from unsaved edits.</summary>
    [Parameter]
    public EventCallback<bool> DirtyChanged { get; set; }

    /// <summary>Gets the read-only catalogue refresh callback after an uncertain or conflicting save.</summary>
    [Parameter]
    public EventCallback Reload { get; set; }

    /// <inheritdoc/>
    protected override void OnParametersSet()
    {
        if (ReferenceEquals(_loaded, Document))
            return;
        _loaded = Document;
        _saved = Document.Policy;
        _publicReference = _saved.PublicReference;
        _retention = _saved.AllowConversationRetention;
        _metadata = JsonSerializer.Serialize(_saved.Metadata, MetadataOptions);
        _metadataError = null;
        _context = new(this);
        _dirty = false;
        _result = null;
    }

    private Task PublicChangedAsync(bool value)
    {
        _publicReference = value;
        return ChangedAsync();
    }

    private Task RetentionChangedAsync(bool value)
    {
        _retention = value;
        return ChangedAsync();
    }

    private Task ChangedAsync()
    {
        _dirty = _publicReference != _saved.PublicReference || _retention != _saved.AllowConversationRetention
            || _metadata != JsonSerializer.Serialize(_saved.Metadata, MetadataOptions);
        return DirtyChanged.InvokeAsync(_dirty);
    }

    private Task MetadataChangedAsync(string value)
    {
        _metadata = value;
        _metadataError = null;
        return ChangedAsync();
    }

    private Task SaveAsync() => RunAsync(async token =>
    {
        _busy = true;
        try
        {
            JsonElement metadata;
            try
            {
                metadata = JsonSerializer.Deserialize<JsonElement>(_metadata);
            }
            catch (JsonException)
            {
                _metadataError = "Enter valid JSON metadata.";
                return;
            }
            _metadataError = KnowledgeMetadata.Validate(metadata);
            if (_metadataError is not null)
                return;
            _result = await apiClient.SaveDocumentPolicyAsync(AppId, Document.CollectionId, Document.DocumentId,
                new()
                {
                    PublicReference = _publicReference,
                    AllowConversationRetention = _retention,
                    Revision = _saved.Revision,
                    Metadata = metadata,
                }, token);
            if (_result.IsSuccess)
            {
                _saved = _result.Value!;
                _metadata = JsonSerializer.Serialize(_saved.Metadata, MetadataOptions);
                _dirty = false;
                await DirtyChanged.InvokeAsync(false);
            }
        }
        finally
        {
            _busy = false;
        }
    });

    private async Task BeforeNavigationAsync(LocationChangingContext context)
    {
        if (_busy || (_dirty && await dialogService.ShowMessageBoxAsync("Discard document policy edits?",
            "The document policy has not been saved.", yesText: "Discard edits", cancelText: "Keep editing") != true))
            context.PreventNavigation();
    }
}

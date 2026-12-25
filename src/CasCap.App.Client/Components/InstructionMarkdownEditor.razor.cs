using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using System.Linq.Expressions;

namespace CasCap.Client.Components;

/// <summary>Wraps the Markdown source editor and supplies an accessible name for its text area.</summary>
public partial class InstructionMarkdownEditor(
    ILogger<InstructionMarkdownEditor> logger,
    IJSRuntime jsRuntime) : ComponentBase, IAsyncDisposable
{
    private ElementReference _container;
    private IJSObjectReference? _module;
    private IJSObjectReference? _observer;
    private bool _labelFailed;
    private bool ShowPreviewMode { get; set; }
    private bool _reviewing;
    private string _source = string.Empty;
    private string _proposal = string.Empty;

    /// <summary>Gets or sets the Markdown source.</summary>
    [Parameter]
    public string Value { get; set; } = string.Empty;

    /// <summary>Gets or sets the source change callback.</summary>
    [Parameter]
    public EventCallback<string> ValueChanged { get; set; }

    /// <summary>Gets or sets the expression used for form validation.</summary>
    [Parameter]
    public Expression<Func<string>>? ValueExpression { get; set; }

    /// <inheritdoc/>
    protected override void OnParametersSet()
    {
        if (_source == Value)
            return;
        _source = Value;
        _proposal = InstructionMarkdownWarnings.FixSpacing(Value);
        _reviewing = false;
    }

    /// <summary>Dismisses any transient resolved result when returning to a literal view.</summary>
    [Parameter]
    public EventCallback OnLiteralView { get; set; }

    private Task ShowSource()
    {
        ShowPreviewMode = false;
        return OnLiteralView.InvokeAsync();
    }

    private Task ShowPreview()
    {
        ShowPreviewMode = true;
        return OnLiteralView.InvokeAsync();
    }

    private void ReviewSpacing() => _reviewing = true;

    private void CancelReview() => _reviewing = false;

    private Task AcceptSpacingAsync()
    {
        if (!_reviewing || Value != _source)
            return Task.CompletedTask;
        _reviewing = false;
        return ValueChanged.InvokeAsync(_proposal);
    }

    /// <inheritdoc/>
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender || _labelFailed)
            return;
        try
        {
            _module = await jsRuntime.InvokeAsync<IJSObjectReference>("import", "./instruction-markdown-editor.js");
            _observer = await _module.InvokeAsync<IJSObjectReference>("labelInput", _container);
        }
        catch (JSException exception)
        {
            if (logger.IsEnabled(LogLevel.Error))
                logger.LogError(exception, "{ClassName} could not initialize the Markdown input label", nameof(InstructionMarkdownEditor));
            _labelFailed = true;
            StateHasChanged();
        }
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        if (_observer is not null)
        {
            try
            {
                await _observer.InvokeVoidAsync("disconnect");
            }
            catch (JSException exception)
            {
                if (logger.IsEnabled(LogLevel.Warning))
                    logger.LogWarning(exception, "{ClassName} could not disconnect the Markdown input observer", nameof(InstructionMarkdownEditor));
            }
            finally
            {
                await _observer.DisposeAsync();
            }
        }
        if (_module is not null)
            await _module.DisposeAsync();
        GC.SuppressFinalize(this);
    }
}

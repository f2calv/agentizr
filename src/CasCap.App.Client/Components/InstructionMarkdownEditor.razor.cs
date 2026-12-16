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

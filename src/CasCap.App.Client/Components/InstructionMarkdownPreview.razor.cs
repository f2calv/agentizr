using Markdig;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Renderers.Html.Inlines;
using Markdig.Syntax.Inlines;
using Microsoft.AspNetCore.Components;
using System.Globalization;

namespace CasCap.Client.Components;

/// <summary>Renders a read-only preview of the source without resolving instruction arguments.</summary>
public sealed partial class InstructionMarkdownPreview
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().DisableHtml().Build();

    /// <summary>Gets or sets the unrendered Markdown source.</summary>
    [Parameter, EditorRequired]
    public string Value { get; set; } = string.Empty;

    /// <summary>Renders Markdown with inert HTML and resources and an HTTPS-only link policy.</summary>
    public static string RenderHtml(string source)
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        var renderer = new HtmlRenderer(writer);
        Pipeline.Setup(renderer);
        renderer.ObjectRenderers.Replace<LinkInlineRenderer>(new SafeLinkRenderer());
        renderer.ObjectRenderers.Replace<AutolinkInlineRenderer>(new SafeAutolinkRenderer());
        renderer.Render(Markdown.Parse(source, Pipeline));
        return writer.ToString();
    }

    private static bool OpenLink(HtmlRenderer renderer, string? target)
    {
        if (!Uri.TryCreate(target, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps || uri.Host.Length == 0 || !uri.IsWellFormedOriginalString()
            || uri.UserInfo.Length != 0 || target.StartsWith("https://@", StringComparison.OrdinalIgnoreCase))
            return false;

        renderer.Write("<a rel=\"noreferrer\" href=\"").WriteEscapeUrl(uri.AbsoluteUri).Write("\">");
        return true;
    }

    private sealed class SafeLinkRenderer : HtmlObjectRenderer<LinkInline>
    {
        protected override void Write(HtmlRenderer renderer, LinkInline obj)
        {
            if (obj.IsImage)
            {
                renderer.Write("[Image: ");
                renderer.WriteChildren(obj);
                renderer.Write("]");
                return;
            }
            var linked = OpenLink(renderer, obj.Url);
            renderer.WriteChildren(obj);
            if (linked)
                renderer.Write("</a>");
        }
    }

    private sealed class SafeAutolinkRenderer : HtmlObjectRenderer<AutolinkInline>
    {
        protected override void Write(HtmlRenderer renderer, AutolinkInline obj)
        {
            var linked = !obj.IsEmail && OpenLink(renderer, obj.Url);
            renderer.WriteEscape(obj.Url);
            if (linked)
                renderer.Write("</a>");
        }
    }
}

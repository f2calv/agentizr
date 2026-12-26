using CasCap.Client.Components;

namespace CasCap.Tests.Unit;

/// <summary>Exercises the shared read-only Markdown renderer for version and draft previews.</summary>
[Trait("Category", "Parsing")]
public sealed class InstructionMarkdownPreviewTests
{
    [Fact]
    public void RenderHtml_FormattingAndNesting()
    {
        var html = InstructionMarkdownPreview.RenderHtml("# Title\n\nA *lesson* with `code`.\n\n- outer\n  - inner\n\n```\nexample\n```");

        Assert.Contains("<h1>Title</h1>", html, StringComparison.Ordinal);
        Assert.Contains("<p>A <em>lesson</em> with <code>code</code>.</p>", html, StringComparison.Ordinal);
        Assert.Contains("<li>outer\n<ul>\n<li>inner</li>", html, StringComparison.Ordinal);
        Assert.Contains("<pre><code>example", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("[lesson](https://example.com/read)")]
    [InlineData("<https://example.com/read>")]
    public void RenderHtml_Https(string source) =>
        Assert.Contains("href=\"https://example.com/read\"", InstructionMarkdownPreview.RenderHtml(source), StringComparison.Ordinal);

    [Theory]
    [InlineData("/lesson")]
    [InlineData("//example.com")]
    [InlineData("https:///missing")]
    [InlineData("https://example.com:bad")]
    [InlineData("https://user@example.com")]
    [InlineData("https://@example.com")]
    [InlineData("http://example.com")]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/plain,test")]
    [InlineData("file:///lesson")]
    public void RenderHtml_InertTargets(string target)
    {
        var html = InstructionMarkdownPreview.RenderHtml($"[lesson]({target})\n\n<{target}>");

        Assert.Contains("<p>lesson</p>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<a ", html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RenderHtml_NoEmbeddedContent()
    {
        var html = InstructionMarkdownPreview.RenderHtml("""
            <script>alert(1)</script>

            <img src="https://example.com/raw">

            ![diagram][ref]

            [ref]: https://example.com/diagram
            """);

        Assert.Contains("diagram", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<img", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("href=", html, StringComparison.OrdinalIgnoreCase);
    }
}

namespace MarkdownReader.Tests;

[TestClass]
public sealed class MarkdownRendererTests
{
    [TestMethod]
    public void RenderMarkdownHtmlLoadsMermaidForMermaidCodeBlocks()
    {
        const string markdown = """
```mermaid
flowchart LR
    A[Start] --> B[Finish]
```
""";

        var html = new MarkdownRenderer().RenderMarkdownHtml(markdown);

        StringAssert.Contains(html, "<pre class=\"mermaid\">");
        StringAssert.Contains(html, "https://markdownreader.assets/Mermaid/mermaid.min.js");
        StringAssert.Contains(html, "https://markdownreader.assets/Mermaid/mermaid-bootstrap.js");
        StringAssert.Contains(html, "A[Start] --> B[Finish]");
    }

    [TestMethod]
    public void RenderMermaidHtmlDrawsTheWholeFileAsOneDiagram()
    {
        const string source = "flowchart LR\n    A[\"<b>Start</b>\"] --> B[Finish]\n";

        var html = new MarkdownRenderer().RenderMermaidHtml(source);

        StringAssert.Contains(html, "<pre class=\"mermaid\">flowchart LR");
        StringAssert.Contains(html, "&lt;b&gt;Start&lt;/b&gt;");
        StringAssert.Contains(html, "https://markdownreader.assets/Mermaid/mermaid.min.js");
        StringAssert.Contains(html, "https://markdownreader.assets/Mermaid/mermaid-bootstrap.js");
    }

    [TestMethod]
    public void MermaidExtensionsAreSupported()
    {
        Assert.AreEqual(SupportedFileKind.Mermaid, SupportedFileTypes.GetKind("diagram.mmd"));
        Assert.AreEqual(SupportedFileKind.Mermaid, SupportedFileTypes.GetKind("diagram.MERMAID"));
    }

    [TestMethod]
    public void RenderMarkdownHtmlDoesNotLoadMermaidForRegularMarkdown()
    {
        var html = new MarkdownRenderer().RenderMarkdownHtml("# Ordinary document");

        Assert.IsFalse(html.Contains("mermaid.min.js", StringComparison.Ordinal));
        Assert.IsFalse(html.Contains("mermaid-bootstrap.js", StringComparison.Ordinal));
    }

    [TestMethod]
    public void RenderMarkdownHtmlIncludesSourceForRelativeDocumentLinks()
    {
        var documentPath = Path.Combine(Path.GetTempPath(), "Docs & Notes", "Index.md");

        var html = new MarkdownRenderer().RenderMarkdownHtml("[Related](Related.md)", documentPath);

        var sourceUri = new Uri(Path.GetFullPath(documentPath)).AbsoluteUri.Replace("&", "&amp;");
        StringAssert.Contains(html, $"<meta name=\"markdown-source\" content=\"{sourceUri}\">");
        StringAssert.Contains(html, "https://markdownreader.assets/Preview/markdown-links.js");
    }

    [TestMethod]
    public void RenderMarkdownHtmlServesRelativeImagesFromTheDocumentFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "Docs & Notes");
        var documentPath = Path.Combine(folder, "Index.md");

        var html = new MarkdownRenderer().RenderMarkdownHtml(
            "![Shot](screenshots/my%20shot.png)\n\n<img src=\"../other.png\">",
            documentPath);

        var expectedImage = Path.Combine(folder, "screenshots", "my shot.png");
        var expectedOther = Path.GetFullPath(Path.Combine(folder, "..", "other.png"));
        StringAssert.Contains(html, WebUtilityEncode(MarkdownRenderer.CreateLocalImageUrl(expectedImage)));
        StringAssert.Contains(html, WebUtilityEncode(MarkdownRenderer.CreateLocalImageUrl(expectedOther)));
    }

    [TestMethod]
    public void RenderMarkdownHtmlLeavesRemoteImagesAlone()
    {
        var html = new MarkdownRenderer().RenderMarkdownHtml(
            "![Logo](https://example.com/logo.png)",
            Path.Combine(Path.GetTempPath(), "Index.md"));

        StringAssert.Contains(html, "src=\"https://example.com/logo.png\"");
    }

    [TestMethod]
    public void RenderMarkdownHtmlMarksLinksToLocalImagesForTheViewer()
    {
        var folder = Path.Combine(Path.GetTempPath(), "Docs & Notes");

        var html = new MarkdownRenderer().RenderMarkdownHtml(
            "| Shots |\n| --- |\n| [light](shots/my%20shot.PNG) |",
            Path.Combine(folder, "Index.md"));

        var expected = MarkdownRenderer.CreateLocalImageUrl(Path.Combine(folder, "shots", "my shot.PNG"));
        StringAssert.Contains(html, $"data-image-src=\"{WebUtilityEncode(expected)}\"");
        StringAssert.Contains(html, "https://markdownreader.assets/Preview/image-viewer.js");
    }

    [TestMethod]
    [DataRow("[Guide](Guide.md)")]
    [DataRow("[Section](#shot.png)")]
    [DataRow("[Logo](https://example.com/logo.png)")]
    public void RenderMarkdownHtmlDoesNotMarkOtherLinksForTheViewer(string markdown)
    {
        var html = new MarkdownRenderer().RenderMarkdownHtml(
            markdown,
            Path.Combine(Path.GetTempPath(), "Index.md"));

        Assert.IsFalse(html.Contains("data-image-src", StringComparison.Ordinal));
    }

    [TestMethod]
    public void LocalImageUrlRoundTripsToThePath()
    {
        var path = Path.Combine(Path.GetTempPath(), "A & B", "image #1.png");

        Assert.AreEqual(path, MarkdownRenderer.TryGetLocalImagePath(MarkdownRenderer.CreateLocalImageUrl(path)));
        Assert.IsNull(MarkdownRenderer.TryGetLocalImagePath("https://example.com/image?path=C%3A%5Cx.png"));
    }

    private static string WebUtilityEncode(string value) => System.Net.WebUtility.HtmlEncode(value);
}

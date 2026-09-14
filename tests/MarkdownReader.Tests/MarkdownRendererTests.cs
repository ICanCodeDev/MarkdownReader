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
}

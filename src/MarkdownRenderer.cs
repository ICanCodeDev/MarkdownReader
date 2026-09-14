using Markdig;
using System.IO;
using System.Net;

namespace MarkdownReader;

public sealed class MarkdownRenderer
{
    private const string MermaidElement = "<pre class=\"mermaid\">";

    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UseAdvancedExtensions()
        .Build();

    public string RenderMarkdownHtml(string markdown, string? documentPath = null)
    {
        var body = Markdown.ToHtml(markdown ?? "", Pipeline);
        var sourceMetadata = CreateSourceMetadata(documentPath);
        var mermaidScripts = body.Contains(MermaidElement, StringComparison.Ordinal)
            ? """
    <script src="https://markdownreader.assets/Mermaid/mermaid.min.js" defer></script>
    <script src="https://markdownreader.assets/Mermaid/mermaid-bootstrap.js" defer></script>
"""
            : "";

        return $$"""
<!doctype html>
<html>
<head>
    <meta charset="utf-8">
{{sourceMetadata}}
    <meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src data: file: http: https:; style-src 'unsafe-inline'; script-src https://markdownreader.assets; font-src data:; connect-src 'none'; object-src 'none'; base-uri 'none'; form-action 'none'">
    <script src="https://markdownreader.assets/Preview/markdown-links.js" defer></script>
{{mermaidScripts}}
    <style>
        html {
            background: #ffffff;
        }

        body {
            margin: 0;
            padding: 30px 36px 64px 36px;
            color: #1f1f1f;
            font-family: "Segoe UI", Arial, sans-serif;
            font-size: 16px;
            line-height: 1.55;
        }

        main {
            max-width: 920px;
        }

        h1, h2, h3, h4, h5, h6 {
            color: #0f0f0f;
            font-weight: 700;
            line-height: 1.25;
            margin: 26px 0 14px;
        }

        h1 {
            font-size: 28px;
            margin-top: 0;
        }

        h2 {
            font-size: 23px;
        }

        h3 {
            font-size: 19px;
        }

        p {
            margin: 0 0 20px;
        }

        ul, ol {
            margin: 0 0 22px 24px;
            padding-left: 20px;
        }

        li {
            margin: 5px 0;
        }

        code {
            padding: 2px 7px;
            border: 1px solid #dfdfdf;
            border-radius: 4px;
            background: #f5f6f8;
            font-family: "Cascadia Mono", Consolas, monospace;
            font-size: 0.9em;
        }

        pre {
            overflow: auto;
            margin: 10px 0 24px;
            padding: 14px;
            border: 1px solid #d2d2d2;
            border-radius: 4px;
            background: #f6f7f9;
        }

        pre code {
            padding: 0;
            border: 0;
            background: transparent;
            font-size: 14px;
        }

        .mermaid {
            overflow: auto;
            margin: 10px 0 24px;
            padding: 18px;
            border: 1px solid #e2e2e2;
            border-radius: 4px;
            background: #ffffff;
            text-align: center;
        }

        .mermaid svg {
            max-width: 100%;
            height: auto;
        }

        .mermaid-error {
            overflow: auto;
            margin: 10px 0 24px;
            padding: 14px;
            border: 1px solid #d13438;
            border-radius: 4px;
            background: #fff4f4;
            color: #8a1114;
            font-family: "Cascadia Mono", Consolas, monospace;
            font-size: 14px;
            text-align: left;
            white-space: pre-wrap;
        }

        blockquote {
            margin: 8px 0 24px;
            padding: 0 0 0 18px;
            border-left: 4px solid #d2d2d2;
            color: #2f2f2f;
        }

        blockquote p {
            margin-bottom: 6px;
        }

        a {
            color: #1267c4;
            text-decoration: none;
        }

        a:hover {
            text-decoration: underline;
        }

        table {
            border-collapse: collapse;
            margin: 12px 0 24px;
            width: 100%;
        }

        th, td {
            border: 1px solid #d8d8d8;
            padding: 8px 10px;
            text-align: left;
        }

        th {
            background: #f4f6f8;
            font-weight: 600;
        }

        hr {
            border: 0;
            border-top: 1px solid #d2d2d2;
            margin: 24px 0;
        }
    </style>
</head>
<body>
    <main>
{{body}}
    </main>
</body>
</html>
""";
    }

    private static string CreateSourceMetadata(string? documentPath)
    {
        if (string.IsNullOrWhiteSpace(documentPath))
        {
            return "";
        }

        try
        {
            var sourceUri = new Uri(Path.GetFullPath(documentPath)).AbsoluteUri;
            return $"    <meta name=\"markdown-source\" content=\"{WebUtility.HtmlEncode(sourceUri)}\">";
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or UriFormatException)
        {
            return "";
        }
    }

    public string RenderTextHtml(string text)
    {
        var encoded = WebUtility.HtmlEncode(text ?? "");

        return $$"""
<!doctype html>
<html>
<head>
    <meta charset="utf-8">
    <meta http-equiv="X-UA-Compatible" content="IE=edge">
    <style>
        html {
            background: #ffffff;
        }

        body {
            margin: 0;
            padding: 28px 34px 64px 34px;
            color: #1f1f1f;
            font-family: Consolas, "Cascadia Mono", monospace;
            font-size: 15px;
            line-height: 1.5;
        }

        pre {
            margin: 0;
            white-space: pre-wrap;
            overflow-wrap: anywhere;
        }
    </style>
</head>
<body>
    <pre>{{encoded}}</pre>
</body>
</html>
""";
    }
}

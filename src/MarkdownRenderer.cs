using Markdig;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;

namespace MarkdownReader;

public sealed class MarkdownRenderer
{
    private const string MermaidElement = "<pre class=\"mermaid\">";
    public const string LocalImageHost = "markdownreader.files";

    private static readonly Regex ImageSourcePattern = new(
        "(?<prefix><img\\b[^>]*?\\bsrc\\s*=\\s*\")(?<src>[^\"]*)(?<suffix>\")",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex LinkTargetPattern = new(
        "<a\\b[^>]*?\\shref\\s*=\\s*\"(?<href>[^\"]*)\"",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UseAdvancedExtensions()
        .Build();

    public string RenderMarkdownHtml(string markdown, string? documentPath = null)
    {
        var body = Markdown.ToHtml(markdown ?? "", Pipeline);
        var baseDirectory = GetBaseDirectory(documentPath);
        body = RewriteLocalImageSources(body, baseDirectory);
        body = MarkLocalImageLinks(body, baseDirectory);
        // Wrap tables so a table wider than the window scrolls sideways instead of being cut off.
        body = body.Replace("<table", "<div class=\"table-wrap\"><table", StringComparison.Ordinal)
            .Replace("</table>", "</table></div>", StringComparison.Ordinal);
        return RenderPage(body, documentPath);
    }

    /// <summary>A Mermaid file holds one diagram, drawn the same way as a mermaid code block in Markdown.</summary>
    public string RenderMermaidHtml(string source, string? documentPath = null)
    {
        var body = $"{MermaidElement}{WebUtility.HtmlEncode(source ?? "")}</pre>";
        return RenderPage(body, documentPath);
    }

    private static string RenderPage(string body, string? documentPath)
    {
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
    <script src="https://markdownreader.assets/Preview/image-viewer.js" defer></script>
{{mermaidScripts}}
    <style>
        html {
            background: #ffffff;
        }

        body {
            margin: 0;
            padding: 40px 48px 80px 48px;
            color: #1b1b1f;
            font-family: "Segoe UI Variable Text", "Segoe UI", Arial, sans-serif;
            font-size: 15.5px;
            line-height: 1.7;
        }

        /* Content uses the full window width, so tables and code grow with the window. */
        main {
            margin: 0;
        }

        ::selection {
            background: rgba(0, 103, 192, 0.18);
        }

        ::-webkit-scrollbar {
            width: 12px;
            height: 12px;
        }

        ::-webkit-scrollbar-track,
        ::-webkit-scrollbar-corner {
            background: transparent;
        }

        ::-webkit-scrollbar-thumb {
            border: 4px solid transparent;
            border-radius: 8px;
            background: rgba(0, 0, 0, 0.28);
            background-clip: padding-box;
        }

        ::-webkit-scrollbar-thumb:hover {
            border-width: 3px;
            background-color: rgba(0, 0, 0, 0.45);
        }

        h1, h2, h3, h4, h5, h6 {
            color: #111114;
            font-family: "Segoe UI Variable Display", "Segoe UI", Arial, sans-serif;
            font-weight: 600;
            letter-spacing: -0.01em;
            line-height: 1.25;
            margin: 32px 0 12px;
        }

        h1 {
            font-size: 32px;
            margin-top: 0;
            margin-bottom: 16px;
        }

        h2 {
            font-size: 23px;
            margin-top: 36px;
        }

        h3 {
            font-size: 19px;
        }

        h4 {
            font-size: 16.5px;
        }

        p {
            margin: 0 0 16px;
        }

        ul, ol {
            margin: 0 0 18px 0;
            padding-left: 26px;
        }

        li {
            margin: 4px 0;
        }

        li::marker {
            color: #6b7078;
        }

        img {
            max-width: 100%;
            border-radius: 6px;
        }

        code {
            padding: 1px 6px;
            border: 1px solid rgba(0, 0, 0, 0.06);
            border-radius: 5px;
            background: #f5f6f8;
            font-family: "Cascadia Code", "Cascadia Mono", Consolas, monospace;
            font-size: 0.87em;
        }

        pre {
            overflow: auto;
            margin: 4px 0 22px;
            padding: 16px 18px;
            border: 1px solid rgba(0, 0, 0, 0.06);
            border-radius: 10px;
            background: #f5f6f8;
            line-height: 1.6;
        }

        pre code {
            padding: 0;
            border: 0;
            background: transparent;
            font-size: 13.5px;
        }

        .mermaid {
            overflow: auto;
            margin: 4px 0 22px;
            padding: 18px;
            border: 1px solid rgba(0, 0, 0, 0.08);
            border-radius: 10px;
            background: #ffffff;
            text-align: center;
        }

        .mermaid svg {
            max-width: 100%;
            height: auto;
        }

        .mermaid-error {
            overflow: auto;
            margin: 4px 0 22px;
            padding: 14px;
            border: 1px solid #f1b8b9;
            border-radius: 10px;
            background: #fff4f4;
            color: #8a1114;
            font-family: "Cascadia Mono", Consolas, monospace;
            font-size: 14px;
            text-align: left;
            white-space: pre-wrap;
        }

        blockquote {
            margin: 4px 0 20px;
            padding: 2px 0 2px 18px;
            border-left: 3px solid #d5d9df;
            color: #4a4f57;
        }

        blockquote p {
            margin-bottom: 6px;
        }

        .markdown-alert {
            margin: 4px 0 20px;
            padding: 10px 16px;
            border-left: 3px solid #3b82d6;
            border-radius: 0 8px 8px 0;
            background: #eef5fd;
            color: #1b1b1f;
        }

        .markdown-alert > :last-child {
            margin-bottom: 0;
        }

        .markdown-alert-title {
            margin-bottom: 4px;
            color: #2a6fc0;
            font-size: 13.5px;
            font-weight: 600;
        }

        .markdown-alert-title svg {
            display: none;
        }

        .markdown-alert-tip { border-left-color: #2f9e5b; background: #edf8f1; }
        .markdown-alert-tip .markdown-alert-title { color: #237a46; }
        .markdown-alert-important { border-left-color: #8957e5; background: #f4effd; }
        .markdown-alert-important .markdown-alert-title { color: #6e40c9; }
        .markdown-alert-warning { border-left-color: #d19a1d; background: #fdf6e6; }
        .markdown-alert-warning .markdown-alert-title { color: #946300; }
        .markdown-alert-caution { border-left-color: #d1453b; background: #fdeeed; }
        .markdown-alert-caution .markdown-alert-title { color: #b42d24; }

        a {
            color: #0067c0;
            text-decoration: none;
            border-bottom: 1px solid rgba(0, 103, 192, 0.25);
        }

        a:hover {
            border-bottom-color: #0067c0;
        }

        .table-wrap {
            margin: 4px 0 22px;
            border: 1px solid rgba(0, 0, 0, 0.09);
            border-radius: 10px;
            overflow-x: auto;
        }

        table {
            border-collapse: separate;
            border-spacing: 0;
            width: 100%;
            font-size: 14.5px;
        }

        th, td {
            padding: 9px 14px;
            border-bottom: 1px solid rgba(0, 0, 0, 0.07);
            text-align: left;
            vertical-align: top;
        }

        tr:last-child td {
            border-bottom: 0;
        }

        tbody tr:nth-child(even) td {
            background: #fafbfc;
        }

        th {
            background: #f5f6f8;
            color: #4a4f57;
            font-size: 13px;
            font-weight: 600;
        }

        hr {
            border: 0;
            border-top: 1px solid rgba(0, 0, 0, 0.09);
            margin: 28px 0;
        }

        kbd {
            padding: 1px 6px;
            border: 1px solid rgba(0, 0, 0, 0.15);
            border-bottom-width: 2px;
            border-radius: 5px;
            background: #fafafa;
            font-family: "Segoe UI", sans-serif;
            font-size: 0.85em;
        }

        /* Dark theme: WebView2 reports the app's theme through prefers-color-scheme. */
        @media (prefers-color-scheme: dark) {
            :root { color-scheme: dark; }
            html { background: #272727; }
            body { color: #e4e4e6; }
            h1, h2, h3, h4, h5, h6 { color: #ffffff; }
            ::selection { background: rgba(96, 205, 255, 0.28); }
            ::-webkit-scrollbar-thumb { background: rgba(255, 255, 255, 0.25); background-clip: padding-box; }
            ::-webkit-scrollbar-thumb:hover { background-color: rgba(255, 255, 255, 0.4); }
            li::marker { color: #9a9ea6; }
            code, pre { border-color: rgba(255, 255, 255, 0.08); background: #1e1e1e; }
            pre code { background: transparent; }
            .mermaid { border-color: rgba(255, 255, 255, 0.1); background: #1e1e1e; }
            .mermaid-error { border-color: #7a2e33; background: #3a1f21; color: #ffb3b8; }
            blockquote { border-left-color: #4a4f57; color: #b4b8bf; }
            .markdown-alert { border-left-color: #4c9be8; background: #1f2b38; color: #e4e4e6; }
            .markdown-alert-title { color: #7cb8f2; }
            .markdown-alert-tip { border-left-color: #3fb56d; background: #1d3024; }
            .markdown-alert-tip .markdown-alert-title { color: #6fd393; }
            .markdown-alert-important { border-left-color: #a07cf0; background: #2a2340; }
            .markdown-alert-important .markdown-alert-title { color: #c2a6ff; }
            .markdown-alert-warning { border-left-color: #d9a52b; background: #352c17; }
            .markdown-alert-warning .markdown-alert-title { color: #f0c461; }
            .markdown-alert-caution { border-left-color: #e0574d; background: #3a2120; }
            .markdown-alert-caution .markdown-alert-title { color: #ff8f86; }
            a { color: #60cdff; border-bottom-color: rgba(96, 205, 255, 0.3); }
            a:hover { border-bottom-color: #60cdff; }
            .table-wrap { border-color: rgba(255, 255, 255, 0.1); }
            th, td { border-bottom-color: rgba(255, 255, 255, 0.08); }
            tbody tr:nth-child(even) td { background: #2c2c2c; }
            th { background: #303030; color: #c5c8cc; }
            hr { border-top-color: rgba(255, 255, 255, 0.12); }
            kbd { border-color: rgba(255, 255, 255, 0.18); background: #333333; }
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

    // The preview is loaded with NavigateToString, so it has no base URL and cannot load file: URLs.
    // Local images are pointed at a virtual host that the main window serves from disk instead.
    private static string RewriteLocalImageSources(string body, string? baseDirectory)
    {
        if (!body.Contains("<img", StringComparison.OrdinalIgnoreCase))
        {
            return body;
        }

        return ImageSourcePattern.Replace(body, match =>
        {
            var source = WebUtility.HtmlDecode(match.Groups["src"].Value);
            var localPath = ResolveLocalImagePath(source, baseDirectory);
            if (localPath is null)
            {
                return match.Value;
            }

            var url = CreateLocalImageUrl(localPath);
            return match.Groups["prefix"].Value + WebUtility.HtmlEncode(url) + match.Groups["suffix"].Value;
        });
    }

    // A link to a local image cannot be followed either; image-viewer.js opens the marked links over the document.
    private static string MarkLocalImageLinks(string body, string? baseDirectory) =>
        LinkTargetPattern.Replace(body, match =>
        {
            var target = WebUtility.HtmlDecode(match.Groups["href"].Value);
            var localPath = ResolveLocalImagePath(target, baseDirectory);
            return localPath is null || GetImageContentType(localPath) is null
                ? match.Value
                : $"{match.Value} data-image-src=\"{WebUtility.HtmlEncode(CreateLocalImageUrl(localPath))}\"";
        });

    private static string? GetBaseDirectory(string? documentPath)
    {
        if (string.IsNullOrWhiteSpace(documentPath))
        {
            return null;
        }

        try
        {
            return Path.GetDirectoryName(Path.GetFullPath(documentPath));
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            return null;
        }
    }

    private static string? ResolveLocalImagePath(string source, string? baseDirectory)
    {
        if (string.IsNullOrWhiteSpace(source) || source.StartsWith('#'))
        {
            return null;
        }

        try
        {
            if (Uri.TryCreate(source, UriKind.Absolute, out var absolute))
            {
                return absolute.IsFile ? Uri.UnescapeDataString(absolute.LocalPath) : null;
            }

            if (string.IsNullOrEmpty(baseDirectory))
            {
                return null;
            }

            // Markdown URLs are percent-encoded; drop any query or fragment, then resolve as a path.
            var relative = source.Split('?', '#')[0];
            if (relative.Length == 0)
            {
                return null;
            }

            relative = Uri.UnescapeDataString(relative).Replace('/', Path.DirectorySeparatorChar);
            return Path.GetFullPath(Path.Combine(baseDirectory, relative));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UriFormatException
            or IOException or NotSupportedException)
        {
            return null;
        }
    }

    public static string CreateLocalImageUrl(string fullPath) =>
        $"https://{LocalImageHost}/image?path={Uri.EscapeDataString(fullPath)}";

    public static string? TryGetLocalImagePath(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || !string.Equals(uri.Host, LocalImageHost, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        foreach (var part in uri.Query.TrimStart('?').Split('&'))
        {
            if (part.StartsWith("path=", StringComparison.Ordinal))
            {
                var path = Uri.UnescapeDataString(part["path=".Length..]);
                return Path.IsPathFullyQualified(path) ? path : null;
            }
        }

        return null;
    }

    public static string? GetImageContentType(string path) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".png" => "image/png",
            ".jpg" or ".jpeg" or ".jfif" => "image/jpeg",
            ".gif" => "image/gif",
            ".webp" => "image/webp",
            ".svg" => "image/svg+xml",
            ".bmp" => "image/bmp",
            ".ico" => "image/x-icon",
            ".avif" => "image/avif",
            _ => null
        };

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
            padding: 36px 40px 64px 40px;
            color: #24272c;
            font-family: "Cascadia Mono", Consolas, monospace;
            font-size: 13.5px;
            line-height: 1.65;
        }

        /* Same font as the editor; lines wrap at the window width. */
        pre {
            margin: 0;
            font: inherit;
            white-space: pre-wrap;
            overflow-wrap: anywhere;
        }

        ::-webkit-scrollbar { width: 10px; height: 10px; }
        ::-webkit-scrollbar-thumb { background: rgba(0, 0, 0, .18); border-radius: 5px; border: 3px solid #fff; }
        ::-webkit-scrollbar-thumb:hover { background: rgba(0, 0, 0, .3); }
        ::-webkit-scrollbar-track { background: transparent; }

        @media (prefers-color-scheme: dark) {
            :root { color-scheme: dark; }
            html { background: #272727; }
            body { color: #d8dade; }
            ::-webkit-scrollbar-thumb { background: rgba(255, 255, 255, .22); border-color: #272727; }
            ::-webkit-scrollbar-thumb:hover { background: rgba(255, 255, 255, .36); }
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

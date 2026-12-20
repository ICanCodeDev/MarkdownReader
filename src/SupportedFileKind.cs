using System.IO;
using Media = System.Windows.Media;

namespace MarkdownReader;

public enum SupportedFileKind
{
    Markdown,
    Text,
    Html,
    Mermaid
}

public static class SupportedFileTypes
{
    public static bool IsSupportedFile(string path)
    {
        return TryGetKind(path, out _);
    }

    public static SupportedFileKind GetKind(string path)
    {
        return TryGetKind(path, out var kind)
            ? kind
            : throw new NotSupportedException($"Unsupported file type: {path}");
    }

    public static bool TryGetKind(string path, out SupportedFileKind kind)
    {
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".md":
            case ".markdown":
                kind = SupportedFileKind.Markdown;
                return true;
            case ".txt":
            case ".text":
                kind = SupportedFileKind.Text;
                return true;
            case ".html":
            case ".htm":
                kind = SupportedFileKind.Html;
                return true;
            case ".mmd":
            case ".mermaid":
                kind = SupportedFileKind.Mermaid;
                return true;
            default:
                kind = default;
                return false;
        }
    }

    public static string GetLabel(SupportedFileKind kind)
    {
        return kind switch
        {
            SupportedFileKind.Markdown => "Markdown",
            SupportedFileKind.Text => "Text",
            SupportedFileKind.Html => "HTML",
            SupportedFileKind.Mermaid => "Mermaid",
            _ => "File"
        };
    }

    public static string GetGlyph(SupportedFileKind kind)
    {
        return kind switch
        {
            SupportedFileKind.Markdown => "\uE943",
            SupportedFileKind.Text => "\uE8A5",
            SupportedFileKind.Html => "\uE774",
            SupportedFileKind.Mermaid => "\uE9D2",
            _ => "\uE7C3"
        };
    }

    public static Media.Brush GetBrush(SupportedFileKind kind)
    {
        return kind switch
        {
            SupportedFileKind.Markdown => ThemeManager.MarkdownGlyphBrush,
            SupportedFileKind.Html => ThemeManager.HtmlGlyphBrush,
            SupportedFileKind.Mermaid => ThemeManager.MermaidGlyphBrush,
            _ => ThemeManager.TextGlyphBrush
        };
    }
}

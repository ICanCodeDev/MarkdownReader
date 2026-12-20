using System.Text.RegularExpressions;

namespace MarkdownReader;

public enum SyntaxToken : byte
{
    HeadingMarker,
    Heading,
    ListMarker,
    Code,
    Fence,
    CodeBlock,
    LinkText,
    LinkUrl,
    Bold,
    Italic,
    Quote,
    TablePipe,
    Tag,
    Attribute,
    Value,
    Punctuation,
    Comment,
    Doctype,
}

public readonly record struct SyntaxSpan(int Start, int Length, SyntaxToken Token);

/// <summary>
/// Line-by-line colouring for the editor. Each line starts in the state the previous line ended in,
/// so fenced code blocks and HTML comments or tags that span lines are coloured correctly.
/// </summary>
public static partial class EditorSyntax
{
    public const int StateNone = 0;
    public const int StateMarkdownFence = 1;
    public const int StateHtmlComment = 1;
    public const int StateHtmlTag = 2;

    /// <summary>Colours one line and returns the state the next line starts in.</summary>
    public static int Tokenize(SupportedFileKind kind, string line, int state, List<SyntaxSpan>? spans) => kind switch
    {
        SupportedFileKind.Markdown => TokenizeMarkdown(line, state, spans),
        SupportedFileKind.Html => TokenizeHtml(line, state, spans),
        _ => StateNone,
    };

    private static int TokenizeMarkdown(string line, int state, List<SyntaxSpan>? spans)
    {
        var trimmed = line.TrimStart();
        var isFence = trimmed.StartsWith("```", StringComparison.Ordinal) || trimmed.StartsWith("~~~", StringComparison.Ordinal);
        if (isFence)
        {
            spans?.Add(new SyntaxSpan(0, line.Length, SyntaxToken.Fence));
            return state == StateMarkdownFence ? StateNone : StateMarkdownFence;
        }

        if (state == StateMarkdownFence)
        {
            spans?.Add(new SyntaxSpan(0, line.Length, SyntaxToken.CodeBlock));
            return StateMarkdownFence;
        }

        if (spans is null || line.Length == 0)
        {
            return StateNone;
        }

        var heading = HeadingPattern().Match(line);
        if (heading.Success)
        {
            var markerEnd = heading.Length;
            spans.Add(new SyntaxSpan(0, markerEnd, SyntaxToken.HeadingMarker));
            spans.Add(new SyntaxSpan(markerEnd, line.Length - markerEnd, SyntaxToken.Heading));
            AddInline(line, markerEnd, spans);
            return StateNone;
        }

        if (trimmed.StartsWith('>'))
        {
            spans.Add(new SyntaxSpan(0, line.Length, SyntaxToken.Quote));
            return StateNone;
        }

        if (trimmed.StartsWith('|'))
        {
            if (TableSeparatorPattern().IsMatch(line))
            {
                spans.Add(new SyntaxSpan(0, line.Length, SyntaxToken.TablePipe));
                return StateNone;
            }

            AddInline(line, 0, spans);
            for (var index = 0; index < line.Length; index++)
            {
                if (line[index] == '|' && (index == 0 || line[index - 1] != '\\') && !IsCovered(spans, index))
                {
                    spans.Add(new SyntaxSpan(index, 1, SyntaxToken.TablePipe));
                }
            }

            return StateNone;
        }

        var start = 0;
        var list = ListPattern().Match(line);
        if (list.Success)
        {
            var markerStart = list.Groups[1].Index;
            start = list.Length;
            spans.Add(new SyntaxSpan(markerStart, start - markerStart, SyntaxToken.ListMarker));
        }

        AddInline(line, start, spans);
        return StateNone;
    }

    private static void AddInline(string line, int start, List<SyntaxSpan> spans)
    {
        var inline = new List<SyntaxSpan>();
        foreach (Match match in InlineCodePattern().Matches(line, start))
        {
            inline.Add(new SyntaxSpan(match.Index, match.Length, SyntaxToken.Code));
        }

        foreach (Match match in LinkPattern().Matches(line, start))
        {
            if (Overlaps(inline, match.Index, match.Length)) continue;
            var url = match.Groups["url"];
            var textLength = url.Index - 1 - match.Index;
            inline.Add(new SyntaxSpan(match.Index, textLength, SyntaxToken.LinkText));
            inline.Add(new SyntaxSpan(url.Index - 1, match.Index + match.Length - (url.Index - 1), SyntaxToken.LinkUrl));
        }

        foreach (Match match in BareUrlPattern().Matches(line, start))
        {
            if (!Overlaps(inline, match.Index, match.Length))
                inline.Add(new SyntaxSpan(match.Index, match.Length, SyntaxToken.LinkText));
        }

        foreach (Match match in BoldPattern().Matches(line, start))
        {
            if (!Overlaps(inline, match.Index, match.Length))
                inline.Add(new SyntaxSpan(match.Index, match.Length, SyntaxToken.Bold));
        }

        foreach (Match match in ItalicPattern().Matches(line, start))
        {
            if (!Overlaps(inline, match.Index, match.Length))
                inline.Add(new SyntaxSpan(match.Index, match.Length, SyntaxToken.Italic));
        }

        spans.AddRange(inline);
    }

    private static int TokenizeHtml(string line, int state, List<SyntaxSpan>? spans)
    {
        var index = 0;
        while (index < line.Length)
        {
            if (state == StateHtmlComment)
            {
                var end = line.IndexOf("-->", index, StringComparison.Ordinal);
                var stop = end < 0 ? line.Length : end + 3;
                spans?.Add(new SyntaxSpan(index, stop - index, SyntaxToken.Comment));
                index = stop;
                if (end >= 0) state = StateNone;
                continue;
            }

            if (state == StateHtmlTag)
            {
                index = ReadAttributes(line, index, spans, out var closed);
                if (closed) state = StateNone;
                continue;
            }

            var open = line.IndexOf('<', index);
            if (open < 0)
            {
                break;
            }

            if (string.CompareOrdinal(line, open, "<!--", 0, 4) == 0)
            {
                state = StateHtmlComment;
                index = open;
                continue;
            }

            if (open + 1 < line.Length && line[open + 1] == '!')
            {
                var close = line.IndexOf('>', open);
                var stop = close < 0 ? line.Length : close + 1;
                spans?.Add(new SyntaxSpan(open, stop - open, SyntaxToken.Doctype));
                index = stop;
                continue;
            }

            var nameStart = open + 1;
            if (nameStart < line.Length && line[nameStart] == '/') nameStart++;
            if (nameStart >= line.Length || !char.IsLetter(line[nameStart]))
            {
                index = open + 1;
                continue;
            }

            var nameEnd = nameStart;
            while (nameEnd < line.Length && (char.IsLetterOrDigit(line[nameEnd]) || line[nameEnd] is '-' or ':' or '_' or '.'))
            {
                nameEnd++;
            }

            spans?.Add(new SyntaxSpan(open, nameStart - open, SyntaxToken.Punctuation));
            spans?.Add(new SyntaxSpan(nameStart, nameEnd - nameStart, SyntaxToken.Tag));
            index = ReadAttributes(line, nameEnd, spans, out var tagClosed);
            state = tagClosed ? StateNone : StateHtmlTag;
        }

        return state;
    }

    /// <summary>Reads attributes up to the end of a tag. Returns where reading stopped.</summary>
    private static int ReadAttributes(string line, int index, List<SyntaxSpan>? spans, out bool closed)
    {
        closed = false;
        while (index < line.Length)
        {
            var character = line[index];
            if (char.IsWhiteSpace(character))
            {
                index++;
                continue;
            }

            if (character == '>')
            {
                spans?.Add(new SyntaxSpan(index, 1, SyntaxToken.Punctuation));
                closed = true;
                return index + 1;
            }

            if (character == '/' && index + 1 < line.Length && line[index + 1] == '>')
            {
                spans?.Add(new SyntaxSpan(index, 2, SyntaxToken.Punctuation));
                closed = true;
                return index + 2;
            }

            if (character == '=')
            {
                spans?.Add(new SyntaxSpan(index, 1, SyntaxToken.Punctuation));
                index++;
                while (index < line.Length && char.IsWhiteSpace(line[index])) index++;
                if (index >= line.Length) return index;

                var quote = line[index];
                int valueEnd;
                if (quote is '"' or '\'')
                {
                    var close = line.IndexOf(quote, index + 1);
                    valueEnd = close < 0 ? line.Length : close + 1;
                }
                else
                {
                    valueEnd = index;
                    while (valueEnd < line.Length && !char.IsWhiteSpace(line[valueEnd]) && line[valueEnd] != '>') valueEnd++;
                }

                spans?.Add(new SyntaxSpan(index, valueEnd - index, SyntaxToken.Value));
                index = valueEnd;
                continue;
            }

            var nameEnd = index;
            while (nameEnd < line.Length && !char.IsWhiteSpace(line[nameEnd]) && line[nameEnd] is not ('=' or '>' or '/'))
            {
                nameEnd++;
            }

            if (nameEnd == index) nameEnd++;
            spans?.Add(new SyntaxSpan(index, nameEnd - index, SyntaxToken.Attribute));
            index = nameEnd;
        }

        return index;
    }

    private static bool Overlaps(List<SyntaxSpan> spans, int start, int length)
    {
        foreach (var span in spans)
        {
            if (start < span.Start + span.Length && span.Start < start + length) return true;
        }

        return false;
    }

    private static bool IsCovered(List<SyntaxSpan> spans, int index) => Overlaps(spans, index, 1);

    [GeneratedRegex(@"^ {0,3}#{1,6}(?:[ \t]+|$)")]
    private static partial Regex HeadingPattern();

    [GeneratedRegex(@"^\s*\|?(?:\s*:?-+:?\s*\|)+\s*:?-*:?\s*\|?\s*$")]
    private static partial Regex TableSeparatorPattern();

    [GeneratedRegex(@"^\s*((?:[-*+]|\d{1,9}[.)])[ \t]+(?:\[[ xX]\][ \t]+)?)")]
    private static partial Regex ListPattern();

    [GeneratedRegex(@"(`+)(?!`).*?(?<!`)\1(?!`)")]
    private static partial Regex InlineCodePattern();

    [GeneratedRegex(@"!?\[[^\]\n]*\]\((?<url>[^)\s]*(?:\s+""[^""]*"")?)\)")]
    private static partial Regex LinkPattern();

    [GeneratedRegex(@"https?://[^\s)>\]]+")]
    private static partial Regex BareUrlPattern();

    [GeneratedRegex(@"(\*\*|__)(?=\S)(.+?)(?<=\S)\1")]
    private static partial Regex BoldPattern();

    [GeneratedRegex(@"(?<![\*\w])\*(?=[^\s*])([^*\n]+?)(?<=\S)\*(?![\*\w])")]
    private static partial Regex ItalicPattern();
}

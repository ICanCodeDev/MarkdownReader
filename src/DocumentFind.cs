using System.Text.RegularExpressions;

namespace MarkdownReader;

/// <summary>One match of find in file: where it starts in the text and how long it is.</summary>
public readonly record struct TextMatch(int Start, int Length)
{
    public int End => Start + Length;
}

/// <summary>
/// Find in file for the editor. The query is literal text, never a pattern. The preview's
/// find-in-page.js builds the same pattern, so both modes agree on what a match is.
/// </summary>
public static class DocumentFind
{
    // A word character, as the preview script counts one.
    private const string WordCharacter = @"[\p{L}\p{N}_]";

    public static Regex? BuildPattern(string query, bool matchCase, bool wholeWord)
    {
        if (string.IsNullOrEmpty(query))
        {
            return null;
        }

        var pattern = Regex.Escape(query);
        if (wholeWord)
        {
            pattern = $"(?<!{WordCharacter}){pattern}(?!{WordCharacter})";
        }

        var options = RegexOptions.CultureInvariant;
        if (!matchCase) options |= RegexOptions.IgnoreCase;
        return new Regex(pattern, options);
    }

    public static IReadOnlyList<TextMatch> FindAll(string text, string query, bool matchCase, bool wholeWord)
    {
        if (BuildPattern(query, matchCase, wholeWord) is not { } pattern || string.IsNullOrEmpty(text))
        {
            return [];
        }

        var matches = new List<TextMatch>();
        for (var match = pattern.Match(text); match.Success; match = match.NextMatch())
        {
            if (match.Length > 0) matches.Add(new TextMatch(match.Index, match.Length));
        }

        return matches;
    }

    /// <summary>The first match starting at or after <paramref name="position"/>, wrapping to the first; -1 when there are none.</summary>
    public static int IndexAtOrAfter(IReadOnlyList<TextMatch> matches, int position)
    {
        if (matches.Count == 0)
        {
            return -1;
        }

        var low = 0;
        var high = matches.Count;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (matches[middle].Start < position) low = middle + 1;
            else high = middle;
        }

        return low < matches.Count ? low : 0;
    }

    /// <summary>"3 of 12", "No results", or nothing while the box is empty.</summary>
    public static string FormatStatus(string query, int count, int index) =>
        string.IsNullOrEmpty(query) ? ""
        : count == 0 ? "No results"
        : $"{(index < 0 ? 0 : index + 1):N0} of {count:N0}";
}

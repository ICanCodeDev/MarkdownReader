using System.IO;
using System.Text.RegularExpressions;

namespace MarkdownReader;

public static class MarkdownSearch
{
    public const int MinimumQueryLength = 2;

    public static bool IsQueryLongEnough(string query)
    {
        return !string.IsNullOrWhiteSpace(query)
            && query.Trim().Length >= MinimumQueryLength;
    }

    public static List<SearchResultGroup> Search(
        string rootPath, string query, CancellationToken cancellationToken,
        IEnumerable<string>? excludedFolders = null)
    {
        if (!IsQueryLongEnough(query) || cancellationToken.IsCancellationRequested)
        {
            return [];
        }

        var groups = new List<SearchResultGroup>();
        foreach (var file in EnumerateSupportedFiles(rootPath, cancellationToken, excludedFolders))
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return [];
            }

            try
            {
                var hits = FindHits(file, File.ReadLines(file), query, cancellationToken);
                if (hits.Count > 0)
                {
                    groups.Add(new SearchResultGroup(file, hits));
                }
            }
            catch
            {
                continue;
            }
        }

        return cancellationToken.IsCancellationRequested
            ? []
            : groups
                .OrderBy(group => group.FileName, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
    }

    public static List<SearchResultGroup> SearchDocument(
        string filePath, string content, string query, CancellationToken cancellationToken = default)
    {
        if (!IsQueryLongEnough(query) || cancellationToken.IsCancellationRequested)
        {
            return [];
        }

        var hits = FindHits(filePath, ReadLines(content), query, cancellationToken);
        return hits.Count == 0 || cancellationToken.IsCancellationRequested
            ? []
            : [new SearchResultGroup(filePath, hits)];
    }

    private static IEnumerable<string> ReadLines(string content)
    {
        using var reader = new StringReader(content);
        while (reader.ReadLine() is { } line)
        {
            yield return line;
        }
    }

    private static List<SearchHit> FindHits(
        string filePath, IEnumerable<string> lines, string query, CancellationToken cancellationToken)
    {
        var hits = new List<SearchHit>();
        var lineNumber = 0;
        var matchIndex = 0;
        var comparison = StringComparison.CurrentCultureIgnoreCase;
        foreach (var line in lines)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return [];
            }

            lineNumber++;
            var matchesOnLine = CountMatches(line, query, comparison);
            if (matchesOnLine > 0)
            {
                hits.Add(new SearchHit(filePath, lineNumber, CreateSnippet(line, query, comparison), matchIndex));
                matchIndex += matchesOnLine;
            }
        }

        return hits;
    }

    public static IEnumerable<string> EnumerateSupportedFiles(
        string rootPath,
        CancellationToken cancellationToken = default,
        IEnumerable<string>? excludedFolders = null)
    {
        var excludedNames = new HashSet<string>(FolderExclusions.Normalize(excludedFolders), StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<string>();
        pending.Push(rootPath);

        while (pending.Count > 0)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                yield break;
            }

            var directory = pending.Pop();
            if (excludedNames.Contains(Path.GetFileName(Path.TrimEndingDirectorySeparator(directory))))
            {
                continue;
            }

            IEnumerable<string> files = [];
            IEnumerable<string> directories = [];

            try
            {
                files = Directory.GetFiles(directory);
                directories = Directory.GetDirectories(directory);
            }
            catch
            {
                // Skip folders that cannot be read.
            }

            foreach (var file in files)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    yield break;
                }

                if (SupportedFileTypes.IsSupportedFile(file))
                {
                    yield return file;
                }
            }

            foreach (var childDirectory in directories)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    yield break;
                }

                pending.Push(childDirectory);
            }
        }
    }

    private const int SnippetLeadLength = 30;
    private const int SnippetMaxLength = 160;

    /// <summary>
    /// Builds the text shown for a matching line: Markdown symbols removed, starting at a
    /// whole word shortly before the first match, and cut at a word when it's long.
    /// </summary>
    public static string CreateSnippet(string line, string query, StringComparison comparison = StringComparison.CurrentCultureIgnoreCase)
    {
        var plain = MarkdownToPlainText(line);
        // Searching for Markdown syntax itself (such as "**") must still show the match.
        var text = plain.Contains(query, comparison) ? plain : CollapseWhitespace(line);

        var index = Math.Max(0, text.IndexOf(query, comparison));
        var start = 0;
        if (index > SnippetLeadLength)
        {
            start = index - SnippetLeadLength;
            var wordStart = text.IndexOf(' ', start);
            start = wordStart >= 0 && wordStart < index ? wordStart + 1 : start;
        }

        var end = text.Length;
        if (end - start > SnippetMaxLength)
        {
            end = start + SnippetMaxLength;
            var searchLength = end - Math.Max(start, index + query.Length);
            var wordEnd = searchLength > 0 ? text.LastIndexOf(' ', end - 1, searchLength) : -1;
            if (wordEnd > index + query.Length) end = wordEnd;
        }

        var snippet = text[start..end].Trim();
        if (start > 0) snippet = "…" + snippet;
        if (end < text.Length) snippet += "…";
        return snippet;
    }

    /// <summary>Removes common Markdown syntax from a single line so it reads as plain text.</summary>
    public static string MarkdownToPlainText(string line)
    {
        var text = line.Trim();
        text = Regex.Replace(text, @"^(>\s?)+", "");
        text = Regex.Replace(text, @"^#{1,6}\s+", "");
        text = Regex.Replace(text, @"^([-*+]|\d+[.)])\s+(\[[ xX]\]\s+)?", "");
        if (text.StartsWith('|'))
        {
            text = string.Join("  ·  ", text.Trim('|').Split('|').Select(cell => cell.Trim()).Where(cell => cell.Length > 0));
        }

        text = Regex.Replace(text, @"!\[([^\]]*)\]\([^)]*\)", "$1");
        text = Regex.Replace(text, @"\[([^\]]+)\]\([^)]*\)", "$1");
        text = Regex.Replace(text, @"`+([^`]+?)`+", "$1");
        text = Regex.Replace(text, @"(\*\*|__)(\S(?:.*?\S)?)\1", "$2");
        text = Regex.Replace(text, @"(?<![\w*])\*(\S(?:.*?\S)?)\*(?![\w*])", "$1");
        text = Regex.Replace(text, @"(?<!\w)_(\S(?:.*?\S)?)_(?!\w)", "$1");
        text = Regex.Replace(text, @"~~(\S(?:.*?\S)?)~~", "$1");
        return CollapseWhitespace(text);
    }

    private static string CollapseWhitespace(string text) => Regex.Replace(text.Trim(), @"\s+", " ");

    private static int CountMatches(string text, string query, StringComparison comparison)
    {
        var count = 0;
        var startIndex = 0;

        while (startIndex <= text.Length - query.Length)
        {
            var index = text.IndexOf(query, startIndex, comparison);
            if (index < 0)
            {
                break;
            }

            count++;
            startIndex = index + query.Length;
        }

        return count;
    }
}

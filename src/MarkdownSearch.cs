using System.IO;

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

    private static string CreateSnippet(string line, string query, StringComparison comparison)
    {
        var trimmed = line.Trim();
        if (trimmed.Length <= 100)
        {
            return trimmed;
        }

        var index = trimmed.IndexOf(query, comparison);
        var start = Math.Max(0, index - 36);
        var length = Math.Min(trimmed.Length - start, 96);
        var snippet = trimmed.Substring(start, length).Trim();

        if (start > 0)
        {
            snippet = "..." + snippet;
        }

        if (start + length < trimmed.Length)
        {
            snippet += "...";
        }

        return snippet;
    }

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

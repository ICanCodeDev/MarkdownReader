using System.IO;

namespace MarkdownReader;

public sealed class SearchResultGroup
{
    public SearchResultGroup(string filePath, IReadOnlyCollection<SearchHit> hits)
    {
        FilePath = filePath;
        FileName = Path.GetFileName(filePath);
        Hits = hits.ToList();
    }

    public string FilePath { get; }
    public string FileName { get; }
    public IReadOnlyList<SearchHit> Hits { get; }
    public int Count => Hits.Count;
}

public sealed class SearchHit
{
    public SearchHit(string filePath, int lineNumber, string snippet, int matchIndex)
    {
        FilePath = filePath;
        LineNumber = lineNumber;
        Snippet = snippet;
        MatchIndex = matchIndex;
    }

    public string FilePath { get; }
    public int LineNumber { get; }
    public string Snippet { get; }
    public int MatchIndex { get; }
}

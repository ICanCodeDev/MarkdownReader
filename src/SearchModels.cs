using System.ComponentModel;
using System.IO;
using Media = System.Windows.Media;

namespace MarkdownReader;

public sealed class SearchResultGroup : INotifyPropertyChanged
{
    private bool _isExpanded = true;

    public SearchResultGroup(string filePath, IReadOnlyCollection<SearchHit> hits)
    {
        FilePath = filePath;
        FileName = Path.GetFileName(filePath);
        Hits = hits.ToList();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string FilePath { get; }
    public string FileName { get; }
    public IReadOnlyList<SearchHit> Hits { get; }
    public int Count => Hits.Count;
    public Media.Brush GlyphBrush => SupportedFileTypes.TryGetKind(FilePath, out var kind)
        ? SupportedFileTypes.GetBrush(kind)
        : SupportedFileTypes.GetBrush(SupportedFileKind.Text);

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded == value) return;
            _isExpanded = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsExpanded)));
        }
    }
}

public sealed class SearchHit : INotifyPropertyChanged
{
    private bool _isSelected;

    public SearchHit(string filePath, int lineNumber, string snippet, int matchIndex)
    {
        FilePath = filePath;
        LineNumber = lineNumber;
        Snippet = snippet;
        MatchIndex = matchIndex;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string FilePath { get; }
    public int LineNumber { get; }
    public string Snippet { get; }
    public int MatchIndex { get; }

    /// <summary>True for the result the preview is currently scrolled to.</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }
}

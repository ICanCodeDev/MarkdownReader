using System.ComponentModel;

namespace MarkdownReader;

public sealed class OpenDocument : INotifyPropertyChanged
{
    private bool _isActive;
    private bool _isEditor;
    private bool _wordWrap;
    private string _content;
    private string _savedContent;

    public OpenDocument(
        string fullPath,
        string title,
        string content,
        SupportedFileKind kind,
        bool isSample = false)
    {
        FullPath = fullPath;
        Title = title;
        _content = content;
        _savedContent = content;
        Kind = kind;
        IsSample = isSample;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public DocumentViewState ViewState { get; set; } = new();

    public string FullPath { get; }
    public string Title { get; }
    public string Content => _content;
    public string DisplayTitle => IsEditor
        ? $"{Title} (Edit){(IsDirty ? " *" : "")}"
        : Title;
    public SupportedFileKind Kind { get; }
    public bool IsSample { get; }
    public bool IsEditor => _isEditor;
    public bool CanEdit => !IsSample && !IsEditor;
    public bool WordWrap
    {
        get => _wordWrap;
        set
        {
            if (_wordWrap != value)
            {
                _wordWrap = value;
                OnPropertyChanged(nameof(WordWrap));
            }
        }
    }
    public bool IsDirty => IsEditor && !string.Equals(_content, _savedContent, StringComparison.Ordinal);
    public string FileTypeLabel => SupportedFileTypes.GetLabel(Kind);
    public string Glyph => SupportedFileTypes.GetGlyph(Kind);
    public System.Windows.Media.Brush GlyphBrush => SupportedFileTypes.GetBrush(Kind);

    public string EditableContent
    {
        get => _content;
        set
        {
            value ??= "";
            if (_content == value)
            {
                return;
            }

            var wasDirty = IsDirty;
            _content = value;
            OnPropertyChanged(nameof(Content));
            OnPropertyChanged(nameof(EditableContent));

            if (wasDirty != IsDirty)
            {
                OnPropertyChanged(nameof(IsDirty));
                OnPropertyChanged(nameof(DisplayTitle));
            }
        }
    }

    public bool UpdateContent(string content)
    {
        if (_content == content)
        {
            return false;
        }

        _content = content;
        _savedContent = content;
        OnPropertyChanged(nameof(Content));
        OnPropertyChanged(nameof(EditableContent));
        return true;
    }

    public bool BeginEdit(bool defaultWordWrap = false)
    {
        if (!CanEdit)
        {
            return false;
        }

        WordWrap = defaultWordWrap;
        _isEditor = true;
        OnPropertyChanged(nameof(IsEditor));
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(DisplayTitle));
        return true;
    }

    /// <summary>Records the current text as saved without leaving the editor.</summary>
    public void MarkSaved()
    {
        if (!IsEditor || !IsDirty)
        {
            return;
        }

        _savedContent = _content;
        OnPropertyChanged(nameof(IsDirty));
        OnPropertyChanged(nameof(DisplayTitle));
    }
    public void AcceptEdit()
    {
        if (!IsEditor)
        {
            return;
        }

        var wasDirty = IsDirty;
        _savedContent = _content;
        _isEditor = false;
        OnPropertyChanged(nameof(IsEditor));
        OnPropertyChanged(nameof(CanEdit));
        if (wasDirty)
        {
            OnPropertyChanged(nameof(IsDirty));
        }

        OnPropertyChanged(nameof(DisplayTitle));
    }

    public void DiscardEdit()
    {
        if (!IsEditor)
        {
            return;
        }

        var wasDirty = IsDirty;
        if (wasDirty)
        {
            _content = _savedContent;
            OnPropertyChanged(nameof(Content));
            OnPropertyChanged(nameof(EditableContent));
        }

        _isEditor = false;
        OnPropertyChanged(nameof(IsEditor));
        OnPropertyChanged(nameof(CanEdit));
        if (wasDirty)
        {
            OnPropertyChanged(nameof(IsDirty));
        }

        OnPropertyChanged(nameof(DisplayTitle));
    }

    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (_isActive == value)
            {
                return;
            }

            _isActive = value;
            OnPropertyChanged(nameof(IsActive));
        }
    }

    private void OnPropertyChanged(string propertyName)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

using System.ComponentModel;
using System.IO;

namespace MarkdownReader;

public sealed class FolderTab : INotifyPropertyChanged
{
    private bool _isActive;
    public FolderTab(FolderTabState state) => State = state;
    public FolderTabState State { get; }
    public string RootPath => State.RootPath;
    public string Title => Path.GetFileName(Path.TrimEndingDirectorySeparator(RootPath)) is { Length: > 0 } name
        ? name : RootPath;
    public List<OpenDocument> Documents { get; set; } = [];
    public bool IsActive
    {
        get => _isActive;
        set
        {
            _isActive = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsActive)));
        }
    }
    public event PropertyChangedEventHandler? PropertyChanged;
}

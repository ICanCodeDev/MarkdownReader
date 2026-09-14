using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using Media = System.Windows.Media;

namespace MarkdownReader;

public sealed class FileSystemItem : INotifyPropertyChanged
{
    private bool _isExpanded;
    private bool _isSelected;

    public FileSystemItem(string fullPath, bool isDirectory)
    {
        FullPath = fullPath;
        IsDirectory = isDirectory;
        Kind = isDirectory ? null : SupportedFileTypes.GetKind(fullPath);
        Name = Path.GetFileName(fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

        if (string.IsNullOrWhiteSpace(Name))
        {
            Name = fullPath;
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name { get; }
    public string FullPath { get; }
    public bool IsDirectory { get; }
    public SupportedFileKind? Kind { get; }
    public bool ChildrenLoaded { get; set; }
    public ObservableCollection<FileSystemItem> Children { get; } = [];
    public string Glyph => IsDirectory ? "\uE8B7" : SupportedFileTypes.GetGlyph(Kind!.Value);
    public Media.Brush GlyphBrush => IsDirectory
        ? new Media.SolidColorBrush(Media.Color.FromRgb(196, 123, 0))
        : SupportedFileTypes.GetBrush(Kind!.Value);

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded == value)
            {
                return;
            }

            _isExpanded = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsExpanded)));
        }
    }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value)
            {
                return;
            }

            _isSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }
}

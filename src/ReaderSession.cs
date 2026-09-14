using System.IO;

namespace MarkdownReader;

public enum FolderViewMode
{
    DocumentTabs,
    FolderTabs
}

// Only disk-backed state is persisted. Unsaved changes must be resolved before closing.
public sealed class ReaderSession
{
    public List<FolderTabState> Tabs { get; set; } = [];
    public int ActiveTabIndex { get; set; }
    public double WindowWidth { get; set; } = 1600;
    public double WindowHeight { get; set; } = 950;
    public bool IsMaximized { get; set; }

    public void RemoveUnavailableFolders()
    {
        var active = Tabs.ElementAtOrDefault(ActiveTabIndex);
        Tabs = Tabs.Where(tab => Directory.Exists(tab.RootPath)).ToList();
        ActiveTabIndex = Math.Max(0, active is null ? 0 : Tabs.IndexOf(active));
    }
}

public sealed class FolderTabState
{
    public string RootPath { get; set; } = "";
    public List<DocumentViewState> Documents { get; set; } = [];
    public string? ActiveDocumentPath { get; set; }
    public string SearchQuery { get; set; } = "";
    public bool IsSearchVisible { get; set; }
    public string? SelectedSearchFile { get; set; }
    public int SelectedSearchMatch { get; set; }
    public List<string> ExpandedFolders { get; set; } = [];
    public bool HasTreeState { get; set; }
    public double FolderWidth { get; set; } = 365;
    public double SearchWidth { get; set; } = 400;
    public double TreeScrollOffset { get; set; }
    public double SearchScrollOffset { get; set; }
    public NavigationHistory History { get; set; } = new();
}

public sealed class DocumentViewState
{
    public string Path { get; set; } = "";
    public double ScrollX { get; set; }
    public double ScrollY { get; set; }
    public bool IsEditor { get; set; }
    public bool WordWrap { get; set; }
    public int CaretIndex { get; set; }
    public double EditorScrollOffset { get; set; }
}

public sealed class NavigationHistory
{
    public List<DocumentViewState> Entries { get; set; } = [];
    public int Index { get; set; } = -1;
    public bool CanGoBack => Index > 0 && Index < Entries.Count;
    public bool CanGoForward => Index >= 0 && Index < Entries.Count - 1;

    public void Visit(string path)
    {
        if (Index >= 0 && Index < Entries.Count && PathUtilities.SamePath(Entries[Index].Path, path))
        {
            return;
        }

        Index = Math.Clamp(Index, -1, Entries.Count - 1);
        Entries.RemoveRange(Index + 1, Entries.Count - Index - 1);
        Entries.Add(new DocumentViewState { Path = path });
        Index = Entries.Count - 1;
    }

    public int FindAvailable(int direction, Func<string, bool> isAvailable)
    {
        if (direction is not (-1 or 1)) return -1;
        for (var index = Index + direction; index >= 0 && index < Entries.Count; index += direction)
        {
            if (isAvailable(Entries[index].Path)) return index;
        }
        return -1;
    }
}

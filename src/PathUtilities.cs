using System.IO;

namespace MarkdownReader;

public static class PathUtilities
{
    public static bool IsWithinFolder(string path, string folder)
    {
        var root = Path.GetFullPath(folder);
        if (!Path.EndsInDirectorySeparator(root)) root += Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The path of <paramref name="path"/> relative to <paramref name="folder"/> as markdown inline code,
    /// such as <c>`./docs/My Notes.md`</c>, or null when the path is not inside the folder.
    /// </summary>
    public static string? ToMarkdownRelativePath(string path, string folder)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(folder) || !IsWithinFolder(path, folder))
        {
            return null;
        }

        var relative = Path.GetRelativePath(Path.GetFullPath(folder), Path.GetFullPath(path))
            .Replace(Path.DirectorySeparatorChar, '/');
        return ToInlineCode("./" + relative);
    }

    /// <summary>
    /// The folder that markdown paths for files in <paramref name="openFolder"/> start from: the root of the
    /// Git repository containing it, otherwise the open folder itself.
    /// </summary>
    public static string MarkdownPathBase(string openFolder)
    {
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(openFolder));
        for (var current = folder; !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
        {
            // A worktree or submodule has a .git file instead of a .git folder.
            var git = Path.Combine(current, ".git");
            if (Directory.Exists(git) || File.Exists(git)) return current;
        }

        return folder;
    }

    /// <summary>Wraps text in a backtick fence longer than any backtick run inside it.</summary>
    private static string ToInlineCode(string text)
    {
        var longestRun = 0;
        var run = 0;
        foreach (var c in text)
        {
            run = c == '`' ? run + 1 : 0;
            longestRun = Math.Max(longestRun, run);
        }

        var fence = new string('`', longestRun + 1);
        var padding = text.StartsWith('`') || text.EndsWith('`') ? " " : "";
        return $"{fence}{padding}{text}{padding}{fence}";
    }

    public static bool SamePath(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
        {
            return false;
        }

        return string.Equals(
            Path.GetFullPath(left),
            Path.GetFullPath(right),
            StringComparison.OrdinalIgnoreCase);
    }
}

using System.IO;

namespace MarkdownReader;

public static class MarkdownFileTreeBuilder
{
    public static string? SelectInitialFile(string rootPath, IEnumerable<string> supportedFiles)
    {
        return supportedFiles
            .Where(SupportedFileTypes.IsSupportedFile)
            .Where(path => PathUtilities.SamePath(Path.GetDirectoryName(path), rootPath))
            .OrderBy(path => Path.GetFileNameWithoutExtension(path).ToUpperInvariant() switch
            {
                "README" => 0,
                "GETTING-STARTED" => 1,
                _ => 2
            })
            .ThenBy(Path.GetFileNameWithoutExtension, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(path => Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".md" => 0,
                ".markdown" => 1,
                ".txt" => 2,
                ".text" => 3,
                ".html" => 4,
                ".htm" => 5,
                ".mmd" => 6,
                ".mermaid" => 7,
                _ => 8
            })
            .FirstOrDefault();
    }

    public static FileSystemItem Build(string rootPath, IEnumerable<string> supportedFiles)
    {
        var normalizedRoot = NormalizeDirectoryPath(Path.GetFullPath(rootPath));
        var root = new FileSystemItem(normalizedRoot, isDirectory: true)
        {
            ChildrenLoaded = true,
            IsExpanded = true
        };

        var directories = new Dictionary<string, FileSystemItem>(StringComparer.OrdinalIgnoreCase)
        {
            [normalizedRoot] = root
        };

        var uniqueSupportedFiles = supportedFiles
            .Where(SupportedFileTypes.IsSupportedFile)
            .Select(Path.GetFullPath)
            .Where(file => IsInsideRoot(normalizedRoot, file))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(path => path, StringComparer.CurrentCultureIgnoreCase);

        foreach (var filePath in uniqueSupportedFiles)
        {
            var parent = EnsureDirectoryPath(root, directories, normalizedRoot, Path.GetDirectoryName(filePath));
            parent.Children.Add(new FileSystemItem(filePath, isDirectory: false));
        }

        SortChildren(root);
        return root;
    }

    private static FileSystemItem EnsureDirectoryPath(
        FileSystemItem root,
        Dictionary<string, FileSystemItem> directories,
        string normalizedRoot,
        string? directoryPath)
    {
        if (string.IsNullOrWhiteSpace(directoryPath))
        {
            return root;
        }

        var normalizedDirectory = NormalizeDirectoryPath(Path.GetFullPath(directoryPath));
        if (PathUtilities.SamePath(normalizedRoot, normalizedDirectory))
        {
            return root;
        }

        var relativeDirectory = Path.GetRelativePath(normalizedRoot, normalizedDirectory);
        if (relativeDirectory == "." || relativeDirectory.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relativeDirectory))
        {
            return root;
        }

        var parent = root;
        var currentPath = normalizedRoot;
        var segments = relativeDirectory.Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries);

        foreach (var segment in segments)
        {
            currentPath = NormalizeDirectoryPath(Path.Combine(currentPath, segment));
            if (!directories.TryGetValue(currentPath, out var child))
            {
                child = new FileSystemItem(currentPath, isDirectory: true)
                {
                    ChildrenLoaded = true
                };
                directories[currentPath] = child;
                parent.Children.Add(child);
            }

            parent = child;
        }

        return parent;
    }

    private static void SortChildren(FileSystemItem item)
    {
        foreach (var child in item.Children.Where(child => child.IsDirectory).ToList())
        {
            SortChildren(child);
        }

        var sortedChildren = item.Children
            .OrderBy(child => child.IsDirectory ? 0 : 1)
            .ThenBy(child => child.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        item.Children.Clear();
        foreach (var child in sortedChildren)
        {
            item.Children.Add(child);
        }
    }

    private static bool IsInsideRoot(string normalizedRoot, string fullPath)
    {
        var rootPrefix = normalizedRoot.EndsWith(Path.DirectorySeparatorChar)
            || normalizedRoot.EndsWith(Path.AltDirectorySeparatorChar)
                ? normalizedRoot
                : normalizedRoot + Path.DirectorySeparatorChar;
        return fullPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeDirectoryPath(string path)
    {
        var fullPath = Path.GetFullPath(path);
        var root = Path.GetPathRoot(fullPath);
        if (!string.IsNullOrWhiteSpace(root) && PathUtilities.SamePath(fullPath, root))
        {
            return root;
        }

        return fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }
}

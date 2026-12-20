using System.IO;
using System.Text.Json;

namespace MarkdownReader;

public sealed record RecentItem(string Path, bool IsFolder);

/// <summary>
/// The folders and individual files opened last, newest first. They live in their own file, read again for every
/// change, because each window keeps its own copy of the settings and would overwrite the others' entries.
/// </summary>
public sealed class RecentItems(string storagePath)
{
    public const int MaximumCount = 7;
    private static readonly Lock StorageLock = new();

    public void Add(string path)
    {
        path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        lock (StorageLock)
        {
            Save(Load().Where(existing => !IsSame(existing, path)).Prepend(path).Take(MaximumCount));
        }
    }

    public void Remove(string path)
    {
        lock (StorageLock)
        {
            Save(Load().Where(existing => !IsSame(existing, path)));
        }
    }

    /// <summary>
    /// Forgets the entries that no longer exist and returns the rest. An unreachable network path can take
    /// seconds to answer, so call this off the UI thread; the lock is not held while checking.
    /// </summary>
    public IReadOnlyList<RecentItem> RemoveMissing()
    {
        List<string> paths;
        lock (StorageLock) paths = Load();

        var existing = paths.AsParallel().AsOrdered()
            .Select(path => Directory.Exists(path) ? new RecentItem(path, IsFolder: true)
                : File.Exists(path) ? new RecentItem(path, IsFolder: false)
                : null)
            .OfType<RecentItem>()
            .ToList();

        if (existing.Count < paths.Count)
        {
            var missing = paths.Where(path => !existing.Any(item => IsSame(item.Path, path))).ToList();
            lock (StorageLock) Save(Load().Where(path => !missing.Any(gone => IsSame(gone, path))));
        }

        return existing;
    }

    private static bool IsSame(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private List<string> Load()
    {
        try
        {
            return (JsonSerializer.Deserialize<List<string?>>(File.ReadAllText(storagePath)) ?? [])
                .OfType<string>()
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(MaximumCount)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

    private void Save(IEnumerable<string> paths)
    {
        try
        {
            if (Path.GetDirectoryName(storagePath) is { Length: > 0 } directory) Directory.CreateDirectory(directory);
            File.WriteAllText(storagePath, JsonSerializer.Serialize(paths.ToList()));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Like the settings, the list is a convenience; never block the viewer if it cannot be written.
        }
    }
}

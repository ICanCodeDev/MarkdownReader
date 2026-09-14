using System.IO;

namespace MarkdownReader;

public static class FolderExclusions
{
    public static bool IsValidName(string name) =>
        !string.IsNullOrWhiteSpace(name)
        && name is not ("." or "..")
        && !name.EndsWith('.')
        && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    public static List<string> Normalize(IEnumerable<string>? names) => (names ?? [])
        .Select(name => name?.Trim() ?? "")
        .Where(IsValidName)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
        .ToList();
}

using System.IO;

namespace MarkdownReader;

/// <summary>Checks names typed for new and renamed files.</summary>
public static class FileNameRules
{
    public const string DefaultExtension = ".md";

    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    /// <summary>Trims the name and adds the Markdown extension when it has none.</summary>
    public static string Normalize(string name)
    {
        name = (name ?? "").Trim();
        return name.Length > 0 && !Path.HasExtension(name) ? name + DefaultExtension : name;
    }

    /// <summary>
    /// Returns why <paramref name="name"/> can't be used in <paramref name="folder"/>, or null when it can.
    /// <paramref name="currentPath"/> is the file being renamed, if any; a change of letter case alone is allowed.
    /// </summary>
    public static string? Validate(string folder, string name, string? currentPath = null)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Enter a file name.";
        }

        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            return "A file name can't contain any of these characters: \\ / : * ? \" < > |";
        }

        if (name.EndsWith('.') || name.EndsWith(' '))
        {
            return "A file name can't end with a period or a space.";
        }

        if (ReservedNames.Contains(Path.GetFileNameWithoutExtension(name)))
        {
            return $"\"{name}\" is reserved by Windows. Choose another name.";
        }

        if (!SupportedFileTypes.IsSupportedFile(name))
        {
            return "Use a .md, .markdown, .txt, .text, .html, .htm, .mmd, or .mermaid extension.";
        }

        var target = Path.Combine(folder, name);
        var isCaseChangeOfSelf = currentPath is not null && PathUtilities.SamePath(currentPath, target);
        if (!isCaseChangeOfSelf && (File.Exists(target) || Directory.Exists(target)))
        {
            return $"\"{name}\" already exists in this folder.";
        }

        return null;
    }
}

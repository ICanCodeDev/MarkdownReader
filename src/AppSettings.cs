using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MarkdownReader;

public sealed class AppSettings
{
    private string _storagePath = SettingsPath;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public string? LastOpenedFolder { get; set; }
    public bool EditorWordWrap { get; set; }
    public AppTheme Theme { get; set; } = AppTheme.System;
    public FolderViewMode FolderViewMode { get; set; }
    public ReaderSession? Session { get; set; }
    public List<string> ExcludedFolders { get; set; } = [];

    /// <summary>The recently opened folders and files, stored next to these settings.</summary>
    [JsonIgnore]
    public RecentItems RecentItems => new(Path.Combine(Path.GetDirectoryName(_storagePath) ?? "", "recent.json"));

    public static string SettingsPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MarkdownReader",
        "settings.json");

    public static AppSettings Load(string? storagePath = null)
    {
        var path = storagePath ?? SettingsPath;
        try
        {
            if (!File.Exists(path))
            {
                return new AppSettings { _storagePath = path };
            }

            var json = File.ReadAllText(path);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            settings.ExcludedFolders = FolderExclusions.Normalize(settings.ExcludedFolders);
            settings._storagePath = path;
            if (!Enum.IsDefined(settings.FolderViewMode)) settings.FolderViewMode = FolderViewMode.DocumentTabs;
            if (!Enum.IsDefined(settings.Theme)) settings.Theme = AppTheme.System;
            return settings;
        }
        catch
        {
            return new AppSettings { _storagePath = path };
        }
    }

    public void Save()
    {
        try
        {
            var directory = Path.GetDirectoryName(_storagePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(_storagePath, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch
        {
            // Settings are a convenience; never block the viewer if they cannot be written.
        }
    }
}

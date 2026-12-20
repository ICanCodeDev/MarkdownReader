using System.IO;
using System.Text.Json;

namespace MarkdownReader.Tests;

[TestClass]
public sealed class AppSettingsTests
{
    [TestMethod]
    public void SettingsRoundTripDefaultsAndExcludedFolders()
    {
        var settings = new AppSettings { EditorWordWrap = true, ExcludedFolders = ["bin", "obj"] };
        var restored = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings))!;
        Assert.IsTrue(restored.EditorWordWrap);
        CollectionAssert.AreEqual(settings.ExcludedFolders, restored.ExcludedFolders);

        var olderSettings = JsonSerializer.Deserialize<AppSettings>("{\"LastOpenedFolder\":\"C:\\\\notes\",\"EditorWordWrap\":true}")!;
        Assert.IsTrue(olderSettings.EditorWordWrap);
        Assert.HasCount(0, olderSettings.ExcludedFolders);
        Assert.IsFalse(new AppSettings().EditorWordWrap);
    }

    [TestMethod]
    public void ThemeDefaultsToSystemAndRoundTrips()
    {
        Assert.AreEqual(AppTheme.System, new AppSettings().Theme);
        Assert.AreEqual(AppTheme.System, JsonSerializer.Deserialize<AppSettings>("{\"EditorWordWrap\":true}")!.Theme);

        var restored = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(new AppSettings { Theme = AppTheme.Dark }))!;
        Assert.AreEqual(AppTheme.Dark, restored.Theme);

        var path = Path.Combine(Path.GetTempPath(), $"settings-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, "{\"Theme\":42}");
            Assert.AreEqual(AppTheme.System, AppSettings.Load(path).Theme);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void ExclusionNamesAreTrimmedDeduplicatedAndValidated()
    {
        CollectionAssert.AreEqual(new[] { "bin", "obj" },
            FolderExclusions.Normalize([" bin ", "BIN", "obj", "", "..", "src/bin", "bin*", "obj."]));
        Assert.HasCount(0, FolderExclusions.Normalize(null));
    }

    [TestMethod]
    public void SettingsPathUsesLocalApplicationData()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        StringAssert.StartsWith(AppSettings.SettingsPath, localAppData);
        StringAssert.EndsWith(AppSettings.SettingsPath, Path.Combine("MarkdownReader", "settings.json"));
    }
}

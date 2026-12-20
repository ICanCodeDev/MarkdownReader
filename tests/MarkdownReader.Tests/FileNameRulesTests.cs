using System.IO;

namespace MarkdownReader.Tests;

[TestClass]
public sealed class FileNameRulesTests
{
    private string _folder = "";

    [TestInitialize]
    public void CreateFolder()
    {
        _folder = Path.Combine(Path.GetTempPath(), "MarkdownReaderTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "Existing.md"), "# Existing");
    }

    [TestCleanup]
    public void DeleteFolder() => Directory.Delete(_folder, recursive: true);

    [TestMethod]
    public void NormalizeAddsMarkdownExtensionWhenMissing()
    {
        Assert.AreEqual("Notes.md", FileNameRules.Normalize("  Notes "));
        Assert.AreEqual("Notes.txt", FileNameRules.Normalize("Notes.txt"));
        Assert.AreEqual("", FileNameRules.Normalize("   "));
    }

    [TestMethod]
    public void ValidateAcceptsANewSupportedName()
    {
        Assert.IsNull(FileNameRules.Validate(_folder, "New.md"));
        Assert.IsNull(FileNameRules.Validate(_folder, "page.html"));
    }

    [TestMethod]
    public void ValidateRejectsEmptyInvalidAndReservedNames()
    {
        Assert.IsNotNull(FileNameRules.Validate(_folder, ""));
        Assert.IsNotNull(FileNameRules.Validate(_folder, "a/b.md"));
        Assert.IsNotNull(FileNameRules.Validate(_folder, "what?.md"));
        Assert.IsNotNull(FileNameRules.Validate(_folder, "CON.md"));
        Assert.IsNotNull(FileNameRules.Validate(_folder, "trailing.md."));
    }

    [TestMethod]
    public void ValidateRejectsUnsupportedExtensions()
    {
        Assert.IsNotNull(FileNameRules.Validate(_folder, "image.png"));
    }

    [TestMethod]
    public void ValidateRejectsAnExistingFile()
    {
        Assert.IsNotNull(FileNameRules.Validate(_folder, "Existing.md"));
        Assert.IsNotNull(FileNameRules.Validate(_folder, "existing.md"));
    }

    [TestMethod]
    public void ValidateAllowsRenamingAFileToADifferentCase()
    {
        var current = Path.Combine(_folder, "Existing.md");

        Assert.IsNull(FileNameRules.Validate(_folder, "EXISTING.md", current));
        Assert.IsNotNull(FileNameRules.Validate(_folder, "Existing.md", Path.Combine(_folder, "Other.md")));
    }
}

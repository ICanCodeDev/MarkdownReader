namespace MarkdownReader.Tests;

[TestClass]
public sealed class OpenDocumentTests
{
    [TestMethod]
    public void WordWrapDefaultAppliesToNewEditSessionsWithoutChangingOtherEditorsOrContent()
    {
        var first = new OpenDocument("first.md", "first.md", "Original", SupportedFileKind.Markdown);
        var second = new OpenDocument("second.md", "second.md", "Original", SupportedFileKind.Markdown);
        first.BeginEdit(defaultWordWrap: true);
        second.BeginEdit(defaultWordWrap: false);
        Assert.IsTrue(first.WordWrap);
        Assert.IsFalse(second.WordWrap);

        first.WordWrap = false;
        Assert.IsFalse(first.IsDirty);
        Assert.AreEqual("Original", first.Content);
        Assert.IsFalse(first.BeginEdit(defaultWordWrap: true));
        Assert.IsFalse(first.WordWrap);
        first.DiscardEdit();
        first.BeginEdit(defaultWordWrap: true);
        Assert.IsTrue(first.WordWrap);
        Assert.IsFalse(second.WordWrap);
    }

    [TestMethod]
    public void UpdateContent_ReplacesContentAndNotifiesListeners()
    {
        var document = new OpenDocument("guide.md", "guide.md", "Before", SupportedFileKind.Markdown);
        var changedProperties = new List<string?>();
        document.PropertyChanged += (_, args) => changedProperties.Add(args.PropertyName);

        var wasUpdated = document.UpdateContent("After");

        Assert.IsTrue(wasUpdated);
        Assert.AreEqual("After", document.Content);
        CollectionAssert.AreEqual(
            new[] { nameof(OpenDocument.Content), nameof(OpenDocument.EditableContent) },
            changedProperties);
    }

    [TestMethod]
    public void UpdateContent_WithSameContentDoesNotNotifyListeners()
    {
        var document = new OpenDocument("guide.md", "guide.md", "Same", SupportedFileKind.Markdown);
        var notificationCount = 0;
        document.PropertyChanged += (_, _) => notificationCount++;

        var wasUpdated = document.UpdateContent("Same");

        Assert.IsFalse(wasUpdated);
        Assert.AreEqual(0, notificationCount);
    }

    [TestMethod]
    public void EditableContent_TracksDirtyStateUntilSaved()
    {
        var document = new OpenDocument(
            "guide.md",
            "guide.md",
            "Before",
            SupportedFileKind.Markdown);

        Assert.IsTrue(document.BeginEdit());
        document.EditableContent = "After";

        Assert.IsTrue(document.IsEditor);
        Assert.IsTrue(document.IsDirty);
        Assert.AreEqual("After", document.Content);
        StringAssert.Contains(document.DisplayTitle, "Edit");
        StringAssert.EndsWith(document.DisplayTitle, "*");

        document.AcceptEdit();

        Assert.IsFalse(document.IsEditor);
        Assert.IsFalse(document.IsDirty);
        Assert.AreEqual("guide.md", document.DisplayTitle);
    }

    [TestMethod]
    public void EditableContent_RevertingToSavedTextClearsDirtyState()
    {
        var document = new OpenDocument(
            "guide.md",
            "guide.md",
            "Original",
            SupportedFileKind.Markdown);

        document.BeginEdit();
        document.EditableContent = "Changed";
        document.EditableContent = "Original";

        Assert.IsFalse(document.IsDirty);
    }

    [TestMethod]
    public void DiscardEdit_RestoresSavedContentAndReturnsToDocumentView()
    {
        var document = new OpenDocument(
            "guide.md",
            "guide.md",
            "Original",
            SupportedFileKind.Markdown);

        document.BeginEdit();
        document.EditableContent = "Changed";
        document.DiscardEdit();

        Assert.IsFalse(document.IsEditor);
        Assert.IsFalse(document.IsDirty);
        Assert.AreEqual("Original", document.Content);
        Assert.AreEqual("guide.md", document.DisplayTitle);
    }
}

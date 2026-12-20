# Markdown Reader

Markdown Reader is a Windows desktop app for reading, searching, and editing
documents stored on your computer. Open a project folder to browse its README files
and documentation, explore a collection of personal notes, or open a single file
for focused reading. It works directly with your existing files and folders.

The app brings a folder tree, a formatted document preview, and content search
into one window. You can follow links between local documents, find text across
a folder and its subfolders, and make edits without leaving the reader. Alongside
Markdown, it supports plain text and HTML files.

## Download

[Download Markdown Reader](https://github.com/ICanCodeDev/MarkdownReader/releases)
from the GitHub releases page.

## What You Can Do

- **Browse documentation:** navigate folders on the left and read the selected
  document in the center, with Markdown formatting and Mermaid diagrams rendered.
- **Search a collection:** show the search pane with `Ctrl+Shift+F` (or the search
  button in the folder pane) to find text in supported files. Results appear on the
  right, grouped by file.
- **Find in the open file:** press `Ctrl+F` to find text in the current document,
  and `Ctrl+H` while editing to replace it.
- **Keep several documents or folders open:** choose tabs for individual documents
  or separate folder workspaces, each with its own search and navigation history.
- **Make changes in place:** press `Ctrl+E` to edit a document with line numbers,
  optional word wrap, undo, and save controls. Changes are saved to the original file.
- **Resume reading:** reopen the app to restore the last saved folder session,
  including open documents, searches, and reading positions.

For example, open a repository's documentation folder, search for a configuration
setting, open a matching result, and follow a relative link to a related guide.
You can keep several guides open as document tabs or use folder tabs to move
between different projects.

## Reading and Navigation

When a folder is open, the folder tree sits on the left, the document preview in
the center, and the optional search pane on the right. Opening a single file hides
the folder tree and limits search to that document.

The welcome page lists the last seven folders and individual files you opened under
**Start → Recent**. Items that no longer exist are removed before the page shows.

Choose a tab layout under **Settings → Folder navigation**:

| Mode | How it works |
| --- | --- |
| **Document tabs** (default) | One folder tree with a tab for each open document. Useful for keeping several files from a folder open together. |
| **Folder tabs** | A tab strip above all three panes. Each tab has its own folder tree, current document, search, and Back / Forward history. Useful for switching between folders or projects. |

In folder-tab mode, clicking a file, local link, or search result within the tab's
root folder replaces the document in that tab.

The file tree updates automatically when supported files or folders are added,
removed, moved, or renamed. Expanded folders and the current selection are retained
for items that remain, and active searches update as files change. Inactive folder
tabs reload their tree when selected. Open editors retain their unsaved changes.

In folder-tab mode:

- Use **+** to show the welcome page and open another folder from there, or select a
  tab to go back to it. **Open folder…** in the **Open folders** menu also adds a tab.
  Opening a folder that is already open switches to its tab.
- Use **Back / Forward**, `Alt+Left / Alt+Right`, or the mouse's Back / Forward
  buttons to revisit documents. A new navigation after going back replaces the
  forward history. Missing files are skipped when navigating history.
- Navigating away from an unsaved edit prompts **Save / Discard / Cancel**.
  Switching folder tabs retains the editor; closing a tab or the window prompts
  for unsaved changes, including those in inactive tabs.
- Links to supported documents outside the tab's root folder open a separate
  single-document window. **Open File** also opens a separate single-document window.
- Closing the last folder tab leaves the welcome page.

Changing the navigation setting applies immediately to the current window and
keeps its active folder and document. Switching from folder tabs to document tabs
closes the other folder tabs; switching to folder tabs closes the other document
tabs. Unsaved changes in documents being closed prompt before the switch.
Single-document windows keep their existing behavior and layout.

### Session Restore

Starting without a path restores the last saved folder session, including tab order,
active documents, navigation histories, expanded folders, search queries and
visibility, pane widths, scroll positions, and clean editor views. Search results
are refreshed from disk. Unavailable folders are skipped; an explicitly supplied
path opens that path instead of restoring the session. Unsaved edits must be saved
or discarded at exit and are never stored in settings.

## Supported Documents

- Markdown: `.md`, `.markdown`
- Text: `.txt`, `.text`
- HTML: `.html`, `.htm`
- Mermaid: `.mmd`, `.mermaid` (the whole file is one diagram)

Markdown previews render Mermaid diagrams in fenced `mermaid` code blocks:

```mermaid
flowchart LR
    Markdown --> Mermaid
    Mermaid --> SVG
```

The Mermaid runtime is bundled with the application, so diagrams work offline.
Links to local `.md` and `.markdown` files open in reader tabs in document-tab mode.
In folder-tab mode, links to supported documents within the tab's root folder
replace its current document; links outside that folder open a separate
single-document window. In single-document mode, links to supported documents
replace the current document. Relative links are supported in Markdown previews
and HTML documents.

In Markdown previews, links to local images open the image over the document. Click
the image or **Actual size** to see it at full size, and press `Esc`, click outside
the image, or choose **Close** to return to the document. Links to images on the web
open in the default browser.

## Requirements

- Windows with the Microsoft Edge WebView2 Runtime for document previews.
- The .NET 10 SDK to run from source, build, test, or publish the application.
- The .NET 10 Desktop Runtime on computers running the default published app.
  Publishing with `-SelfContained` bundles the .NET runtime; WebView2 is still
  required separately.

If WebView2 is missing, install it from Microsoft's WebView2 download page.
Run the commands below from the repository root in PowerShell.

## Run

```powershell
dotnet run --project .\src\MarkdownReader.csproj -- "C:\path\to\notes"
```

Pass a folder to open the normal folder tree and tabs. Pass a supported file to
open **single-document mode**: only that file loads, its name replaces the tab strip,
and the folder sidebar is hidden. No sibling or nested folders are scanned. Search
is limited to the current document's content, including unsaved edits.

In document-tab mode, **Open File** switches the current window to single-document mode with the chosen
file. **Open Folder** switches it to the normal folder view. Closing other documents
prompts before discarding unsaved changes.

In single-document mode, **Open containing folder** opens the current file's containing
folder in the same window and selects the file in the tree. The current document,
including any unsaved edits, is preserved. Folder exclusions still apply.

If no path is passed and no session has been saved, the app restores the last opened
folder, falling back to the current working directory.

When opening a folder, the initial document is chosen from files directly in that
folder: **README** first, then **GETTING-STARTED**, then the first filename
alphabetically. Matching ignores case. For the same name, Markdown is preferred
over text, then HTML (`.md` before `.txt` before `.html`; their supported aliases
are also recognized).

Press `Ctrl+Shift+F` to show or hide search across the folder.

Press `Ctrl+F`, or click the search button in the document header, to find in the open file.
When reading, it searches the page as shown, so `bold` finds **bold** even though the file says
`**bold**`. When editing, it searches the raw text, and the arrow at the left of the find bar (or
`Ctrl+H`) shows **Replace** and **Replace all**; both can be undone with `Ctrl+Z`. Use `Enter` and
`Shift+Enter` (or `F3` and `Shift+F3`) to move between matches, **Aa** (`Alt+C`) to match case,
**ab** (`Alt+W`) to match whole words, and `Esc` to close. Switching to another document, or between
reading and editing, closes the find bar.
Press `Ctrl+F4` to close the current tab (or the window in single-document mode),
with a prompt if it has unsaved changes.

The **Open tabs** menu lists the open tabs first, then a separator, then
**Open file…** and **Open folder…**.
In single-document mode, this becomes the **Open** menu with **Open file…**,
**Open folder…**, and **Open containing folder**.

Right-clicking a file in the tree offers **Edit** and **Open in new window** (a separate
single-document window, as when opening the file from File Explorer), then **Show in File Explorer**,
**Copy path (markdown)**, and **Copy path**, then **New file…**, and finally **Rename…** and **Delete**.
**Copy path (markdown)** copies the path as inline code, such as `` `./_plans/My Notes.md` ``. The path
starts at the root of the Git repository containing the open folder, or at the open folder itself when
it isn't in a repository. It appears only for files inside the open folder. Right-clicking
a folder offers **New file…**, **Show in File Explorer**, and **Copy path**.

Click the **Edit** pencil icon immediately after the **Open tabs** button, or press
`Ctrl+E`, to edit the active file in place.
The editor shows line numbers that stay aligned while scrolling and update as you edit.
Use **Word wrap** in the editor toolbar to fit long lines to the available width.
This toggle applies to the current editor. Line numbers refer to the original file
lines; wrapped continuations do not get additional numbers.
Use `Ctrl+Z` (or the Undo button) to undo and `Ctrl+S` (or the Save button) to save.

Open **Settings** with the gear button in the toolbar to configure:

- **Folder navigation**: document tabs (the default) or folder tabs.
- **Word wrap by default** for newly opened editors (off initially).
- **Excluded folders**, entered as folder names such as `bin` and `obj`. Names match
  exactly, ignoring case, at every level of the opened folder. Excluded folders and
  their descendants are skipped during file discovery and search. Parents with no
  remaining supported files are hidden as well.

Save remembers all three settings across restarts. Folder navigation and exclusions
apply immediately; the word-wrap default applies to newly opened editors.
Cancel discards settings changes. Changing exclusions keeps already open documents
open; excluded files can still be opened explicitly with **Open File**. Changing
folder navigation can close other tabs, as described above.

## Build

```powershell
dotnet build .\src\MarkdownReader.csproj
```

Run regression tests with `dotnet test MarkdownReader.slnx`. Tests marked
`DesktopIntegration` exercise WPF and WebView2 with temporary files and isolated
settings; they require Windows and the WebView2 Runtime. To run only the remaining
tests, use `dotnet test MarkdownReader.slnx --filter "TestCategory!=DesktopIntegration"`.

## Publish

```powershell
.\scripts\Publish.ps1
```

The published app is written to `artifacts\MarkdownReader`. By default, it targets
Windows x64 and requires the .NET 10 Desktop Runtime on the destination computer.
To bundle the .NET runtime:

```powershell
.\scripts\Publish.ps1 -SelfContained
```

For MSI packaging and Windows 11 context-menu integration, see the
[installer instructions](installer/README.md).

## Explorer Menu

Install current-user Explorer context menu entries:

```powershell
.\scripts\Publish.ps1
.\scripts\Install-ExplorerContextMenu.ps1
```

This adds entries for folder right-click, folder background right-click, drive right-click, and file right-click for Markdown and Mermaid files (`.md` / `.markdown` / `.mmd` / `.mermaid`). Remove them with:

```powershell
.\scripts\Uninstall-ExplorerContextMenu.ps1
```

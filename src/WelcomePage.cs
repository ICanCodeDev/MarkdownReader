using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace MarkdownReader;

/// <summary>
/// The start page shown when there is no document to show: no folder yet, a folder without any supported
/// files, or after the last tab closes. Its cards post a "welcome" message that the window acts on.
/// </summary>
public static class WelcomePage
{
    public const string OpenFolderAction = "open-folder";
    public const string OpenFileAction = "open-file";
    public const string NewFileAction = "new-file";

    /// <summary>Followed by the index of the item in the list the page was rendered with.</summary>
    public const string OpenRecentActionPrefix = "open-recent:";

    /// <summary>Followed by the index of the item to forget; the page drops its row without being rendered again.</summary>
    public const string RemoveRecentActionPrefix = "remove-recent:";

    // The cards ask the app to act. The page's CSP allows this one inline script by its hash, and nothing else.
    // Line endings are fixed to LF because the HTML parser turns CRLF into LF before checking the hash.
    // A removed row leaves the page at once; the indices of the others stay as rendered, which the app relies on.
    private static readonly string Script = """
document.addEventListener("click", (event) => {
    const target = event.target instanceof Element ? event.target.closest("[data-action]") : null;
    const action = target?.getAttribute("data-action");
    if (!action || !globalThis.chrome?.webview) return;
    event.preventDefault();
    chrome.webview.postMessage({ type: "welcome", action });
    if (!action.startsWith("remove-recent:")) return;
    const row = target.closest("li");
    const list = row.parentElement;
    const next = row.nextElementSibling ?? row.previousElementSibling;
    row.remove();
    if (next) {
        next.querySelector(".remove")?.focus();
    } else {
        list.previousElementSibling?.remove();
        list.remove();
    }
});
""".ReplaceLineEndings("\n");

    private static readonly string ScriptHash =
        Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(Script)));

    // The app art (markdown-reader-art-mini.webp, 128×128), inlined; the browser scales it to the logo's box.
    private const string LogoDataUri = "data:image/webp;base64,UklGRkgFAABXRUJQVlA4WAoAAAAQAAAAfwAAfwAAQUxQSMgAAAABgFvbtmrlfiOkAY/IXZqgARqgCHf3IohogbYcFs595+6NS0RMQMp7TOm3J6nkdkSWc4rMUi4R2lvEFFKbJSC2P961Gmrh0Ntnj2AdiqiFmpZEqBVNRFoTRaANVcTZlEWYbV1EORJGkENlxDiQRohNbURYE0eAFXVUtywPf/jD3201Sw5os8f778weVSx++C3YW3z3Lfz6tfhOeuwPf+N5FpyQZ94cZl93jrkx3PHTF+6G7PHvv78/JEMT9tKr7aSMZlJeI5PppVZQOCAEBAAA8BsAnQEqgACAAD6RPJpKpaMiIaqQy4iwEglNxcvk03vx2hNpmflK/TeaD1AeIB0gPMB+y3rGf03qAP2A6yX0RP2A9Nr2U/26yl7yj/Y5ub/MzhX+hcQGkCmY+NP6s9gn+T/2XrFeg6gBTToxmhTSdLei2xLzknWZAQHyKwSQyz0we8d3P/+spoSlN5CaI+ZQ4U/Hvud/knB4qRMwgRgvTzqMo0K03PG9cLGbr12D/5VLSnb3X9qgnKb0wpLHKnOSHdKfbouPna+mCgZcnkkRZs2eKPqGtOYSl9ik6I6Um0IW9ACPx+uZAAD++wJ8ymv4wlxr3qgvDKv1vMMdu6n8FeB9Y2iXWf9zkDqneTs+CiEaNu0OBOleBauS3meve7jRF7p4nRuXhIKYVw9fImc5tDIjelczboA92Vjt8pXBJ/r1hNJc9SbCsT4geaBLZQzHenF5mFbJjs5ZCWu+p+8mb/8XfjYsVQPk1cyOI8bBbkdrwCr+YBJ7DaPLR2pjgd/Di/c+QwS2KTbpx8ZSPknVh//8RiyBYAcGxO0xkhM6aIQ6/EcJ4F2ynElgnRpREdX5SntZPkZikFl2UOLk5F002bDo7mgbluc/M+p20pLCoOVzToDNlvzULi9nwUQ1fuYwiWM3vwi1vK+no9/5Wygl/BzBX3yIkZkWIJkekG0cEFmEymwcyQQxn1xAfO6dINuf927UnzGbeVFMOIJZmK2fKlYDdb75D/8lbtAqH/rD/Rq9IGVbP7pzCruwnrxKvN6/519vt5uF7DFmIehRg1tywCtiu7CaSbLCWjfH+VyH/7x6P/wzbOT2ZPT49aMvgZPZdcl+fnSqub1P0czIddg6mAxwR5P7gocfAja//ogm24XPu5xu6dK15a9uktpL8YJnzse54cFVB+E5ew7MzY0lwupreI24BFS9TE7czPlN2Zumac/sgZGtmSQn3401NYjqktexkosoS4bewgx/83OwgSL2P9WnphLk86CKiAwIgVhBF5YcNnAIxqTV3giNQtgG+FUekJv3jLeZvZMycF1RrYjpa/e+7mcgpDmb8Mg4C2Yj36cFJdZ0Vcf1RNNUY8MksbdYlgFsKtGuGbQOnT0nHn79zjF9IYwwli5kuWgEhXPMF1BpRktmZsjYItPy3yWqbxEbdK20xcLfNx0ZASeDLaqRsc3TI71BwT2jsBhTKtso347pHmhLx0yhIT/mMTYCm1nkwxTis1qN5vnRcxXaw0xXZIAOUb5/pOrTWsINIQOyu3bsUm4TRr47gilDogAveQ3cxxpp48iouYsozeIsBSMaLUvu0Mon4aK1l8CQYruBsAKG/0HVg0fG4IozE3v5Pr0WFa5YoHcLnnnsX68vvuDREABQU0FJTgAAADhCSU0D7QAAAAAAEABIAAAAAQABAEgAAAABAAE4QklNBCgAAAAAAAwAAAACP/AAAAAAAAA4QklNBEMAAAAAAA5QYmVXARAABgBLAAAAAA==";

    /// <param name="folderName">The open folder's name, or null when no folder is open.</param>
    /// <param name="folderHasFiles">Whether that folder has any supported files; when not, the page says so.</param>
    /// <param name="recentItems">The recently opened folders and files to offer, newest first.</param>
    public static string Render(string? folderName, bool folderHasFiles, IReadOnlyList<RecentItem> recentItems)
    {
        var hasFolder = !string.IsNullOrWhiteSpace(folderName);
        var folder = WebUtility.HtmlEncode(folderName ?? "");
        var status = hasFolder && !folderHasFiles
            ? $"""<p class="status"><strong>{folder}</strong> has no Markdown, text or HTML files yet.</p>"""
            : "";
        var newFile = hasFolder
            ? $"""
                <li><button class="action" data-action="{NewFileAction}">{Icon.NewFile}<span class="label">New file…</span><span class="hint">in {folder}</span></button></li>
"""
            : "";
        var recent = recentItems.Count > 0
            ? $"""
            <h3>Recent</h3>
            <ul class="recent">
{string.Concat(recentItems.Select(RenderRecentItem))}            </ul>
"""
            : "";

        return $$"""
<!doctype html>
<html>
<head>
    <meta charset="utf-8">
    <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; script-src 'sha256-{{ScriptHash}}'; img-src data:; base-uri 'none'; form-action 'none'">
    <style>
        :root {
            --accent: #5b44dd;
            --accent-strong: #4732c2;
            --tint: #f3f1fd;
            --text: #1c1b22;
            --muted: #6e6b78;
            --line: #eceaf1;
        }
        html { background: #ffffff; }
        body {
            margin: 0;
            padding: 72px 80px 64px;
            color: var(--text);
            font: 14px/1.6 "Segoe UI Variable Text", "Segoe UI", sans-serif;
        }
        header { display: flex; align-items: center; gap: 16px; }
        .logo { width: 52px; height: 52px; flex: none; object-fit: contain; }
        h1 {
            margin: 0;
            font: 600 28px/1.2 "Segoe UI Variable Display", "Segoe UI", sans-serif;
            letter-spacing: -0.015em;
        }
        .subtitle { margin: 2px 0 0; color: var(--muted); }
        .status { margin: 28px 0 0; color: var(--muted); }
        .status strong { color: var(--text); font-weight: 600; }
        main {
            display: grid;
            /* Columns stay a readable width and sit side by side from the left, wrapping in narrow windows. */
            grid-template-columns: repeat(auto-fill, minmax(300px, 440px));
            gap: 48px 80px;
            margin-top: 48px;
        }
        h2 { margin: 0 0 10px; font-size: 15px; font-weight: 600; }
        h3 { margin: 24px 0 6px; color: var(--muted); font-size: 13px; font-weight: 600; }
        ul { list-style: none; margin: 0 -10px; padding: 0; }
        .action {
            display: flex; align-items: center; gap: 12px;
            width: 100%; padding: 7px 10px;
            border: 0; border-radius: 6px; background: none;
            color: inherit; font: inherit; text-align: left; cursor: pointer;
        }
        .action svg { flex: none; color: var(--accent); }
        .action .label { color: var(--accent); font-weight: 600; }
        .action .hint { color: var(--muted); overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
        .recent .label { max-width: 60%; flex: none; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
        .action:hover { background: var(--tint); }
        .action:hover .label, .action:hover svg { color: var(--accent-strong); }
        .action:focus-visible { outline: 2px solid var(--accent); outline-offset: 1px; }
        .recent li { position: relative; }
        .recent .action { padding-right: 40px; }
        .remove {
            position: absolute; top: 50%; right: 6px; transform: translateY(-50%);
            display: grid; place-items: center;
            width: 26px; height: 26px; padding: 0;
            border: 0; border-radius: 4px; background: none;
            color: var(--muted); cursor: pointer; opacity: 0;
        }
        .recent li:hover .remove, .remove:focus-visible { opacity: 1; }
        .remove:hover { background: var(--line); color: var(--text); }
        .remove:focus-visible { outline: 2px solid var(--accent); outline-offset: 1px; }
        dl { display: grid; grid-template-columns: 1fr auto; margin: 0; }
        dt, dd { margin: 0; padding: 7px 0; border-bottom: 1px solid var(--line); }
        dd { text-align: right; color: var(--muted); white-space: nowrap; padding-left: 24px; }
        kbd {
            display: inline-block; min-width: 14px; padding: 0 6px;
            border: 1px solid #dedbe6; border-radius: 4px; background: #faf9fc;
            color: #3b3846; font: 12px/20px "Segoe UI", sans-serif; text-align: center;
        }
        footer { margin-top: 48px; color: var(--muted); font-size: 13px; }
        @media (prefers-color-scheme: dark) {
            :root {
                color-scheme: dark;
                --accent: #a99bff;
                --accent-strong: #c4baff;
                --tint: #33304a;
                --text: #f2f1f6;
                --muted: #a7a4b2;
                --line: #3a3843;
            }
            html { background: #272727; }
            kbd { border-color: #4a4755; background: #33313b; color: #dcdae4; }
        }
    </style>
</head>
<body>
    <header>
        <img class="logo" src="{{LogoDataUri}}" alt="">
        <div>
            <h1>Markdown Reader</h1>
            <p class="subtitle">Read, search and edit Markdown, text and HTML files.</p>
        </div>
    </header>
    {{status}}
    <main>
        <section>
            <h2>Start</h2>
            <ul>
{{newFile}}
                <li><button class="action" data-action="{{OpenFolderAction}}">{{Icon.OpenFolder}}<span class="label">Open folder…</span><span class="hint">browse and search every file</span></button></li>
                <li><button class="action" data-action="{{OpenFileAction}}">{{Icon.OpenFile}}<span class="label">Open file…</span><span class="hint">read a single file</span></button></li>
            </ul>
{{recent}}
        </section>
        <section>
            <h2>Shortcuts</h2>
            <dl>
                <dt>Find in this file</dt><dd><kbd>Ctrl</kbd> <kbd>F</kbd></dd>
                <dt>Search every file</dt><dd><kbd>Ctrl</kbd> <kbd>Shift</kbd> <kbd>F</kbd></dd>
                <dt>Find and replace while editing</dt><dd><kbd>Ctrl</kbd> <kbd>H</kbd></dd>
                <dt>Edit the current file</dt><dd><kbd>Ctrl</kbd> <kbd>E</kbd></dd>
                <dt>Save</dt><dd><kbd>Ctrl</kbd> <kbd>S</kbd></dd>
                <dt>Leave the editor</dt><dd><kbd>Esc</kbd></dd>
                <dt>Close a tab</dt><dd><kbd>Ctrl</kbd> <kbd>F4</kbd> or middle-click</dd>
                <dt>Rename or delete a file</dt><dd><kbd>F2</kbd> <kbd>Del</kbd></dd>
                <dt>More actions</dt><dd>Right-click</dd>
                <dt>Reorder tabs</dt><dd>Drag</dd>
            </dl>
        </section>
    </main>
    <footer>Opens Markdown (.md, .markdown), text (.txt, .text), HTML (.html, .htm) and Mermaid (.mmd, .mermaid) files.</footer>
    <script>{{Script}}</script>
</body>
</html>
""";
    }

    private static string RenderRecentItem(RecentItem item, int index)
    {
        // A drive root has no name or parent of its own, so it shows as its whole path.
        var name = Path.GetFileName(item.Path) is { Length: > 0 } fileName ? fileName : item.Path;
        var icon = item.IsFolder ? Icon.OpenFolder : Icon.OpenFile;
        var encodedName = WebUtility.HtmlEncode(name);
        return $"""
                <li><button class="action" data-action="{OpenRecentActionPrefix}{index}" title="{WebUtility.HtmlEncode(item.Path)}">{icon}<span class="label">{encodedName}</span><span class="hint">{WebUtility.HtmlEncode(Path.GetDirectoryName(item.Path) ?? "")}</span></button><button class="remove" data-action="{RemoveRecentActionPrefix}{index}" title="Remove from Recent" aria-label="Remove {encodedName} from Recent">{Icon.Remove}</button></li>

""";
    }

    private static class Icon
    {
        public const string Remove = """<svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round"><path d="M6 6l12 12M18 6L6 18"/></svg>""";
        public const string NewFile = """<svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"><path d="M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8z"/><path d="M14 3v5h5"/><path d="M12 11v6m-3-3h6"/></svg>""";
        public const string OpenFolder = """<svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"><path d="M3 7a2 2 0 0 1 2-2h4l2 2h8a2 2 0 0 1 2 2v1"/><path d="M3 7v11a2 2 0 0 0 2 2h12.5a2 2 0 0 0 1.9-1.4L22 11H7.5a2 2 0 0 0-1.9 1.4L3 20"/></svg>""";
        public const string OpenFile = """<svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"><path d="M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8z"/><path d="M14 3v5h5"/><path d="M9 13h6M9 17h4"/></svg>""";
    }
}

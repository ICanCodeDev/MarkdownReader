using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;
using Media = System.Windows.Media;

namespace MarkdownReader;

/// <summary>The theme chosen in Settings. System follows the Windows app mode.</summary>
public enum AppTheme
{
    System,
    Light,
    Dark
}

/// <summary>
/// Applies the light or dark theme to the whole app: the Fluent control styles, the app's own colour
/// dictionary, the window title bars and the shared brushes used from code.
/// </summary>
public static class ThemeManager
{
    private const int DwmUseImmersiveDarkMode = 20;
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private static ResourceDictionary? _themeDictionary;
    private static bool _listeningForSystemChanges;

    public static AppTheme Preference { get; private set; } = AppTheme.System;

    /// <summary>Whether the dark theme is showing now, after resolving <see cref="AppTheme.System"/>.</summary>
    public static bool IsDark { get; private set; }

    /// <summary>Raised on the UI thread after the light or dark theme has been swapped in.</summary>
    public static event EventHandler? ThemeChanged;

    // File-kind icon colours. These brushes are shared and recoloured in place, so icons already on
    // screen follow a theme change without their bindings being refreshed. A brush that can change
    // belongs to one thread, so each UI thread gets its own set.
    [ThreadStatic] private static GlyphBrushes? _glyphBrushes;

    private static GlyphBrushes Glyphs => _glyphBrushes ??= new GlyphBrushes(IsDark);

    public static Media.SolidColorBrush MarkdownGlyphBrush => Glyphs.Markdown;
    public static Media.SolidColorBrush TextGlyphBrush => Glyphs.Text;
    public static Media.SolidColorBrush HtmlGlyphBrush => Glyphs.Html;
    public static Media.SolidColorBrush MermaidGlyphBrush => Glyphs.Mermaid;
    public static Media.SolidColorBrush FolderGlyphBrush => Glyphs.Folder;

    public static void SetPreference(AppTheme preference)
    {
        Preference = Enum.IsDefined(preference) ? preference : AppTheme.System;
        if (!_listeningForSystemChanges)
        {
            _listeningForSystemChanges = true;
            SystemEvents.UserPreferenceChanged += SystemEvents_UserPreferenceChanged;
        }

        Apply(force: _themeDictionary is null);
    }

    /// <summary>Gives a window a dark or light title bar to match the theme.</summary>
    public static void ApplyTitleBar(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        var dark = IsDark ? 1 : 0;
        _ = DwmSetWindowAttribute(handle, DwmUseImmersiveDarkMode, ref dark, sizeof(int));
    }

    public static bool SystemUsesDarkTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
        catch
        {
            return false;
        }
    }

    private static void SystemEvents_UserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (Preference != AppTheme.System || e.Category != UserPreferenceCategory.General) return;
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => Apply(force: false));
    }

    private static void Apply(bool force)
    {
        var dark = Preference switch
        {
            AppTheme.Dark => true,
            AppTheme.Light => false,
            _ => SystemUsesDarkTheme()
        };
        if (!force && dark == IsDark) return;
        IsDark = dark;

        Glyphs.Recolor(dark);
        EditorPalette.Current = dark ? EditorPalette.Dark : EditorPalette.Light;

        if (System.Windows.Application.Current is { } app)
        {
#pragma warning disable WPF0001 // ThemeMode is marked experimental.
            app.ThemeMode = dark ? ThemeMode.Dark : ThemeMode.Light;
#pragma warning restore WPF0001

            var dictionary = new ResourceDictionary
            {
                Source = new Uri($"pack://application:,,,/Themes/{(dark ? "Dark" : "Light")}.xaml", UriKind.Absolute)
            };
            var merged = app.Resources.MergedDictionaries;
            if (_themeDictionary is not null) merged.Remove(_themeDictionary);
            merged.Add(dictionary);
            _themeDictionary = dictionary;

            foreach (Window window in app.Windows)
            {
                ApplyTitleBar(window);
            }
        }

        ThemeChanged?.Invoke(null, EventArgs.Empty);
    }

    private sealed class GlyphBrushes
    {
        public GlyphBrushes(bool dark) => Recolor(dark);

        public Media.SolidColorBrush Markdown { get; } = new();
        public Media.SolidColorBrush Text { get; } = new();
        public Media.SolidColorBrush Html { get; } = new();
        public Media.SolidColorBrush Mermaid { get; } = new();
        public Media.SolidColorBrush Folder { get; } = new();

        public void Recolor(bool dark)
        {
            Markdown.Color = dark ? Media.Color.FromRgb(0x60, 0xA5, 0xFA) : Media.Color.FromRgb(31, 100, 191);
            Text.Color = dark ? Media.Color.FromRgb(0xB4, 0xB4, 0xB4) : Media.Color.FromRgb(91, 91, 91);
            Html.Color = dark ? Media.Color.FromRgb(0xF0, 0x9A, 0x4F) : Media.Color.FromRgb(198, 101, 23);
            Mermaid.Color = dark ? Media.Color.FromRgb(0xF4, 0x7A, 0xB8) : Media.Color.FromRgb(181, 48, 116);
            Folder.Color = dark ? Media.Color.FromRgb(0xF2, 0xB8, 0x4B) : Media.Color.FromRgb(196, 123, 0);
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}

/// <summary>Colours for the editor's syntax highlighting and line numbers.</summary>
public sealed class EditorPalette
{
    public required Media.Brush Text { get; init; }
    public required Media.Brush CurrentLine { get; init; }
    public required Media.Brush LineNumber { get; init; }
    public required Media.Brush CurrentLineNumber { get; init; }
    public required IReadOnlyDictionary<SyntaxToken, Media.Brush> Tokens { get; init; }
    public required Media.Brush FindMatch { get; init; }
    public required Media.Brush FindCurrent { get; init; }
    public required Media.Pen FindCurrentOutline { get; init; }

    private static EditorPalette? _current;

    public static EditorPalette Current
    {
        get => _current ?? Light;
        set => _current = value;
    }

    public static EditorPalette Light { get; } = new()
    {
        Text = Rgb(0x24, 0x27, 0x2C),
        CurrentLine = Argb(0x0D, 0x00, 0x67, 0xC0),
        LineNumber = Rgb(0xC2, 0xC6, 0xCC),
        CurrentLineNumber = Rgb(0x5C, 0x60, 0x66),
        FindMatch = Argb(0x80, 0xFD, 0xE6, 0x8A),
        FindCurrent = Argb(0xB0, 0xFF, 0x96, 0x32),
        FindCurrentOutline = Outline(0xFF, 0xC4, 0x6A, 0x14),
        Tokens = new Dictionary<SyntaxToken, Media.Brush>
        {
            [SyntaxToken.HeadingMarker] = Rgb(0x9A, 0xA0, 0xA8),
            [SyntaxToken.Heading] = Rgb(0x1B, 0x1B, 0x1F),
            [SyntaxToken.ListMarker] = Rgb(0x00, 0x67, 0xC0),
            [SyntaxToken.Code] = Rgb(0xA3, 0x21, 0x4F),
            [SyntaxToken.Fence] = Rgb(0x9A, 0xA0, 0xA8),
            [SyntaxToken.CodeBlock] = Rgb(0x3B, 0x4B, 0x6B),
            [SyntaxToken.LinkText] = Rgb(0x00, 0x67, 0xC0),
            [SyntaxToken.LinkUrl] = Rgb(0x8A, 0x8F, 0x96),
            [SyntaxToken.Bold] = Rgb(0x1B, 0x1B, 0x1F),
            [SyntaxToken.Italic] = Rgb(0x24, 0x27, 0x2C),
            [SyntaxToken.Quote] = Rgb(0x6B, 0x70, 0x78),
            [SyntaxToken.TablePipe] = Rgb(0xB5, 0xBA, 0xC1),
            [SyntaxToken.Tag] = Rgb(0x8B, 0x2F, 0xB0),
            [SyntaxToken.Attribute] = Rgb(0xB5, 0x54, 0x1B),
            [SyntaxToken.Value] = Rgb(0x1D, 0x7A, 0x4B),
            [SyntaxToken.Punctuation] = Rgb(0x9A, 0xA0, 0xA8),
            [SyntaxToken.Comment] = Rgb(0x8A, 0x8F, 0x96),
            [SyntaxToken.Doctype] = Rgb(0x8A, 0x8F, 0x96),
        }
    };

    public static EditorPalette Dark { get; } = new()
    {
        Text = Rgb(0xD8, 0xDA, 0xDE),
        CurrentLine = Argb(0x14, 0x60, 0xCD, 0xFF),
        LineNumber = Rgb(0x5E, 0x63, 0x6A),
        CurrentLineNumber = Rgb(0xC5, 0xC8, 0xCC),
        // Dim enough that the light editor text stays readable on top.
        FindMatch = Argb(0x4D, 0xE8, 0xC2, 0x4A),
        FindCurrent = Argb(0x8C, 0xE0, 0x7A, 0x1F),
        FindCurrentOutline = Outline(0xFF, 0xFF, 0xB0, 0x5C),
        Tokens = new Dictionary<SyntaxToken, Media.Brush>
        {
            [SyntaxToken.HeadingMarker] = Rgb(0x7A, 0x80, 0x88),
            [SyntaxToken.Heading] = Rgb(0xFF, 0xFF, 0xFF),
            [SyntaxToken.ListMarker] = Rgb(0x60, 0xCD, 0xFF),
            [SyntaxToken.Code] = Rgb(0xF2, 0x8B, 0xAE),
            [SyntaxToken.Fence] = Rgb(0x7A, 0x80, 0x88),
            [SyntaxToken.CodeBlock] = Rgb(0xA9, 0xC1, 0xE8),
            [SyntaxToken.LinkText] = Rgb(0x60, 0xCD, 0xFF),
            [SyntaxToken.LinkUrl] = Rgb(0x8E, 0x93, 0x9A),
            [SyntaxToken.Bold] = Rgb(0xFF, 0xFF, 0xFF),
            [SyntaxToken.Italic] = Rgb(0xD8, 0xDA, 0xDE),
            [SyntaxToken.Quote] = Rgb(0xA0, 0xA5, 0xAD),
            [SyntaxToken.TablePipe] = Rgb(0x5E, 0x63, 0x6A),
            [SyntaxToken.Tag] = Rgb(0xD2, 0xA8, 0xFF),
            [SyntaxToken.Attribute] = Rgb(0xF0, 0xA0, 0x6A),
            [SyntaxToken.Value] = Rgb(0x7E, 0xD3, 0x9F),
            [SyntaxToken.Punctuation] = Rgb(0x7A, 0x80, 0x88),
            [SyntaxToken.Comment] = Rgb(0x8E, 0x93, 0x9A),
            [SyntaxToken.Doctype] = Rgb(0x8E, 0x93, 0x9A),
        }
    };

    private static Media.SolidColorBrush Rgb(byte r, byte g, byte b) => Argb(0xFF, r, g, b);

    private static Media.Pen Outline(byte a, byte r, byte g, byte b)
    {
        var pen = new Media.Pen(Argb(a, r, g, b), 1);
        pen.Freeze();
        return pen;
    }

    private static Media.SolidColorBrush Argb(byte a, byte r, byte g, byte b)
    {
        var brush = new Media.SolidColorBrush(Media.Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }
}

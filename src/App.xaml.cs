using System.Windows;

namespace MarkdownReader;

public partial class App : System.Windows.Application
{
    private void Application_Startup(object sender, StartupEventArgs e)
    {
        var startPath = e.Args.Length > 0 ? e.Args[0] : null;
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((window, _) => ThemeManager.ApplyTitleBar((Window)window)));
        var settings = AppSettings.Load();
        ThemeManager.SetPreference(settings.Theme);
        var window = new MainWindow(startPath, settings);
        window.Show();
    }
}

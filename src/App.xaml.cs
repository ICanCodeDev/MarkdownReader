using System.Windows;

namespace MarkdownReader;

public partial class App : System.Windows.Application
{
    private void Application_Startup(object sender, StartupEventArgs e)
    {
        var startPath = e.Args.Length > 0 ? e.Args[0] : null;
        var window = new MainWindow(startPath);
        window.Show();
    }
}

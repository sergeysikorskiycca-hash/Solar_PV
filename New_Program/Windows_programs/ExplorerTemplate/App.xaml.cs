using System.Windows;

namespace ExplorerTemplate;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ThemeManager.Load();
        new MainWindow().Show();
    }
}

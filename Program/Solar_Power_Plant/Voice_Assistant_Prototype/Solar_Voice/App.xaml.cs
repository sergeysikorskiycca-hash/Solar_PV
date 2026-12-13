using System.Windows;

namespace SolarVoice;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        UpdaterService.ConfigureStartupConfirmation(e.Args);

        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }
}
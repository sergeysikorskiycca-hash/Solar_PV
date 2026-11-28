using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace ExplorerTemplate;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        try
        {
            ThemeManager.Load();
            MainWindow window = new();
            MainWindow = window;
            window.Show();

            if (e.Args.Length >= 2 &&
                string.Equals(e.Args[0], "--update-confirm", StringComparison.Ordinal))
            {
                string markerPath = e.Args[1];
                Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,
                    new Action(() => UpdaterService.ConfirmSuccessfulStartup(markerPath)));
            }
        }
        catch (Exception ex)
        {
            UpdaterService.LogException("Критическая ошибка запуска приложения", ex);
            MessageBox.Show(ex.ToString(), "Ошибка запуска", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(-1);
        }
    }
}

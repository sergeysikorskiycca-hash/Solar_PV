using System.Windows;
using GPTWorkstation.Services;

namespace GPTWorkstation;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        AppPaths.Initialize();
        base.OnStartup(e);

        try
        {
            ThemeManager.Load(this);
            MainWindow window = new();
            MainWindow = window;
            window.Show();
        }
        catch (Exception ex)
        {
            AppPaths.Log("Критическая ошибка запуска", ex);
            MessageBox.Show(ex.Message, "GPT Workstation — ошибка запуска",
                MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(-1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        AppPaths.Log("Приложение завершает работу.");
        base.OnExit(e);
    }
}

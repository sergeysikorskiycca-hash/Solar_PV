using System.IO;
using System.Windows;

namespace SolarPowerPlant;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        UpdaterService.ConfigureStartupConfirmation(e.Args);

        try
        {
            var palettePath = Path.Combine(AppContext.BaseDirectory, "themes", "system", "colors.json");
            ThemeManager.ApplySystemPalette(Resources, palettePath);

            var window = new MainWindow();
            MainWindow = window;
            window.Show();
        }
        catch (Exception exception)
        {
            SystemDialog.Show(
                exception.Message,
                "Solar Power Plant — ошибка запуска",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(-1);
        }
    }
}
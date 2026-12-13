using System.IO;
using System.Windows;

namespace SolarPowerPlant;

public partial class MainWindow
{
    private void OpenColorSettings_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var palettePath = Path.Combine(AppContext.BaseDirectory, "themes", "system", "colors.json");
            var window = new ColorSettingsWindow(palettePath) { Owner = this };
            window.ShowDialog();
        }
        catch (Exception exception)
        {
            SystemDialog.Show(this, 
                "Не удалось открыть настройки цветов:" + Environment.NewLine + exception.Message,
                "Solar Power Plant",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }
}

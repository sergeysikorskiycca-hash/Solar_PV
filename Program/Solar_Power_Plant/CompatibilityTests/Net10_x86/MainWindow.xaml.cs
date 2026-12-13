using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

namespace SolarPowerPlant.CompatibilityTest;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        ShowDiagnostics();
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        ShowDiagnostics();
    }

    private void ShowDiagnostics()
    {
        var process = Process.GetCurrentProcess();
        var os = Environment.OSVersion;
        var text = new StringBuilder();

        text.AppendLine("РЕЗУЛЬТАТ ЗАПУСКА: WPF ОКНО УСПЕШНО СОЗДАНО");
        text.AppendLine();
        text.AppendLine($"Платформа .NET:       {RuntimeInformation.FrameworkDescription}");
        text.AppendLine($"Разрядность процесса: {(Environment.Is64BitProcess ? "64-bit" : "32-bit")}");
        text.AppendLine($"Размер указателя:     {IntPtr.Size * 8}-bit");
        text.AppendLine($"Архитектура процесса: {RuntimeInformation.ProcessArchitecture}");
        text.AppendLine($"Архитектура ОС:       {RuntimeInformation.OSArchitecture}");
        text.AppendLine($"ОС (версия API):      {os.Version}");
        text.AppendLine($"Имя ОС:               {os.Platform}");
        text.AppendLine($"64-битная ОС:         {Environment.Is64BitOperatingSystem}");
        text.AppendLine($"Рабочая память:       {process.WorkingSet64 / 1024 / 1024} МБ");
        text.AppendLine();
        text.AppendLine("Ожидаемый результат на планшете:");
        text.AppendLine("- окно открывается без ошибки запуска;");
        text.AppendLine("- разрядность процесса показывает 32-bit;");
        text.AppendLine("- сведения об ОС соответствуют Windows 10 версии 1903.");
        text.AppendLine();
        text.AppendLine("Это только первичная проверка. Успешный запуск не подтверждает совместимость всех библиотек основной программы.");

        DiagnosticsText.Text = text.ToString();
    }
}

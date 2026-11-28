using System.Diagnostics;
using System.IO;
using System.Windows;

namespace ExplorerTemplate;

public partial class UpdateWindow : Window
{
    private UpdateRelease? _availableRelease;

    public UpdateWindow()
    {
        InitializeComponent();
        VersionText.Text = $"Текущая версия: {UpdaterService.CurrentVersion}";
        RefreshLog();
    }

    private async void Check_Click(object sender, RoutedEventArgs e)
    {
        SetBusy(true);
        try
        {
            _availableRelease = await UpdaterService.CheckLatestReleaseAsync();
            if (_availableRelease is null)
            {
                StatusText.Text = "Совместимый релиз пока не опубликован. Ожидается ExplorerTemplate-win-x64.zip.";
                InstallButton.IsEnabled = false;
            }
            else if (_availableRelease.Version <= UpdaterService.CurrentVersion)
            {
                StatusText.Text = $"Установлена актуальная версия ({UpdaterService.CurrentVersion}).";
                InstallButton.IsEnabled = false;
            }
            else
            {
                StatusText.Text = $"Доступна версия {_availableRelease.Version}. Архив будет проверен по SHA-256 перед установкой.";
                InstallButton.IsEnabled = true;
            }
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Не удалось проверить обновления: {ex.Message}";
            UpdaterService.LogException("Ошибка проверки обновлений из окна программы", ex);
        }
        finally
        {
            SetBusy(false);
            RefreshLog();
        }
    }

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        if (_availableRelease is null)
            return;

        SetBusy(true);
        try
        {
            StatusText.Text = "Загрузка архива и проверка SHA-256...";
            RefreshLog();
            string archive = await UpdaterService.DownloadAndVerifyAsync(_availableRelease);
            UpdaterService.StartUpdate(archive, _availableRelease);
            StatusText.Text = "Обновлятор запущен. Программа закроется для установки; при неудаче будет восстановлена предыдущая версия.";
            RefreshLog();
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Обновление не запущено: {ex.Message}";
            UpdaterService.LogException("Не удалось начать установку обновления", ex);
            SetBusy(false);
            RefreshLog();
        }
    }

    private void Rollback_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this,
                "Восстановить последнюю сохранённую предыдущую версию? Текущая версия будет заменена.",
                "Подтверждение отката", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;

        try
        {
            UpdaterService.StartRollback();
            StatusText.Text = "Вспомогательный процесс отката запущен.";
            RefreshLog();
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Откат не выполнен: {ex.Message}";
            UpdaterService.LogException("Ошибка запуска ручного отката", ex);
            RefreshLog();
        }
    }

    private void CopyLog_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(UpdaterService.ReadLog());
            StatusText.Text = "Полный журнал скопирован в буфер обмена.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Не удалось скопировать журнал: {ex.Message}";
            UpdaterService.LogException("Ошибка копирования журнала", ex);
            RefreshLog();
        }
    }

    private void OpenLog_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string path = UpdaterService.LogFilePath;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (!File.Exists(path))
                File.WriteAllText(path, "Журнал пока пуст.");
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Не удалось открыть журнал: {ex.Message}";
            UpdaterService.LogException("Ошибка открытия файла журнала", ex);
            RefreshLog();
        }
    }

    private void SetBusy(bool busy)
    {
        CheckButton.IsEnabled = !busy;
        InstallButton.IsEnabled = !busy && _availableRelease is not null &&
                                  _availableRelease.Version > UpdaterService.CurrentVersion;
        RollbackButton.IsEnabled = !busy;
    }

    private void RefreshLog() => LogBox.Text = UpdaterService.ReadLog();
}

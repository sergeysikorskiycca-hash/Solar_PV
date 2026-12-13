using System.Diagnostics;
using System.IO;
using System.Windows;

namespace SolarVoice;

public partial class UpdateWindow : Window
{
    private UpdateRelease? _availableRelease;
    private bool _canInstall;

    public UpdateWindow()
    {
        InitializeComponent();
        VersionText.Text = $"Текущая версия: {UpdaterService.CurrentVersion} ({UpdaterService.PackageName})";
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
                StatusText.Text = $"Совместимый релиз пока не опубликован. Ожидается пакет {UpdaterService.PackageName}.";
                _canInstall = false;
            }
            else if (_availableRelease.Version <= UpdaterService.CurrentVersion)
            {
                StatusText.Text = $"Установлена актуальная версия ({UpdaterService.CurrentVersion}).";
                _canInstall = false;
            }
            else
            {
                StatusText.Text = $"Доступна версия {_availableRelease.Version}. Архив будет проверен по SHA-256 перед установкой.";
                _canInstall = true;
            }
        }
        catch (Exception ex)
        {
            _canInstall = false;
            StatusText.Text = $"Не удалось проверить обновления: {ex.Message}";
            UpdaterService.LogException("Ошибка проверки обновлений", ex);
        }
        finally
        {
            SetBusy(false);
            RefreshLog();
        }
    }

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        if (_availableRelease is null) return;
        SetBusy(true);
        try
        {
            StatusText.Text = "Загрузка архива обновления и проверка SHA-256...";
            RefreshLog();
            var progress = new Progress<long>(bytes =>
                StatusText.Text = $"Загружено: {bytes / 1024.0 / 1024.0:0.0} МБ. Проверка архива...");
            var archive = await UpdaterService.DownloadAndVerifyAsync(_availableRelease, progress);
            UpdaterService.StartUpdate(archive, _availableRelease);
            StatusText.Text = "Помощник обновления запущен. Программа закроется для замены файлов. Папка Data будет сохранена.";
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
                "Восстановить последнюю сохранённую предыдущую версию? Файлы программы будут заменены, папка Data останется без изменений.",
                "Подтверждение отката", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;
        try
        {
            UpdaterService.StartRollback();
            StatusText.Text = "Помощник отката запущен.";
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
            StatusText.Text = "Журнал скопирован в буфер обмена.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Не удалось скопировать журнал: {ex.Message}";
            UpdaterService.LogException("Ошибка копирования журнала", ex);
            RefreshLog();
        }
    }

    private void ClearLog_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "Очистить журнал обновлений и ошибок?", "Очистка журнала",
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;
        try
        {
            UpdaterService.ClearLog();
            RefreshLog();
            StatusText.Text = "Журнал очищен.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Не удалось очистить журнал: {ex.Message}";
            UpdaterService.LogException("Ошибка очистки журнала", ex);
            RefreshLog();
        }
    }

    private void OpenLog_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var path = UpdaterService.LogFilePath;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (!File.Exists(path)) File.WriteAllText(path, "Журнал пока пуст.");
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Не удалось открыть журнал: {ex.Message}";
            UpdaterService.LogException("Ошибка открытия журнала", ex);
            RefreshLog();
        }
    }

    private void SetBusy(bool busy)
    {
        CheckButton.IsEnabled = !busy;
        InstallButton.IsEnabled = !busy && _canInstall;
        RollbackButton.IsEnabled = !busy;
    }

    private void RefreshLog() => LogBox.Text = UpdaterService.ReadLog();
}
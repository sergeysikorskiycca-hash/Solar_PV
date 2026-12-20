using NAudio.Wave;
using System.Diagnostics;
using System.Speech.Synthesis;
using System.Windows;
using System.Windows.Input;
using System.IO;

namespace ChatVoice;

public partial class MainWindow : Window
{
    private readonly BrowserBridgeServer _bridge = new();
    private readonly SpeechSynthesizer _speaker = new();
    private LocalSpeechInput? _speechInput;
    private readonly string _dataRoot = UpdaterService.DataDirectory;
    private readonly string _modelDirectory;

    public MainWindow()
    {
        InitializeComponent();
        _modelDirectory = Path.Combine(_dataRoot, "Voice", "Models",
            "sherpa-onnx-streaming-t-one-russian-2025-09-08");
        RefreshMicrophones();
        VoiceComboBox.ItemsSource = _speaker.GetInstalledVoices()
            .Where(v => v.Enabled)
            .Select(v => v.VoiceInfo.Name)
            .ToList();
        if (VoiceComboBox.Items.Count > 0) VoiceComboBox.SelectedIndex = 0;
        UpdaterService.ConfigureStartupConfirmation(Environment.GetCommandLineArgs());
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            _bridge.AssistantMessageReceived += OnAssistantMessageReceived;
            _bridge.BridgeErrorReceived += message => Dispatcher.Invoke(() => StatusText.Text = message);
            _bridge.ConnectionChanged += connected => Dispatcher.Invoke(() =>
                BridgeStatusText.Text = connected ? "Firefox подключён." : "Ожидание соединения Firefox...");
            await _bridge.StartAsync();
            StatusText.Text = "Локальный голосовой интерфейс запущен. Открой ChatGPT в Firefox.";
            UpdaterService.ConfirmSuccessfulStartup();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Не удалось запустить локальный мост Firefox: " + ex.Message;
        }
    }

    private void OnAssistantMessageReceived(string text)
    {
        Dispatcher.Invoke(() =>
        {
            ConversationTextBox.AppendText("ChatGPT: " + text + Environment.NewLine + Environment.NewLine);
            ConversationTextBox.ScrollToEnd();
            if (AutoReadCheckBox.IsChecked == true)
            {
                _speaker.SpeakAsyncCancelAll();
                _speaker.SpeakAsync(text);
            }
        });
    }

    private void RefreshMicrophones_Click(object sender, RoutedEventArgs e) => RefreshMicrophones();

    private void RefreshMicrophones()
    {
        var devices = Enumerable.Range(0, WaveIn.DeviceCount)
            .Select(i => new MicrophoneItem(i, WaveIn.GetCapabilities(i).ProductName))
            .ToList();
        MicrophoneComboBox.ItemsSource = devices;
        if (devices.Count > 0) MicrophoneComboBox.SelectedIndex = 0;
        StatusText.Text = devices.Count == 0
            ? "Микрофоны не обнаружены."
            : $"Найдено микрофонов: {devices.Count}.";
    }

    private void StartListening_Click(object sender, RoutedEventArgs e)
    {
        if (MicrophoneModeComboBox.SelectedIndex == 0)
        {
            PushToTalkButton.IsEnabled = true;
            StatusText.Text = "Режим рации готов. Удерживай кнопку «Удерживай для разговора».";
            return;
        }
        StartCapture(continuous: true);
    }

    private void StartCapture(bool continuous)
    {
        if (MicrophoneComboBox.SelectedItem is not MicrophoneItem microphone)
        {
            StatusText.Text = "Сначала выбери микрофон.";
            return;
        }
        try
        {
            _speechInput ??= CreateSpeechInput();
            _speechInput.Start(microphone.DeviceNumber, continuous);
            StartListeningButton.IsEnabled = false;
            StopListeningButton.IsEnabled = true;
            PushToTalkButton.IsEnabled = !continuous;
        }
        catch (Exception ex) { StatusText.Text = ex.Message; }
    }

    private LocalSpeechInput CreateSpeechInput()
    {
        var service = new LocalSpeechInput(_modelDirectory);
        service.TextRecognized += text => Dispatcher.Invoke(() =>
        {
            RecognizedTextBox.Text = string.IsNullOrWhiteSpace(RecognizedTextBox.Text)
                ? text
                : RecognizedTextBox.Text.TrimEnd() + " " + text;
        });
        service.InputLevelChanged += level => Dispatcher.Invoke(() =>
        {
            MicrophoneLevelBar.Value = level;
            MicrophoneLevelText.Text = $"{level:0} %";
        });
        service.StatusChanged += status => Dispatcher.Invoke(() => StatusText.Text = status);
        return service;
    }

    private void PushToTalk_Down(object sender, MouseButtonEventArgs e)
    {
        if (MicrophoneModeComboBox.SelectedIndex != 0) return;
        if (_speechInput?.IsRunning == true) return;
        StartCapture(continuous: false);
    }

    private async void PushToTalk_Up(object sender, MouseButtonEventArgs e)
    {
        if (MicrophoneModeComboBox.SelectedIndex != 0) return;
        if (_speechInput is not null) await _speechInput.StopAsync();
        StartListeningButton.IsEnabled = true;
        StopListeningButton.IsEnabled = false;
        PushToTalkButton.IsEnabled = true;
    }

    private async void StopListening_Click(object sender, RoutedEventArgs e)
    {
        if (_speechInput is not null) await _speechInput.StopAsync();
        StartListeningButton.IsEnabled = true;
        StopListeningButton.IsEnabled = false;
        PushToTalkButton.IsEnabled = false;
    }

    private async void InsertText_Click(object sender, RoutedEventArgs e)
    {
        var text = RecognizedTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            StatusText.Text = "Нет текста для вставки.";
            return;
        }
        try
        {
            var target = TargetComboBox.SelectedIndex == 1 ? "tab" : "sidebar";
            await _bridge.InsertTextAsync(text, target);
            StatusText.Text = target == "sidebar"
                ? "Команда передана в боковую панель Chat Voice. Если она закрыта, открой её значком расширения Firefox."
                : "Команда передана в активную вкладку ChatGPT. Проверь текст и отправь.";
        }
        catch (Exception ex) { StatusText.Text = "Не удалось передать текст: " + ex.Message; }
    }

    private void ClearText_Click(object sender, RoutedEventArgs e) => RecognizedTextBox.Clear();

    private void VoiceComboBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (VoiceComboBox.SelectedItem is string voice)
        {
            try { _speaker.SelectVoice(voice); }
            catch (Exception ex) { StatusText.Text = "Не удалось выбрать голос: " + ex.Message; }
        }
    }

    private void SpeechRateSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_speaker is not null)
        {
            try { _speaker.Rate = (int)e.NewValue; } catch { }
        }
    }

    private void StopSpeaking_Click(object sender, RoutedEventArgs e) => _speaker.SpeakAsyncCancelAll();

    private void OpenBridgeFolder_Click(object sender, RoutedEventArgs e)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "BrowserBridge");
        if (Directory.Exists(path))
            Process.Start(new ProcessStartInfo("explorer.exe", path) { UseShellExecute = true });
    }

    private async void Update_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            StatusText.Text = "Проверка обновлений...";
            var release = await UpdaterService.CheckLatestReleaseAsync();
            if (release is null)
            {
                StatusText.Text = "Новых совместимых релизов пока нет.";
                return;
            }
            if (release.Version <= UpdaterService.CurrentVersion)
            {
                StatusText.Text = "Установлена последняя версия.";
                return;
            }
            var answer = MessageBox.Show(
                $"Доступна версия {release.Version}. Скачать и установить?",
                "Обновление Chat Voice", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return;

            var archive = await UpdaterService.DownloadAndVerifyAsync(release);
            UpdaterService.StartUpdate(archive, release);
            Close();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Ошибка обновления: " + ex.Message;
            MessageBox.Show(ex.Message, "Chat Voice — обновление", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void DownloadModel_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            StatusText.Text = "Загрузка русской модели Sherpa-ONNX...";
            await ModelDownloadService.DownloadAsync(_dataRoot);
            StatusText.Text = "Русская модель T-one успешно загружена. Можно включать микрофон.";
        }
        catch (Exception ex)
        {
            StatusText.Text = "Ошибка загрузки модели: " + ex.Message;
            MessageBox.Show(ex.Message, "Chat Voice — модель речи", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_speechInput is not null) await _speechInput.StopAsync();
        _speechInput?.Dispose();
        _speaker.Dispose();
        await _bridge.DisposeAsync();
    }

    private sealed record MicrophoneItem(int DeviceNumber, string Name);
}
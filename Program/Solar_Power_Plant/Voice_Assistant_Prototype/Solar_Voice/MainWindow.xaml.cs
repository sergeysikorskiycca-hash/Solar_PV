using Microsoft.Win32;
using NAudio.Wave;
using SherpaOnnx;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace SolarVoice;

public partial class MainWindow : Window
{
    private const int SampleRate = 16_000;
    private const int MaxRecordingSeconds = 8;
    private const int MaxRecordingBytes = SampleRate * sizeof(short) * MaxRecordingSeconds;

    private readonly object _audioLock = new();
    private readonly DispatcherTimer _recordingTimer;
    private MemoryStream? _audioBuffer;
    private WaveInEvent? _capture;
    private Stopwatch? _recordingClock;
    private string? _modelDirectory;
    private bool _stopRequested;

    public MainWindow()
    {
        InitializeComponent();
        _recordingTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _recordingTimer.Tick += RecordingTimer_Tick;

        var defaultModelPath = Path.Combine(AppContext.BaseDirectory, "Data", "Voice",
            "Models", "sherpa-onnx-small-zipformer-ru-2024-09-18");
        if (Directory.Exists(defaultModelPath))
        {
            _modelDirectory = defaultModelPath;
            ModelFolderTextBox.Text = defaultModelPath;
        }
        RefreshMicrophones();
    }

    private void RefreshMicrophones_Click(object sender, RoutedEventArgs e) => RefreshMicrophones();

    private void RefreshMicrophones()
    {
        var previousDevice = MicrophoneComboBox.SelectedValue as int?;
        var devices = new List<MicrophoneDevice>();
        try
        {
            for (var index = 0; index < WaveIn.DeviceCount; index++)
            {
                var capabilities = WaveIn.GetCapabilities(index);
                devices.Add(new MicrophoneDevice(index, capabilities.ProductName));
            }
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = $"Не удалось получить список микрофонов: {ex.Message}";
        }

        MicrophoneComboBox.ItemsSource = devices;
        if (devices.Count == 0)
        {
            StatusTextBlock.Text = "Микрофоны не обнаружены. Проверьте подключение и разрешение Windows на доступ к микрофону.";
            return;
        }

        var selected = previousDevice.HasValue
            ? devices.FirstOrDefault(device => device.DeviceNumber == previousDevice.Value)
            : null;
        MicrophoneComboBox.SelectedItem = selected ?? devices[0];
        StatusTextBlock.Text = $"Найдено микрофонов: {devices.Count}.";
    }

    private void SelectModel_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Выберите tokens.txt из папки русской модели Sherpa-ONNX",
            Filter = "Файл tokens.txt|tokens.txt|Все файлы|*.*",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true)
            return;

        _modelDirectory = Path.GetDirectoryName(dialog.FileName);
        ModelFolderTextBox.Text = _modelDirectory ?? string.Empty;
        StatusTextBlock.Text = "Папка модели выбрана. Проверка файлов выполняется перед распознаванием.";
    }

    private void StartRecording_Click(object sender, RoutedEventArgs e)
    {
        if (MicrophoneComboBox.SelectedValue is not int deviceNumber)
        {
            StatusTextBlock.Text = "Сначала выберите доступный микрофон.";
            return;
        }

        try
        {
            lock (_audioLock)
            {
                _audioBuffer?.Dispose();
                _audioBuffer = new MemoryStream(MaxRecordingBytes);
            }

            _stopRequested = false;
            _recordingClock = Stopwatch.StartNew();
            _capture = new WaveInEvent
            {
                DeviceNumber = deviceNumber,
                WaveFormat = new WaveFormat(SampleRate, 16, 1),
                BufferMilliseconds = 100
            };
            _capture.DataAvailable += Capture_DataAvailable;
            _capture.RecordingStopped += Capture_RecordingStopped;
            _capture.StartRecording();

            StartRecordingButton.IsEnabled = false;
            StopRecordingButton.IsEnabled = true;
            MicrophoneComboBox.IsEnabled = false;
            LevelProgressBar.Value = 0;
            LevelValueText.Text = "0 %";
            TranscriptTextBox.Clear();
            MetricsTextBlock.Text = string.Empty;
            StatusTextBlock.Text = $"Идёт запись. Максимальная длительность — {MaxRecordingSeconds} секунд.";
            _recordingTimer.Start();
        }
        catch (Exception ex)
        {
            CleanupCapture();
            StatusTextBlock.Text = $"Не удалось начать запись: {ex.Message}";
        }
    }

    private void StopRecording_Click(object sender, RoutedEventArgs e) => StopRecording();

    private void StopRecording()
    {
        if (_capture is null || _stopRequested)
            return;

        _stopRequested = true;
        _recordingTimer.Stop();
        StopRecordingButton.IsEnabled = false;
        StatusTextBlock.Text = "Остановка записи...";
        try
        {
            _capture.StopRecording();
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = $"Ошибка остановки микрофона: {ex.Message}";
            _recordingClock?.Stop();
            CleanupCapture();
            lock (_audioLock)
            {
                _audioBuffer?.Dispose();
                _audioBuffer = null;
            }
            StartRecordingButton.IsEnabled = true;
            StopRecordingButton.IsEnabled = false;
            MicrophoneComboBox.IsEnabled = true;
        }
    }

    private void RecordingTimer_Tick(object? sender, EventArgs e)
    {
        if (_recordingClock is null)
            return;
        var elapsed = _recordingClock.Elapsed;
        RecordingTimeText.Text = elapsed.ToString(@"mm\:ss");
        if (elapsed.TotalSeconds >= MaxRecordingSeconds)
            StopRecording();
    }

    private void Capture_DataAvailable(object? sender, WaveInEventArgs e)
    {
        lock (_audioLock)
        {
            if (_audioBuffer is not null)
            {
                var remaining = MaxRecordingBytes - (int)_audioBuffer.Length;
                var count = Math.Min(e.BytesRecorded, Math.Max(0, remaining));
                if (count > 0)
                    _audioBuffer.Write(e.Buffer, 0, count);
            }
        }

        var peak = 0;
        for (var index = 0; index + 1 < e.BytesRecorded; index += 2)
        {
            var sample = Math.Abs((int)BitConverter.ToInt16(e.Buffer, index));
            if (sample > peak)
                peak = sample;
        }

        var level = Math.Min(100, peak * 100.0 / short.MaxValue);
        Dispatcher.BeginInvoke(new Action(() =>
        {
            LevelProgressBar.Value = level;
            LevelValueText.Text = $"{level:0} %";
        }));
    }

    private void Capture_RecordingStopped(object? sender, StoppedEventArgs e)
    {
        Dispatcher.BeginInvoke(new Action(async () => await FinalizeRecordingAsync(e.Exception)));
    }

    private async Task FinalizeRecordingAsync(Exception? recordingError)
    {
        _recordingTimer.Stop();
        _recordingClock?.Stop();
        CleanupCapture();

        byte[] audioBytes;
        lock (_audioLock)
        {
            audioBytes = _audioBuffer?.ToArray() ?? Array.Empty<byte>();
            _audioBuffer?.Dispose();
            _audioBuffer = null;
        }

        StartRecordingButton.IsEnabled = true;
        StopRecordingButton.IsEnabled = false;
        MicrophoneComboBox.IsEnabled = true;

        if (recordingError is not null)
        {
            StatusTextBlock.Text = $"Ошибка записи: {recordingError.Message}";
            return;
        }
        if (audioBytes.Length < SampleRate * sizeof(short) / 4)
        {
            StatusTextBlock.Text = "Получена слишком короткая запись. Проверьте микрофон и попробуйте ещё раз.";
            return;
        }
        if (!TryValidateModel(out var modelFiles, out var validationMessage))
        {
            StatusTextBlock.Text = validationMessage;
            return;
        }

        StatusTextBlock.Text = "Запись получена. Выполняется локальное распознавание...";
        await RecognizeAsync(audioBytes, modelFiles);
    }

    private bool TryValidateModel(out ModelFiles files, out string message)
    {
        files = default;
        if (string.IsNullOrWhiteSpace(_modelDirectory) || !Directory.Exists(_modelDirectory))
        {
            message = "Сначала выберите папку распакованной русской модели Sherpa-ONNX.";
            return false;
        }

        var tokens = Path.Combine(_modelDirectory, "tokens.txt");
        var encoder = Path.Combine(_modelDirectory, "encoder.int8.onnx");
        var decoder = Path.Combine(_modelDirectory, "decoder.onnx");
        var joiner = Path.Combine(_modelDirectory, "joiner.int8.onnx");
        var missing = new[] { tokens, encoder, decoder, joiner }
            .Where(path => !File.Exists(path))
            .Select(Path.GetFileName)
            .ToArray();

        if (missing.Length > 0)
        {
            message = $"В папке модели не найдены файлы: {string.Join(", ", missing)}";
            return false;
        }

        files = new ModelFiles(tokens, encoder, decoder, joiner);
        message = string.Empty;
        return true;
    }

    private async Task RecognizeAsync(byte[] pcmBytes, ModelFiles modelFiles)
    {
        var stopwatch = Stopwatch.StartNew();
        using var process = Process.GetCurrentProcess();
        var memoryBefore = process.WorkingSet64;
        try
        {
            var recognizedText = await Task.Run(() =>
            {
                var samples = new float[pcmBytes.Length / sizeof(short)];
                for (var index = 0; index < samples.Length; index++)
                {
                    var pcmSample = BitConverter.ToInt16(pcmBytes, index * sizeof(short));
                    samples[index] = pcmSample / 32768.0f;
                }

                var config = new OfflineRecognizerConfig();
                config.FeatConfig.SampleRate = SampleRate;
                config.FeatConfig.FeatureDim = 80;
                config.ModelConfig.Transducer.Encoder = modelFiles.Encoder;
                config.ModelConfig.Transducer.Decoder = modelFiles.Decoder;
                config.ModelConfig.Transducer.Joiner = modelFiles.Joiner;
                config.ModelConfig.Tokens = modelFiles.Tokens;
                config.ModelConfig.NumThreads = 1;
                config.ModelConfig.Provider = "cpu";
                config.ModelConfig.Debug = 0;
                config.DecodingMethod = "greedy_search";

                using var recognizer = new OfflineRecognizer(config);
                using var stream = recognizer.CreateStream();
                stream.AcceptWaveform(SampleRate, samples);
                recognizer.Decode(stream);
                return stream.Result.Text;
            });

            stopwatch.Stop();
            process.Refresh();
            var memoryAfter = process.WorkingSet64;
            TranscriptTextBox.Text = string.IsNullOrWhiteSpace(recognizedText)
                ? "Речь не распознана. Попробуйте говорить ближе к микрофону и без фонового шума."
                : recognizedText;
            MetricsTextBlock.Text =
                $"Время распознавания с загрузкой модели: {stopwatch.Elapsed.TotalSeconds:0.00} с. " +
                $"Рабочая память до/после: {ToMegabytes(memoryBefore):0} / {ToMegabytes(memoryAfter):0} МБ. " +
                "Потоков вычисления: 1.";
            StatusTextBlock.Text = "Распознавание завершено. Обработка выполнялась локально.";
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            StatusTextBlock.Text = $"Ошибка Sherpa-ONNX: {ex.Message}";
            MetricsTextBlock.Text = "Проверьте совместимость разрядности приложения и нативных библиотек Sherpa-ONNX.";
        }
    }

    private static double ToMegabytes(long bytes) => bytes / 1024.0 / 1024.0;

    private void CleanupCapture()
    {
        if (_capture is null)
            return;
        _capture.DataAvailable -= Capture_DataAvailable;
        _capture.RecordingStopped -= Capture_RecordingStopped;
        _capture.Dispose();
        _capture = null;
    }

    protected override void OnClosed(EventArgs e)
    {
        _recordingTimer.Stop();
        try
        {
            _capture?.StopRecording();
        }
        catch
        {
            // Closing the test utility must not be blocked by a capture shutdown error.
        }
        CleanupCapture();
        lock (_audioLock)
        {
            _audioBuffer?.Dispose();
            _audioBuffer = null;
        }
        base.OnClosed(e);
    }

    private sealed record MicrophoneDevice(int DeviceNumber, string Name);
    private readonly record struct ModelFiles(string Tokens, string Encoder, string Decoder, string Joiner);
}

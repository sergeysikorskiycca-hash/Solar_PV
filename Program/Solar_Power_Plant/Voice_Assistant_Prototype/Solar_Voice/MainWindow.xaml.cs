using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using SherpaOnnx;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Threading;

namespace SolarVoice;

public partial class MainWindow : Window
{
    private const int SampleRate = 16_000;
    private const int MaxRecordingSeconds = 600;
    private const string ModelName = "sherpa-onnx-small-zipformer-ru-2024-09-18";

    private static readonly HttpClient ModelHttpClient = new()
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    private static readonly ModelDownloadFile[] ModelDownloadFiles =
    [
        new("tokens.txt", "https://huggingface.co/alphacep/vosk-model-small-ru/resolve/main/lang/tokens.txt", 1_024),
        new("encoder.int8.onnx", "https://huggingface.co/alphacep/vosk-model-small-ru/resolve/main/am/encoder.int8.onnx", 5 * 1024 * 1024),
        new("decoder.onnx", "https://huggingface.co/alphacep/vosk-model-small-ru/resolve/main/am/decoder.onnx", 100 * 1024),
        new("joiner.int8.onnx", "https://huggingface.co/alphacep/vosk-model-small-ru/resolve/main/am/joiner.int8.onnx", 50 * 1024)
    ];

    private readonly object _audioLock = new();
    private RecordingSettings _recordingSettings = new();
    private DateTime _lastVoiceActivityUtc = DateTime.UtcNow;
    private bool _voiceActivityDetected;
    private MMDevice? _captureDevice;
    private WaveFormat? _recordingFormat;
    private int _maxRawRecordingBytes;
    private readonly DispatcherTimer _recordingTimer;
    private FileStream? _recordingStream;
    private string? _recordingFilePath;
    private WasapiCapture? _capture;
    private Stopwatch? _recordingClock;
    private CancellationTokenSource? _downloadCancellation;
    private string? _modelDirectory;
    private bool _stopRequested;

    public MainWindow()
    {
        InitializeComponent();
        _recordingTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _recordingTimer.Tick += RecordingTimer_Tick;

        LoadRecordingSettings();
        RecordingModeComboBox.SelectedIndex = (int)_recordingSettings.Mode;
        RecordingDurationTextBox.Text = _recordingSettings.DurationSeconds.ToString();
        SilenceDurationTextBox.Text = _recordingSettings.SilenceSeconds.ToString();
        SilenceSensitivityTextBox.Text = _recordingSettings.SilenceThresholdPercent.ToString();
        SilenceSensitivityTextBox.Text = _recordingSettings.SilenceThresholdPercent.ToString();
        UpdateRecordingSettingsControls();

        _modelDirectory = GetModelDirectory();
        ModelFolderTextBox.Text = _modelDirectory;
        UpdateModelUi();
        RefreshMicrophones();
        UpdaterService.ConfirmSuccessfulStartup();
    }

    private static string GetModelDirectory() =>
        Path.Combine(UpdaterService.DataDirectory, "Voice", "Models", ModelName);

    private void Update_Click(object sender, RoutedEventArgs e)
    {
        if (_capture is not null || _downloadCancellation is not null)
        {
            StatusTextBlock.Text = "Сначала завершите запись или загрузку модели, затем откройте обновление программы.";
            return;
        }

        var window = new UpdateWindow { Owner = this };
        window.ShowDialog();
    }

    private void UpdateModelUi()
    {
        var installed = TryValidateModel(out _, out _);
        DownloadModelButton.IsEnabled = !installed && _downloadCancellation is null;
        DownloadModelButton.Content = installed ? "Модель установлена" : "Скачать русскую модель";
        ModelStatusTextBlock.Text = installed
            ? "Русская модель готова. Распознавание будет выполняться локально."
            : "Модель ещё не установлена. Для первого распознавания скачайте её из программы.";
    }

    private void RefreshMicrophones_Click(object sender, RoutedEventArgs e) => RefreshMicrophones();

    private void RefreshMicrophones()
    {
        var previousDevice = MicrophoneComboBox.SelectedValue as string;
        var devices = new List<MicrophoneDevice>();
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
                devices.Add(new MicrophoneDevice(device.ID, device.FriendlyName));
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = $"Не удалось получить список микрофонов: {ex.Message}";
        }

        MicrophoneComboBox.ItemsSource = devices;
        if (devices.Count == 0)
        {
            StatusTextBlock.Text = "Активные микрофоны не обнаружены. Проверьте разрешение Windows на доступ к микрофону.";
            return;
        }

        var selected = previousDevice is not null
            ? devices.FirstOrDefault(device => device.DeviceId == previousDevice)
            : null;
        MicrophoneComboBox.SelectedItem = selected ?? devices[0];
        StatusTextBlock.Text = $"Найдено активных микрофонов: {devices.Count}.";
    }

    private async void DownloadModel_Click(object sender, RoutedEventArgs e)
    {
        if (_downloadCancellation is not null)
        {
            _downloadCancellation.Cancel();
            StatusTextBlock.Text = "Отмена загрузки модели...";
            return;
        }

        var cancellation = new CancellationTokenSource();
        _downloadCancellation = cancellation;
        var modelDirectory = GetModelDirectory();
        var temporaryDirectory = modelDirectory + ".download-" + Guid.NewGuid().ToString("N");

        DownloadModelButton.IsEnabled = true;
        DownloadModelButton.Content = "Отменить загрузку";
        ModelProgressBar.Value = 0;
        ModelProgressBar.IsIndeterminate = false;

        try
        {
            var parentDirectory = Path.GetDirectoryName(modelDirectory)
                ?? throw new InvalidOperationException("Не удалось определить папку для модели.");
            Directory.CreateDirectory(parentDirectory);
            Directory.CreateDirectory(temporaryDirectory);

            for (var index = 0; index < ModelDownloadFiles.Length; index++)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                var file = ModelDownloadFiles[index];
                StatusTextBlock.Text = $"Загрузка модели: файл {index + 1} из {ModelDownloadFiles.Length} — {file.Name}.";

                var progress = new Progress<int>(value => ModelProgressBar.Value = value);
                var downloadedPath = Path.Combine(temporaryDirectory, file.Name);
                await DownloadFileAsync(file, downloadedPath, progress, cancellation.Token);

                var downloadedLength = new FileInfo(downloadedPath).Length;
                if (downloadedLength < file.MinimumBytes)
                    throw new InvalidDataException($"Файл {file.Name} загружен не полностью или имеет неверный размер.");
            }

            if (!ValidateModelDirectory(temporaryDirectory, out _, out var validationMessage))
                throw new InvalidDataException($"Проверка модели не пройдена: {validationMessage}");

            // Replace an incomplete previous download only after the new model is fully downloaded and checked.
            if (Directory.Exists(modelDirectory))
                Directory.Delete(modelDirectory, recursive: true);
            Directory.Move(temporaryDirectory, modelDirectory);

            _modelDirectory = modelDirectory;
            ModelFolderTextBox.Text = modelDirectory;
            StatusTextBlock.Text = "Русская модель успешно загружена и проверена.";
        }
        catch (OperationCanceledException)
        {
            StatusTextBlock.Text = "Загрузка модели отменена. Незавершённые файлы удалены.";
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = $"Не удалось загрузить модель: {ex.Message}";
        }
        finally
        {
            try
            {
                if (Directory.Exists(temporaryDirectory))
                    Directory.Delete(temporaryDirectory, recursive: true);
            }
            catch
            {
                // A temporary folder can be cleaned up on the next launch if Windows keeps a file locked.
            }

            _downloadCancellation = null;
            cancellation.Dispose();
            ModelProgressBar.IsIndeterminate = false;
            ModelProgressBar.Value = 0;
            UpdateModelUi();
        }
    }

    private async Task DownloadFileAsync(
        ModelDownloadFile file,
        string destinationPath,
        IProgress<int> progress,
        CancellationToken cancellationToken)
    {
        using var response = await ModelHttpClient.GetAsync(
            file.Url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();

        var expectedLength = response.Content.Headers.ContentLength;
        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
        await using var destination = new FileStream(
            destinationPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            bufferSize: 81920, useAsync: true);

        var buffer = new byte[81920];
        long received = 0;
        while (true)
        {
            var read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken);
            if (read == 0)
                break;

            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            received += read;

            if (expectedLength is > 0)
                progress.Report((int)Math.Clamp(received * 100.0 / expectedLength.Value, 0, 100));
        }

        if (expectedLength is > 0 && received != expectedLength.Value)
            throw new IOException($"Загрузка {file.Name} прервалась: получено {received} из {expectedLength.Value} байт.");

        progress.Report(100);
    }

    private void RecordingModeComboBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (RecordingModeComboBox is not null) UpdateRecordingSettingsControls();
    }

    private void UpdateRecordingSettingsControls()
    {
        RecordingDurationTextBox.IsEnabled = RecordingModeComboBox.SelectedIndex == 1;
        SilenceDurationTextBox.IsEnabled = RecordingModeComboBox.SelectedIndex == 2;
        SilenceSensitivityTextBox.IsEnabled = RecordingModeComboBox.SelectedIndex == 2;
    }

    private string RecordingSettingsPath => Path.Combine(UpdaterService.DataDirectory, "Voice", "recording-settings.json");

    private void LoadRecordingSettings()
    {
        try
        {
            if (File.Exists(RecordingSettingsPath))
                _recordingSettings = System.Text.Json.JsonSerializer.Deserialize<RecordingSettings>(File.ReadAllText(RecordingSettingsPath)) ?? new();
        }
        catch { _recordingSettings = new(); }
        _recordingSettings.Mode = Enum.IsDefined(_recordingSettings.Mode) ? _recordingSettings.Mode : RecordingMode.Manual;
        _recordingSettings.DurationSeconds = Math.Clamp(_recordingSettings.DurationSeconds, 5, 300);
        _recordingSettings.SilenceSeconds = Math.Clamp(_recordingSettings.SilenceSeconds, 1, 10);
        _recordingSettings.SilenceThresholdPercent = Math.Clamp(_recordingSettings.SilenceThresholdPercent, 1, 10);
    }

    private void SaveRecordingSettings()
    {
        _recordingSettings.Mode = (RecordingMode)Math.Clamp(RecordingModeComboBox.SelectedIndex, 0, 2);
        if (int.TryParse(RecordingDurationTextBox.Text, out var duration))
            _recordingSettings.DurationSeconds = Math.Clamp(duration, 5, 300);
        if (int.TryParse(SilenceDurationTextBox.Text, out var silence))
            _recordingSettings.SilenceSeconds = Math.Clamp(silence, 1, 10);
        if (int.TryParse(SilenceSensitivityTextBox.Text, out var sensitivity))
            _recordingSettings.SilenceThresholdPercent = Math.Clamp(sensitivity, 1, 10);
        Directory.CreateDirectory(Path.GetDirectoryName(RecordingSettingsPath)!);
        File.WriteAllText(RecordingSettingsPath, System.Text.Json.JsonSerializer.Serialize(_recordingSettings,
            new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        RecordingDurationTextBox.Text = _recordingSettings.DurationSeconds.ToString();
        SilenceDurationTextBox.Text = _recordingSettings.SilenceSeconds.ToString();
        SilenceSensitivityTextBox.Text = _recordingSettings.SilenceThresholdPercent.ToString();
    }

    private void StartRecording_Click(object sender, RoutedEventArgs e)
    {
        if (MicrophoneComboBox.SelectedValue is not string deviceId || string.IsNullOrWhiteSpace(deviceId))
        {
            StatusTextBlock.Text = "Сначала выберите доступный микрофон.";
            return;
        }

        try
        {
            SaveRecordingSettings();
            lock (_audioLock)
            {
                _recordingStream?.Dispose();
                var recordingDirectory = Path.Combine(UpdaterService.DataDirectory, "Voice", "Recordings");
                Directory.CreateDirectory(recordingDirectory);
                _recordingFilePath = Path.Combine(recordingDirectory, "capture-" + Guid.NewGuid().ToString("N") + ".pcm");
                _recordingStream = new FileStream(_recordingFilePath, FileMode.CreateNew, FileAccess.Write, FileShare.Read,
                    65536, FileOptions.SequentialScan);
            }

            using var enumerator = new MMDeviceEnumerator();
            _captureDevice = enumerator.GetDevice(deviceId);
            _capture = new WasapiCapture(_captureDevice);
            _recordingFormat = _capture.WaveFormat;
            _maxRawRecordingBytes = checked(_recordingFormat.AverageBytesPerSecond * MaxRecordingSeconds);
            _lastVoiceActivityUtc = DateTime.UtcNow;
            _voiceActivityDetected = false;
            _stopRequested = false;
            _recordingClock = Stopwatch.StartNew();
            _capture.DataAvailable += Capture_DataAvailable;
            _capture.RecordingStopped += Capture_RecordingStopped;
            _capture.StartRecording();

            StartRecordingButton.IsEnabled = false;
            StopRecordingButton.IsEnabled = true;
            MicrophoneComboBox.IsEnabled = false;
            LevelProgressBar.Value = 0;
            LevelValueText.Text = "0 %";
            RecordingTimeText.Text = "00:00";
            TranscriptTextBox.Clear();
            MetricsTextBlock.Text = string.Empty;
            StatusTextBlock.Text = _recordingSettings.Mode switch
            {
                RecordingMode.Manual => "Идёт запись до ручной остановки. Защитный предел — 10 минут.",
                RecordingMode.Timed => $"Идёт запись. Автоматическая остановка через {_recordingSettings.DurationSeconds} секунд.",
                _ => $"Идёт запись. Автоматическая остановка после {_recordingSettings.SilenceSeconds} секунд тишины."
            };
            _recordingTimer.Start();
        }
        catch (Exception ex)
        {
            CleanupCapture();
            lock (_audioLock)
            {
                _recordingStream?.Dispose();
                _recordingStream = null;
                try { if (_recordingFilePath is not null && File.Exists(_recordingFilePath)) File.Delete(_recordingFilePath); } catch { }
                _recordingFilePath = null;
            }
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
                _recordingStream?.Dispose();
                _recordingStream = null;
                try { if (_recordingFilePath is not null && File.Exists(_recordingFilePath)) File.Delete(_recordingFilePath); } catch { }
                _recordingFilePath = null;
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
        RecordingTimeText.Text = elapsed.ToString(@"hh\:mm\:ss");
        if (elapsed.TotalSeconds >= MaxRecordingSeconds)
        {
            StatusTextBlock.Text = "Достигнут защитный предел записи 10 минут.";
            StopRecording();
            return;
        }
        if (_recordingSettings.Mode == RecordingMode.Timed && elapsed.TotalSeconds >= _recordingSettings.DurationSeconds)
        {
            StatusTextBlock.Text = "Заданное время записи истекло.";
            StopRecording();
            return;
        }
        if (_recordingSettings.Mode == RecordingMode.Silence && _voiceActivityDetected)
        {
            var silence = DateTime.UtcNow - _lastVoiceActivityUtc;
            if (silence.TotalSeconds >= _recordingSettings.SilenceSeconds)
            {
                StatusTextBlock.Text = $"Обнаружена пауза {_recordingSettings.SilenceSeconds} сек. Начинается распознавание.";
                StopRecording();
            }
            else RecordingTimeText.Text += $" · тишина {silence.TotalSeconds:0.0} с";
        }
    }

    private void Capture_DataAvailable(object? sender, WaveInEventArgs e)
    {
        lock (_audioLock)
        {
            if (_recordingStream is not null)
            {
                var remaining = _maxRawRecordingBytes - (int)_recordingStream.Length;
                var count = Math.Min(e.BytesRecorded, Math.Max(0, remaining));
                if (count > 0)
                    _recordingStream.Write(e.Buffer, 0, count);
            }
        }

        var level = CalculateInputLevel(e.Buffer, e.BytesRecorded, _recordingFormat);
        if (level >= _recordingSettings.SilenceThresholdPercent)
        {
            _lastVoiceActivityUtc = DateTime.UtcNow;
            _voiceActivityDetected = true;
        }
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
        var recordingFormat = _recordingFormat;
        _recordingTimer.Stop();
        _recordingClock?.Stop();
        CleanupCapture();

        byte[] audioBytes;
        lock (_audioLock)
        {
            _recordingStream?.Flush();
            _recordingStream?.Dispose();
            _recordingStream = null;
            audioBytes = _recordingFilePath is not null && File.Exists(_recordingFilePath)
                ? File.ReadAllBytes(_recordingFilePath) : Array.Empty<byte>();
            try
            {
                if (_recordingFilePath is not null && File.Exists(_recordingFilePath))
                    File.Delete(_recordingFilePath);
            }
            catch { }
            _recordingFilePath = null;
        }

        StartRecordingButton.IsEnabled = true;
        StopRecordingButton.IsEnabled = false;
        MicrophoneComboBox.IsEnabled = true;

        if (recordingError is not null)
        {
            StatusTextBlock.Text = $"Ошибка записи: {recordingError.Message}";
            return;
        }
        try
        {
            if (recordingFormat is null)
                throw new InvalidOperationException("Не удалось определить формат аудиопотока микрофона.");
            audioBytes = ConvertToPcm16Mono16k(audioBytes, recordingFormat);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = $"Не удалось обработать звук микрофона: {ex.Message}";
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

    private bool TryValidateModel(out ModelFiles files, out string message) =>
        ValidateModelDirectory(_modelDirectory ?? string.Empty, out files, out message);

    private static bool ValidateModelDirectory(string directory, out ModelFiles files, out string message)
    {
        files = default;
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            message = "Русская модель не установлена. Нажмите «Скачать русскую модель».";
            return false;
        }

        var tokens = Path.Combine(directory, "tokens.txt");
        var encoder = Path.Combine(directory, "encoder.int8.onnx");
        var decoder = Path.Combine(directory, "decoder.onnx");
        var joiner = Path.Combine(directory, "joiner.int8.onnx");
        var requiredFiles = new[]
        {
            (Path: tokens, Name: "tokens.txt", MinimumBytes: 1_024L),
            (Path: encoder, Name: "encoder.int8.onnx", MinimumBytes: 5L * 1024 * 1024),
            (Path: decoder, Name: "decoder.onnx", MinimumBytes: 100L * 1024),
            (Path: joiner, Name: "joiner.int8.onnx", MinimumBytes: 50L * 1024)
        };

        var invalid = requiredFiles
            .Where(file => !File.Exists(file.Path) || new FileInfo(file.Path).Length < file.MinimumBytes)
            .Select(file => file.Name)
            .ToArray();

        if (invalid.Length > 0)
        {
            message = $"Модель неполная или повреждена. Не прошли проверку файлы: {string.Join(", ", invalid)}";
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

    private static double CalculateInputLevel(byte[] buffer, int bytesRecorded, WaveFormat? format)
    {
        if (format is null || bytesRecorded <= 0)
            return 0;
        try
        {
            using var stream = new RawSourceWaveStream(
                new MemoryStream(buffer, 0, bytesRecorded, writable: false), format);
            ISampleProvider samples = stream.ToSampleProvider();
            if (samples.WaveFormat.Channels > 1)
                samples = samples.ToMono();
            var values = new float[2048];
            var peak = 0.0f;
            int read;
            while ((read = samples.Read(values, 0, values.Length)) > 0)
                for (var i = 0; i < read; i++)
                    peak = Math.Max(peak, Math.Abs(values[i]));
            return Math.Min(100, peak * 100.0);
        }
        catch { return 0; }
    }

    private static byte[] ConvertToPcm16Mono16k(byte[] rawAudio, WaveFormat sourceFormat)
    {
        using var rawStream = new RawSourceWaveStream(
            new MemoryStream(rawAudio, writable: false), sourceFormat);
        ISampleProvider samples = rawStream.ToSampleProvider();
        if (samples.WaveFormat.Channels > 1)
            samples = samples.ToMono();
        if (samples.WaveFormat.SampleRate != SampleRate)
            samples = new WdlResamplingSampleProvider(samples, SampleRate);
        using var output = new MemoryStream();
        var floatBuffer = new float[4096];
        int read;
        while ((read = samples.Read(floatBuffer, 0, floatBuffer.Length)) > 0)
        {
            for (var i = 0; i < read; i++)
            {
                var value = (short)Math.Clamp((int)Math.Round(floatBuffer[i] * short.MaxValue),
                    short.MinValue, short.MaxValue);
                output.WriteByte((byte)(value & 0xFF));
                output.WriteByte((byte)((value >> 8) & 0xFF));
            }
        }
        return output.ToArray();
    }

    private void CleanupCapture()
    {
        if (_capture is not null)
        {
            _capture.DataAvailable -= Capture_DataAvailable;
            _capture.RecordingStopped -= Capture_RecordingStopped;
            _capture.Dispose();
            _capture = null;
        }
        _captureDevice?.Dispose();
        _captureDevice = null;
        _recordingFormat = null;
        _maxRawRecordingBytes = 0;
    }

    private void CopyStatus_Click(object sender, RoutedEventArgs e)
    {
        var message = StatusTextBlock.Text;
        if (!string.IsNullOrWhiteSpace(message))
            Clipboard.SetText(message);
    }

    protected override void OnClosed(EventArgs e)
    {
        _recordingTimer.Stop();
        _downloadCancellation?.Cancel();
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
            _recordingStream?.Dispose();
            _recordingStream = null;
            try { if (_recordingFilePath is not null && File.Exists(_recordingFilePath)) File.Delete(_recordingFilePath); } catch { }
            _recordingFilePath = null;
        }
        base.OnClosed(e);
    }

    private enum RecordingMode { Manual = 0, Timed = 1, Silence = 2 }

    private sealed class RecordingSettings
    {
        public RecordingSettings() { }
        public RecordingMode Mode { get; set; } = RecordingMode.Manual;
        public int DurationSeconds { get; set; } = 60;
        public int SilenceSeconds { get; set; } = 2;
        public int SilenceThresholdPercent { get; set; } = 3;
    }

    private sealed record MicrophoneDevice(string DeviceId, string Name);
    private sealed record ModelDownloadFile(string Name, string Url, long MinimumBytes);
    private readonly record struct ModelFiles(string Tokens, string Encoder, string Decoder, string Joiner);
}

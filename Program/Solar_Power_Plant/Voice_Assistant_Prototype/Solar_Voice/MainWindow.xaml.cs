using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using SherpaOnnx;
using ICSharpCode.SharpZipLib.BZip2;
using ICSharpCode.SharpZipLib.Tar;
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

    private static readonly HttpClient ModelHttpClient = new()
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    // T-One is a newer streaming CTC model; Small Zipformer remains as a fallback.
    private const string LegacyLargeModelId = "sherpa-onnx-zipformer-ru-2024-09-18";
    private static readonly ModelDefinition[] AvailableModels =
    [
        new(
            "sherpa-onnx-streaming-t-one-russian-2025-09-08",
            "Русская T-one CTC (2025, потоковая)",
            "https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/sherpa-onnx-streaming-t-one-russian-2025-09-08.tar.bz2",
            IsToneCtc: true),
        new(
            "sherpa-onnx-small-zipformer-ru-2024-09-18",
            "Русская компактная (Small Zipformer, 2024)",
            "https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/sherpa-onnx-small-zipformer-ru-2024-09-18.tar.bz2")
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
    private bool _initializingModelSelection;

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

        InitializeModelSelection();
        UpdateModelUi();
        RefreshMicrophones();
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        InitializeDemoMode();
        UpdaterService.ConfirmSuccessfulStartup();
    }

    private static string ModelsRootDirectory =>
        Path.Combine(UpdaterService.DataDirectory, "Voice", "Models");

    private static string SelectedModelPath =>
        Path.Combine(UpdaterService.DataDirectory, "Voice", "selected-model.txt");

    private static string GetModelDirectory(ModelDefinition model) =>
        Path.Combine(ModelsRootDirectory, model.Id);

    private void InitializeModelSelection()
    {
        _initializingModelSelection = true;
        try
        {
            Directory.CreateDirectory(ModelsRootDirectory);
            var savedId = File.Exists(SelectedModelPath)
                ? File.ReadAllText(SelectedModelPath).Trim()
                : string.Empty;

            // Remove only the obsolete large model folder. User recordings, settings,
            // learned commands and all other model folders are left untouched.
            var obsoleteModelDirectory = Path.Combine(ModelsRootDirectory, LegacyLargeModelId);
            if (Directory.Exists(obsoleteModelDirectory))
            {
                try { Directory.Delete(obsoleteModelDirectory, recursive: true); }
                catch (Exception ex)
                {
                    StatusTextBlock.Text = $"Не удалось удалить старую большую модель: {ex.Message}";
                }
            }

            ModelComboBox.ItemsSource = AvailableModels;
            ModelComboBox.DisplayMemberPath = nameof(ModelDefinition.Name);
            ModelComboBox.SelectedValuePath = nameof(ModelDefinition.Id);
            ModelComboBox.SelectedValue = AvailableModels.Any(model => model.Id == savedId)
                ? savedId
                : AvailableModels[0].Id;
            var selected = ModelComboBox.SelectedItem as ModelDefinition ?? AvailableModels[0];
            _modelDirectory = GetModelDirectory(selected);
            ModelFolderTextBox.Text = _modelDirectory;
            SaveSelectedModel(selected.Id);
        }
        finally
        {
            _initializingModelSelection = false;
        }
    }

    private static void SaveSelectedModel(string modelId)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SelectedModelPath)!);
        File.WriteAllText(SelectedModelPath, modelId);
    }

    private void ModelComboBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_initializingModelSelection || ModelComboBox.SelectedItem is not ModelDefinition model)
            return;
        if (_downloadCancellation is not null)
        {
            StatusTextBlock.Text = "Дождитесь завершения загрузки модели, прежде чем переключать выбор.";
            return;
        }

        _modelDirectory = GetModelDirectory(model);
        ModelFolderTextBox.Text = _modelDirectory;
        SaveSelectedModel(model.Id);
        UpdateModelUi();
    }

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
        var selected = ModelComboBox.SelectedItem as ModelDefinition;
        var installed = TryValidateModel(out _, out _);
        DownloadModelButton.IsEnabled = !installed || _downloadCancellation is not null;
        if (_downloadCancellation is null)
        {
            DownloadModelButton.IsEnabled = !installed;
            DownloadModelButton.Content = installed ? "Модель установлена" : "Загрузить выбранную";
        }
        else
        {
            DownloadModelButton.IsEnabled = true;
            DownloadModelButton.Content = "Отменить загрузку";
        }

        ModelStatusTextBlock.Text = selected is null
            ? "Выберите модель распознавания."
            : installed
                ? $"{selected.Name} установлена. Можно переключиться на другую установленную модель."
                : $"{selected.Name} ещё не установлена. Загрузите её — остальные модели останутся на компьютере.";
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

        if (ModelComboBox.SelectedItem is not ModelDefinition model)
        {
            StatusTextBlock.Text = "Сначала выберите модель из списка.";
            return;
        }

        var modelDirectory = GetModelDirectory(model);
        if (TryValidateModelDirectory(modelDirectory, out _, out _))
        {
            _modelDirectory = modelDirectory;
            UpdateModelUi();
            StatusTextBlock.Text = "Эта модель уже установлена — повторная загрузка не требуется.";
            return;
        }
        if (Directory.Exists(modelDirectory))
        {
            StatusTextBlock.Text = "Папка выбранной модели уже существует, но содержит неполные или повреждённые файлы. Она сохранена без изменений. Удалите или переименуйте её вручную, если хотите повторить установку.";
            return;
        }

        var cancellation = new CancellationTokenSource();
        _downloadCancellation = cancellation;
        var stagingDirectory = Path.Combine(ModelsRootDirectory, ".install-" + Guid.NewGuid().ToString("N"));
        var archivePath = Path.Combine(stagingDirectory, "model.tar.bz2");
        var extractDirectory = Path.Combine(stagingDirectory, "extracted");
        var readyDirectory = Path.Combine(stagingDirectory, "ready");

        DownloadModelButton.IsEnabled = true;
        DownloadModelButton.Content = "Отменить загрузку";
        ModelComboBox.IsEnabled = false;
        ModelProgressBar.Value = 0;
        ModelProgressBar.IsIndeterminate = false;

        try
        {
            Directory.CreateDirectory(ModelsRootDirectory);
            Directory.CreateDirectory(stagingDirectory);
            Directory.CreateDirectory(extractDirectory);

            StatusTextBlock.Text = $"Загрузка архива: {model.Name}.";
            var progress = new Progress<int>(value => ModelProgressBar.Value = value);
            await DownloadFileAsync(
                new ModelDownloadFile("архив модели", model.ArchiveUrl, 1_000_000),
                archivePath, progress, cancellation.Token);
            if (new FileInfo(archivePath).Length < 1_000_000)
                throw new InvalidDataException("Скачанный архив слишком мал и не похож на полный архив модели.");

            cancellation.Token.ThrowIfCancellationRequested();
            StatusTextBlock.Text = "Распаковка архива Sherpa-ONNX...";
            // Extract only the model files we need. This avoids external tar.exe/bzip2
            // dependencies and prevents archive paths from writing outside the staging folder.
            var requiredModelFiles = model.IsToneCtc
                ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "tokens.txt", "model.onnx" }
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    "tokens.txt", "encoder.int8.onnx", "decoder.onnx", "joiner.int8.onnx"
                };
            var extractedModelFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await using (var archiveStream = new FileStream(
                archivePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true))
            await using (var bzipStream = new BZip2InputStream(archiveStream))
            using (var tarStream = new TarInputStream(bzipStream))
            {
                TarEntry? entry;
                while ((entry = tarStream.GetNextEntry()) is not null)
                {
                    cancellation.Token.ThrowIfCancellationRequested();
                    if (entry.IsDirectory)
                        continue;

                    var fileName = Path.GetFileName(entry.Name.Replace('\\', '/'));
                    if (!requiredModelFiles.Contains(fileName))
                        continue;
                    if (!extractedModelFiles.Add(fileName))
                        throw new InvalidDataException($"В архиве обнаружен повторяющийся файл модели: {fileName}");

                    var destinationPath = Path.Combine(extractDirectory, fileName);
                    await using var destination = new FileStream(
                        destinationPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                        81920, useAsync: true);
                    await tarStream.CopyToAsync(destination, cancellation.Token);
                }
            }

            var missingModelFiles = requiredModelFiles.Except(extractedModelFiles, StringComparer.OrdinalIgnoreCase).ToArray();
            if (missingModelFiles.Length > 0)
                throw new InvalidDataException(
                    $"В архиве отсутствуют необходимые файлы модели: {string.Join(", ", missingModelFiles)}");

            cancellation.Token.ThrowIfCancellationRequested();
            var modelSourceDirectory = Directory
                .EnumerateFiles(extractDirectory, "tokens.txt", SearchOption.AllDirectories)
                .Select(Path.GetDirectoryName)
                .FirstOrDefault(directory =>
                    directory is not null && ValidateModelDirectory(directory, out _, out _));

            if (modelSourceDirectory is null)
                throw new InvalidDataException("В архиве не найдены все необходимые файлы модели Sherpa-ONNX.");

            Directory.CreateDirectory(readyDirectory);
            foreach (var fileName in requiredModelFiles)
                File.Copy(Path.Combine(modelSourceDirectory, fileName), Path.Combine(readyDirectory, fileName));

            if (!ValidateModelDirectory(readyDirectory, out _, out var validationMessage))
                throw new InvalidDataException($"Проверка распакованной модели не пройдена: {validationMessage}");

            // Never replace or delete an existing model directory.
            if (Directory.Exists(modelDirectory))
                throw new IOException("Папка модели появилась во время загрузки. Существующие файлы сохранены.");

            Directory.Move(readyDirectory, modelDirectory);
            _modelDirectory = modelDirectory;
            ModelFolderTextBox.Text = modelDirectory;
            StatusTextBlock.Text = $"Модель «{model.Name}» загружена и проверена. Другие модели сохранены.";
        }
        catch (OperationCanceledException)
        {
            StatusTextBlock.Text = "Загрузка модели отменена. Установленные модели не затронуты.";
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = $"Не удалось загрузить модель: {ex.Message}";
        }
        finally
        {
            try
            {
                if (Directory.Exists(stagingDirectory))
                    Directory.Delete(stagingDirectory, recursive: true);
            }
            catch
            {
                // A temporary installation folder can be cleaned up on the next launch.
            }

            _downloadCancellation = null;
            cancellation.Dispose();
            ModelComboBox.IsEnabled = true;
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

    private static bool TryValidateModelDirectory(string directory, out ModelFiles files, out string message) =>
        ValidateModelDirectory(directory, out files, out message);

    private static bool ValidateModelDirectory(string directory, out ModelFiles files, out string message)
    {
        files = default;
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            message = "Русская модель не установлена. Нажмите «Скачать русскую модель».";
            return false;
        }

        var tokens = Path.Combine(directory, "tokens.txt");
        var toneModel = Path.Combine(directory, "model.onnx");
        if (File.Exists(toneModel))
        {
            var toneFiles = new[]
            {
                (Path: tokens, Name: "tokens.txt", MinimumBytes: 100L),
                (Path: toneModel, Name: "model.onnx", MinimumBytes: 10L * 1024 * 1024)
            };
            var toneInvalid = toneFiles
                .Where(file => !File.Exists(file.Path) || new FileInfo(file.Path).Length < file.MinimumBytes)
                .Select(file => file.Name)
                .ToArray();
            if (toneInvalid.Length > 0)
            {
                message = $"Модель T-one неполная или повреждена: {string.Join(", ", toneInvalid)}";
                return false;
            }

            files = new ModelFiles(tokens, null, null, null, toneModel, true);
            message = string.Empty;
            return true;
        }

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

        files = new ModelFiles(tokens, encoder, decoder, joiner, null, false);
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

                if (modelFiles.IsToneCtc)
                {
                    var config = new OnlineRecognizerConfig();
                    config.FeatConfig.SampleRate = SampleRate;
                    config.FeatConfig.FeatureDim = 80;
                    config.ModelConfig.ToneCtc.Model = modelFiles.Model!;
                    config.ModelConfig.Tokens = modelFiles.Tokens;
                    config.ModelConfig.NumThreads = 1;
                    config.ModelConfig.Provider = "cpu";
                    config.ModelConfig.Debug = 0;
                    config.DecodingMethod = "greedy_search";
                    config.EnableEndpoint = 0;

                    using var recognizer = new OnlineRecognizer(config);
                    using var stream = recognizer.CreateStream();
                    stream.AcceptWaveform(SampleRate, samples);
                    stream.AcceptWaveform(SampleRate, new float[SampleRate * 2 / 3]);
                    stream.InputFinished();
                    while (recognizer.IsReady(stream))
                        recognizer.Decode(stream);
                    return recognizer.GetResult(stream).Text;
                }

                var offlineConfig = new OfflineRecognizerConfig();
                offlineConfig.FeatConfig.SampleRate = SampleRate;
                offlineConfig.FeatConfig.FeatureDim = 80;
                offlineConfig.ModelConfig.Transducer.Encoder = modelFiles.Encoder!;
                offlineConfig.ModelConfig.Transducer.Decoder = modelFiles.Decoder!;
                offlineConfig.ModelConfig.Transducer.Joiner = modelFiles.Joiner!;
                offlineConfig.ModelConfig.Tokens = modelFiles.Tokens;
                offlineConfig.ModelConfig.NumThreads = 1;
                offlineConfig.ModelConfig.Provider = "cpu";
                offlineConfig.ModelConfig.Debug = 0;
                offlineConfig.DecodingMethod = "greedy_search";

                using var offlineRecognizer = new OfflineRecognizer(offlineConfig);
                using var offlineStream = offlineRecognizer.CreateStream();
                offlineStream.AcceptWaveform(SampleRate, samples);
                offlineRecognizer.Decode(offlineStream);
                return offlineStream.Result.Text;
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
            if (!string.IsNullOrWhiteSpace(recognizedText))
                ProcessDemoCommand(recognizedText);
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
        DisposeDemoSpeech();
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
    private sealed record ModelDefinition(string Id, string Name, string ArchiveUrl, bool IsToneCtc = false);
    private sealed record ModelDownloadFile(string Name, string Url, long MinimumBytes);
    private readonly record struct ModelFiles(
        string Tokens, string? Encoder, string? Decoder, string? Joiner, string? Model, bool IsToneCtc);
}

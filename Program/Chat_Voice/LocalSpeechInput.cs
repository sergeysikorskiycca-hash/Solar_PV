using NAudio.Wave;
using SherpaOnnx;
using System.IO;

namespace ChatVoice;

internal sealed class LocalSpeechInput : IDisposable
{
    private const int SampleRate = 16_000;
    private readonly string _modelDirectory;
    private WaveInEvent? _capture;
    private MemoryStream? _utterance;
    private DateTime _lastVoiceUtc;
    private bool _voiceDetected;
    private bool _continuous;
    private readonly object _sync = new();

    public event Action<string>? TextRecognized;
    public event Action<float>? InputLevelChanged;
    public event Action<string>? StatusChanged;

    public LocalSpeechInput(string modelDirectory) => _modelDirectory = modelDirectory;

    public bool IsRunning => _capture is not null;

    public void Start(int deviceNumber, bool continuous)
    {
        if (_capture is not null) return;
        var model = Path.Combine(_modelDirectory, "model.onnx");
        var tokens = Path.Combine(_modelDirectory, "tokens.txt");
        if (!File.Exists(model) || !File.Exists(tokens))
            throw new FileNotFoundException("Не найдена русская модель T-one. Сначала скачайте модель.");

        _continuous = continuous;
        _utterance = new MemoryStream();
        _lastVoiceUtc = DateTime.UtcNow;
        _voiceDetected = false;

        var capture = new WaveInEvent
        {
            DeviceNumber = deviceNumber,
            WaveFormat = new WaveFormat(SampleRate, 16, 1),
            BufferMilliseconds = 100
        };
        capture.DataAvailable += Capture_DataAvailable;
        capture.RecordingStopped += Capture_RecordingStopped;
        _capture = capture;
        capture.StartRecording();
        StatusChanged?.Invoke(continuous ? "Постоянное прослушивание включено." : "Микрофон готов.");
    }

    public async Task StopAsync()
    {
        var capture = _capture;
        if (capture is null) return;
        _capture = null;
        capture.StopRecording();
        capture.Dispose();

        byte[]? pending = null;
        lock (_sync)
        {
            if (_utterance is { Length: > 8000 } && _voiceDetected)
                pending = _utterance.ToArray();
            _utterance?.Dispose();
            _utterance = null;
            _voiceDetected = false;
        }
        if (pending is not null)
            await RecognizeAsync(pending);
        StatusChanged?.Invoke("Микрофон выключен.");
    }

    private void Capture_DataAvailable(object? sender, WaveInEventArgs e)
    {
        var peak = 0.0;
        var sum = 0.0;
        var count = e.BytesRecorded / 2;
        for (var i = 0; i < e.BytesRecorded; i += 2)
        {
            var sample = BitConverter.ToInt16(e.Buffer, i) / 32768.0;
            sum += sample * sample;
            peak = Math.Max(peak, Math.Abs(sample));
        }
        var rms = count == 0 ? 0 : Math.Sqrt(sum / count);
        InputLevelChanged?.Invoke((float)Math.Clamp(rms * 350, 0, 100));

        lock (_sync)
        {
            _utterance ??= new MemoryStream();
            if (!_continuous)
            {
                _utterance.Write(e.Buffer, 0, e.BytesRecorded);
                if (rms > 0.012)
                {
                    _voiceDetected = true;
                    _lastVoiceUtc = DateTime.UtcNow;
                }
            }
            else if (rms > 0.012)
            {
                if (!_voiceDetected)
                    _utterance.SetLength(0);
                _utterance.Write(e.Buffer, 0, e.BytesRecorded);
                _voiceDetected = true;
                _lastVoiceUtc = DateTime.UtcNow;
            }
            else if (_voiceDetected)
            {
                _utterance.Write(e.Buffer, 0, e.BytesRecorded);
                if (DateTime.UtcNow - _lastVoiceUtc > TimeSpan.FromMilliseconds(1100) &&
                    _utterance.Length > SampleRate * 2 / 2)
                {
                    var bytes = _utterance.ToArray();
                    _utterance.SetLength(0);
                    _voiceDetected = false;
                    _ = Task.Run(() => RecognizeAsync(bytes));
                }
            }
        }
    }

    private void Capture_RecordingStopped(object? sender, StoppedEventArgs e)
    {
        if (e.Exception is not null)
            StatusChanged?.Invoke("Ошибка микрофона: " + e.Exception.Message);
    }

    private async Task RecognizeAsync(byte[] pcmBytes)
    {
        try
        {
            var model = Path.Combine(_modelDirectory, "model.onnx");
            var tokens = Path.Combine(_modelDirectory, "tokens.txt");
            var result = await Task.Run(() =>
            {
                var samples = new float[pcmBytes.Length / sizeof(short)];
                for (var i = 0; i < samples.Length; i++)
                    samples[i] = BitConverter.ToInt16(pcmBytes, i * 2) / 32768.0f;

                var config = new OnlineRecognizerConfig();
                config.FeatConfig.SampleRate = SampleRate;
                config.FeatConfig.FeatureDim = 80;
                config.ModelConfig.ToneCtc.Model = model;
                config.ModelConfig.Tokens = tokens;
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
            });
            if (!string.IsNullOrWhiteSpace(result))
                TextRecognized?.Invoke(result.Trim());
            else
                StatusChanged?.Invoke("Речь не распознана. Попробуй повторить фразу.");
        }
        catch (Exception ex)
        {
            StatusChanged?.Invoke("Ошибка локального распознавания: " + ex.Message);
        }
    }

    public void Dispose()
    {
        try { _capture?.StopRecording(); } catch { }
        _capture?.Dispose();
        _capture = null;
        _utterance?.Dispose();
    }
}
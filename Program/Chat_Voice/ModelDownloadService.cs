using ICSharpCode.SharpZipLib.BZip2;
using ICSharpCode.SharpZipLib.Tar;
using System.IO;
using System.Net.Http;

namespace ChatVoice;

internal static class ModelDownloadService
{
    private const string ModelUrl =
        "https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/sherpa-onnx-streaming-t-one-russian-2025-09-08.tar.bz2";
    private const string ModelFolder = "sherpa-onnx-streaming-t-one-russian-2025-09-08";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(20) };

    public static async Task DownloadAsync(string dataRoot, IProgress<long>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var downloads = Path.Combine(dataRoot, "Downloads");
        var models = Path.Combine(dataRoot, "Voice", "Models");
        var destination = Path.Combine(models, ModelFolder);
        var archive = Path.Combine(downloads, ModelFolder + ".tar.bz2");
        var stage = Path.Combine(downloads, ModelFolder + ".staging");

        Directory.CreateDirectory(downloads);
        Directory.CreateDirectory(models);
        if (IsModelValid(destination)) return;

        if (File.Exists(archive)) File.Delete(archive);
        if (Directory.Exists(stage)) Directory.Delete(stage, true);
        Directory.CreateDirectory(stage);

        try
        {
            using var response = await Http.GetAsync(ModelUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();
            await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken))
            await using (var target = new FileStream(archive, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
            {
                var buffer = new byte[81920];
                long total = 0;
                while (true)
                {
                    var read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken);
                    if (read == 0) break;
                    total += read;
                    await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    progress?.Report(total);
                }
            }

            await Task.Run(() => ExtractArchive(archive, stage, cancellationToken), cancellationToken);
            var modelFile = Directory.GetFiles(stage, "model.onnx", SearchOption.AllDirectories).FirstOrDefault();
            var tokensFile = Directory.GetFiles(stage, "tokens.txt", SearchOption.AllDirectories).FirstOrDefault();
            if (modelFile is null || tokensFile is null ||
                new FileInfo(modelFile).Length < 10 * 1024 * 1024 ||
                new FileInfo(tokensFile).Length < 100)
                throw new InvalidDataException("Загруженный архив не содержит полную модель T-one.");

            var prepared = Path.Combine(downloads, ModelFolder + ".prepared");
            if (Directory.Exists(prepared)) Directory.Delete(prepared, true);
            Directory.CreateDirectory(prepared);
            File.Copy(modelFile, Path.Combine(prepared, "model.onnx"), true);
            File.Copy(tokensFile, Path.Combine(prepared, "tokens.txt"), true);

            if (Directory.Exists(destination)) Directory.Delete(destination, true);
            Directory.Move(prepared, destination);
        }
        finally
        {
            try { if (File.Exists(archive)) File.Delete(archive); } catch { }
            try { if (Directory.Exists(stage)) Directory.Delete(stage, true); } catch { }
        }
    }

    private static void ExtractArchive(string archivePath, string destination, CancellationToken token)
    {
        using var file = File.OpenRead(archivePath);
        using var bzip = new BZip2InputStream(file);
        using var tar = new TarInputStream(bzip);
        TarEntry? entry;
        var root = Path.GetFullPath(destination) + Path.DirectorySeparatorChar;

        while ((entry = tar.GetNextEntry()) is not null)
        {
            token.ThrowIfCancellationRequested();
            var target = Path.GetFullPath(Path.Combine(destination, entry.Name));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Архив содержит недопустимый путь.");

            if (entry.IsDirectory)
            {
                Directory.CreateDirectory(target);
                continue;
            }

            var directory = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            using var output = File.Create(target);
            tar.CopyEntryContents(output);
        }
    }

    public static bool IsModelValid(string directory)
    {
        var model = Path.Combine(directory, "model.onnx");
        var tokens = Path.Combine(directory, "tokens.txt");
        return File.Exists(model) && File.Exists(tokens) &&
               new FileInfo(model).Length >= 10 * 1024 * 1024 &&
               new FileInfo(tokens).Length >= 100;
    }
}
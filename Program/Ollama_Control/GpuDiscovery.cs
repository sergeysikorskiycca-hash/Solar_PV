using System.Diagnostics;
using System.Text.RegularExpressions;

namespace OllamaControl;

internal sealed record GpuDevice(string Backend, string Id, string Name)
{
    public override string ToString() => Backend + " · " + Id + " · " + Name;
}

internal static class GpuDiscovery
{
    public static List<GpuDevice> Discover()
    {
        var devices = new List<GpuDevice>();
        foreach (var line in Run("nvidia-smi", "--query-gpu=index,name --format=csv,noheader"))
        {
            var parts = line.Split(',', 2);
            if (parts.Length == 2 && int.TryParse(parts[0].Trim(), out _))
                devices.Add(new GpuDevice("CUDA", parts[0].Trim(), parts[1].Trim()));
        }

        var index = 0;
        foreach (var line in Run("vulkaninfo", "--summary"))
        {
            var match = Regex.Match(line, @"deviceName\s*=\s*(.+)$", RegexOptions.IgnoreCase);
            if (match.Success)
                devices.Add(new GpuDevice("Vulkan", index++.ToString(), match.Groups[1].Value.Trim()));
        }
        return devices;
    }

    private static IEnumerable<string> Run(string file, string args)
    {
        var start = new ProcessStartInfo(file, args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        Process? process = null;
        try
        {
            process = Process.Start(start);
            if (process is null) return Array.Empty<string>();

            // Drain both pipes asynchronously before waiting so a full
            // redirected pipe cannot block the child process.
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(5000))
            {
                try { process.Kill(true); } catch { }
                process.WaitForExit();
                return Array.Empty<string>();
            }

            Task.WaitAll(stdout, stderr);
            var combined = stdout.Result + Environment.NewLine + stderr.Result;
            return combined.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        }
        catch
        {
            try { if (process is { HasExited: false }) process.Kill(true); } catch { }
            return Array.Empty<string>();
        }
        finally
        {
            process?.Dispose();
        }
    }
}

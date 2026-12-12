using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace SolarPowerPlant.Connections.Transports.WiFi;

/// <summary>
/// Uses Windows' native WLAN profiles through netsh. The application never stores Wi-Fi passwords.
/// A profile created here is stored by Windows for the current user.
/// </summary>
public static class WindowsWifiNetworkClient
{
    private const string AccessPointPrefix = "SolarPowerPlant-";

    public static async Task<IReadOnlyList<string>> FindSolarPowerPlantAccessPointsAsync()
    {
        var result = await RunNetshAsync("wlan", "show", "networks", "mode=bssid");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in Regex.Matches(
            result.Output,
            @"^\\s*SSID\\s+\\d+\\s*:\\s*(.*?)\\s*$",
            RegexOptions.Multiline | RegexOptions.IgnoreCase))
        {
            var ssid = match.Groups[1].Value.Trim();
            if (ssid.StartsWith(AccessPointPrefix, StringComparison.OrdinalIgnoreCase))
                names.Add(ssid);
        }

        return names.ToArray();
    }

    public static async Task<bool> IsConnectedToAsync(string ssid)
    {
        var result = await RunNetshAsync("wlan", "show", "interfaces");
        foreach (Match match in Regex.Matches(
            result.Output,
            @"^\\s*SSID\\s*:\\s*(.*?)\\s*$",
            RegexOptions.Multiline | RegexOptions.IgnoreCase))
        {
            if (string.Equals(match.Groups[1].Value.Trim(), ssid, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    public static async Task<bool> ConnectUsingSavedProfileAsync(string ssid, TimeSpan timeout)
    {
        try
        {
            await RunNetshAsync("wlan", "connect", $"name={ssid}", $"ssid={ssid}");
            return await WaitForConnectionAsync(ssid, timeout);
        }
        catch
        {
            return false;
        }
    }

    public static async Task<bool> ConnectWithPasswordAsync(
        string ssid, string password, TimeSpan timeout)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length < 8)
            return false;

        var profilePath = Path.Combine(Path.GetTempPath(), $"spp-wifi-{Guid.NewGuid():N}.xml");
        var profile = CreateWlanProfile(ssid, password);
        try
        {
            await File.WriteAllTextAsync(profilePath, profile, new UTF8Encoding(false));
            await RunNetshAsync("wlan", "add", "profile", $"filename={profilePath}", "user=current");
            await RunNetshAsync("wlan", "connect", $"name={ssid}", $"ssid={ssid}");
            return await WaitForConnectionAsync(ssid, timeout);
        }
        finally
        {
            try { File.Delete(profilePath); } catch { }
        }
    }

    private static string CreateWlanProfile(string ssid, string password)
    {
        var safeSsid = System.Security.SecurityElement.Escape(ssid);
        var safePassword = System.Security.SecurityElement.Escape(password);
        return $"""
            <?xml version="1.0"?>
            <WLANProfile xmlns="http://www.microsoft.com/networking/WLAN/profile/v1">
              <name>{safeSsid}</name>
              <SSIDConfig>
                <SSID>
                  <name>{safeSsid}</name>
                </SSID>
              </SSIDConfig>
              <connectionType>ESS</connectionType>
              <connectionMode>auto</connectionMode>
              <MSM>
                <security>
                  <authEncryption>
                    <authentication>WPA2PSK</authentication>
                    <encryption>AES</encryption>
                    <useOneX>false</useOneX>
                  </authEncryption>
                  <sharedKey>
                    <keyType>passPhrase</keyType>
                    <protected>false</protected>
                    <keyMaterial>{safePassword}</keyMaterial>
                  </sharedKey>
                </security>
              </MSM>
            </WLANProfile>
            """;
    }

    private static async Task<bool> WaitForConnectionAsync(string ssid, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        do
        {
            if (await IsConnectedToAsync(ssid))
                return true;
            await Task.Delay(TimeSpan.FromSeconds(1));
        }
        while (DateTime.UtcNow < deadline);

        return await IsConnectedToAsync(ssid);
    }

    private static async Task<(int ExitCode, string Output)> RunNetshAsync(params string[] arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "netsh.exe",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
            throw new InvalidOperationException("Не удалось запустить Windows netsh для управления Wi-Fi.");

        var outputTask = process.StandardOutput.ReadToEndAsync();
        var errorTask = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        var output = await outputTask;
        var error = await errorTask;
        var combined = string.Join(Environment.NewLine, new[] { output, error }
            .Where(value => !string.IsNullOrWhiteSpace(value)));

        if (process.ExitCode != 0)
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(combined)
                ? $"Команда Windows netsh завершилась с кодом {process.ExitCode}."
                : combined.Trim());

        return (process.ExitCode, combined);
    }
}

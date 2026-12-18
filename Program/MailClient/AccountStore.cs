using System.Text.Json;

namespace MailClient;

internal sealed class MailAccount
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Provider { get; set; } = "";
    public string Email { get; set; } = "";
    public string DisplayName { get; set; } = "";
}

internal sealed class MailClientSettings
{
    public List<MailAccount> Accounts { get; set; } = [];
    public Guid? SelectedAccountId { get; set; }
    public bool AutoOpenMailbox { get; set; }
}

internal static class AccountStore
{
    private static readonly string SettingsDirectory =
        Path.Combine(AppContext.BaseDirectory, "Settings");

    private static readonly string SettingsPath =
        Path.Combine(SettingsDirectory, "accounts.json");

    public static MailClientSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath))
                return new MailClientSettings();

            var json = File.ReadAllText(SettingsPath);
            return JsonSerializer.Deserialize<MailClientSettings>(json)
                ?? new MailClientSettings();
        }
        catch
        {
            return new MailClientSettings();
        }
    }

    public static void Save(MailClientSettings settings)
    {
        Directory.CreateDirectory(SettingsDirectory);
        var json = JsonSerializer.Serialize(settings, new JsonSerializerOptions
        {
            WriteIndented = true
        });
        File.WriteAllText(SettingsPath, json);
    }
}

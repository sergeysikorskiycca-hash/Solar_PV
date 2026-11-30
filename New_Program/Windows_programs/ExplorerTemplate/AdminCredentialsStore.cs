using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ExplorerTemplate;

internal static class AdminCredentialsStore
{
    private const int Iterations = 210_000;
    private const int SaltSize = 16;
    private const int HashSize = 32;
    private static readonly object Sync = new();
    private static string FilePath => Path.Combine(UpdaterService.DataDirectory, "Settings", "admin-credentials.json");

    private sealed record Credentials(string Username, string Salt, string PasswordHash, int Iterations);

    public static bool HasCredentials => File.Exists(FilePath);

    public static bool AuthenticateOrCreate(string username, string password, out bool created)
    {
        created = false;
        username = username.Trim();
        if (username.Length is < 2 or > 64)
            throw new InvalidOperationException("Логин должен содержать от 2 до 64 символов.");
        if (password.Length < 8)
            throw new InvalidOperationException("Пароль должен содержать не менее 8 символов.");

        lock (Sync)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            if (!File.Exists(FilePath))
            {
                byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
                byte[] hash = Rfc2898DeriveBytes.Pbkdf2(
                    password, salt, Iterations, HashAlgorithmName.SHA256, HashSize);
                var credentials = new Credentials(
                    username, Convert.ToBase64String(salt), Convert.ToBase64String(hash), Iterations);
                Save(credentials);
                created = true;
                return true;
            }

            Credentials stored;
            try
            {
                stored = JsonSerializer.Deserialize<Credentials>(File.ReadAllText(FilePath))
                    ?? throw new InvalidDataException("Файл учётных данных пуст.");
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException or FormatException)
            {
                throw new InvalidDataException("Файл учётных данных администратора повреждён.", ex);
            }

            if (!string.Equals(username, stored.Username, StringComparison.OrdinalIgnoreCase))
                return false;

            byte[] saltBytes = Convert.FromBase64String(stored.Salt);
            byte[] expected = Convert.FromBase64String(stored.PasswordHash);
            byte[] actual = Rfc2898DeriveBytes.Pbkdf2(
                password, saltBytes, stored.Iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
    }

    private static void Save(Credentials credentials)
    {
        string temporaryPath = FilePath + ".tmp";
        File.WriteAllText(temporaryPath,
            JsonSerializer.Serialize(credentials, new JsonSerializerOptions { WriteIndented = true }),
            new UTF8Encoding(false));
        File.Move(temporaryPath, FilePath, true);
    }
}

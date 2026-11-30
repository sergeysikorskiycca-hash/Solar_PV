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
    private const int RecoveryTokenBytes = 24;
    private static readonly object Sync = new();
    private static string FilePath => Path.Combine(UpdaterService.DataDirectory, "Settings", "admin-credentials.json");

    private sealed class Credentials
    {
        public string Username { get; set; } = "";
        public string Salt { get; set; } = "";
        public string PasswordHash { get; set; } = "";
        public int Iterations { get; set; }
        public string? RecoverySalt { get; set; }
        public string? RecoveryHash { get; set; }
        public int RecoveryIterations { get; set; }
    }

    public static bool HasCredentials => File.Exists(FilePath);

    public static bool AuthenticateOrCreate(
        string username, string password, out bool created, out string? recoveryCode)
    {
        created = false;
        recoveryCode = null;
        username = username.Trim();
        ValidateUsername(username);
        ValidatePassword(password);

        lock (Sync)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            if (!File.Exists(FilePath))
            {
                var credentials = CreateCredentials(username, password);
                recoveryCode = SetNewRecoveryCode(credentials);
                Save(credentials);
                created = true;
                return true;
            }

            Credentials stored = Load();
            if (!string.Equals(username, stored.Username, StringComparison.OrdinalIgnoreCase))
                return false;

            byte[] saltBytes = Convert.FromBase64String(stored.Salt);
            byte[] expected = Convert.FromBase64String(stored.PasswordHash);
            byte[] actual = Rfc2898DeriveBytes.Pbkdf2(
                password, saltBytes, stored.Iterations, HashAlgorithmName.SHA256, expected.Length);
            if (!CryptographicOperations.FixedTimeEquals(actual, expected))
                return false;

            // Existing installations created before recovery support receive a code
            // only after a successful password-authenticated login.
            if (string.IsNullOrWhiteSpace(stored.RecoverySalt) ||
                string.IsNullOrWhiteSpace(stored.RecoveryHash) ||
                stored.RecoveryIterations <= 0)
            {
                recoveryCode = SetNewRecoveryCode(stored);
                Save(stored);
            }

            return true;
        }
    }

    public static bool ResetPasswordWithRecovery(
        string username, string recoveryCode, string newPassword, out string newRecoveryCode)
    {
        newRecoveryCode = "";
        username = username.Trim();
        ValidateUsername(username);
        ValidatePassword(newPassword);

        lock (Sync)
        {
            if (!File.Exists(FilePath))
                return false;

            Credentials stored = Load();
            if (!string.Equals(username, stored.Username, StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(stored.RecoverySalt) ||
                string.IsNullOrWhiteSpace(stored.RecoveryHash) ||
                stored.RecoveryIterations <= 0)
                return false;

            string normalizedCode = NormalizeRecoveryCode(recoveryCode);
            if (normalizedCode.Length != RecoveryTokenBytes * 2)
                return false;

            byte[] recoverySalt = Convert.FromBase64String(stored.RecoverySalt);
            byte[] expected = Convert.FromBase64String(stored.RecoveryHash);
            byte[] actual = Rfc2898DeriveBytes.Pbkdf2(
                normalizedCode, recoverySalt, stored.RecoveryIterations,
                HashAlgorithmName.SHA256, expected.Length);
            if (!CryptographicOperations.FixedTimeEquals(actual, expected))
                return false;

            byte[] passwordSalt = RandomNumberGenerator.GetBytes(SaltSize);
            byte[] passwordHash = HashSecret(newPassword, passwordSalt, Iterations);
            stored.Salt = Convert.ToBase64String(passwordSalt);
            stored.PasswordHash = Convert.ToBase64String(passwordHash);
            stored.Iterations = Iterations;

            // Rotate the recovery token as part of the same atomic credentials write.
            newRecoveryCode = SetNewRecoveryCode(stored);
            Save(stored);
            return true;
        }
    }

    private static Credentials CreateCredentials(string username, string password)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        byte[] hash = HashSecret(password, salt, Iterations);
        return new Credentials
        {
            Username = username,
            Salt = Convert.ToBase64String(salt),
            PasswordHash = Convert.ToBase64String(hash),
            Iterations = Iterations
        };
    }

    private static string SetNewRecoveryCode(Credentials credentials)
    {
        string code = FormatRecoveryCode(Convert.ToHexString(RandomNumberGenerator.GetBytes(RecoveryTokenBytes)));
        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        byte[] hash = HashSecret(NormalizeRecoveryCode(code), salt, Iterations);
        credentials.RecoverySalt = Convert.ToBase64String(salt);
        credentials.RecoveryHash = Convert.ToBase64String(hash);
        credentials.RecoveryIterations = Iterations;
        return code;
    }

    private static byte[] HashSecret(string secret, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(secret, salt, iterations, HashAlgorithmName.SHA256, HashSize);

    private static string NormalizeRecoveryCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
            return "";
        var builder = new StringBuilder(code.Length);
        foreach (char character in code)
        {
            if (character is '-' or ' ' or '\t' or '\r' or '\n')
                continue;
            builder.Append(char.ToUpperInvariant(character));
        }
        return builder.ToString();
    }

    private static string FormatRecoveryCode(string hexadecimal)
    {
        var groups = new string[6];
        for (int i = 0; i < groups.Length; i++)
            groups[i] = hexadecimal.Substring(i * 8, 8);
        return string.Join("-", groups);
    }

    private static void ValidateUsername(string username)
    {
        if (username.Length is < 2 or > 64)
            throw new InvalidOperationException("Логин должен содержать от 2 до 64 символов.");
    }

    private static void ValidatePassword(string password)
    {
        if (password.Length < 8)
            throw new InvalidOperationException("Пароль должен содержать не менее 8 символов.");
    }

    private static Credentials Load()
    {
        try
        {
            return JsonSerializer.Deserialize<Credentials>(File.ReadAllText(FilePath))
                ?? throw new InvalidDataException("Файл учётных данных пуст.");
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or FormatException)
        {
            throw new InvalidDataException("Файл учётных данных администратора повреждён.", ex);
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

using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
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
    private const int CryptProtectUiForbidden = 0x1;
    private static readonly object Sync = new();
    private static string FilePath => Path.Combine(UpdaterService.DataDirectory, "Settings", "admin-credentials.json");
    private static string RememberedPasswordPath => Path.Combine(UpdaterService.DataDirectory, "Settings", "admin-password.cache");
    private static string RememberedRecoveryWordPath => Path.Combine(UpdaterService.DataDirectory, "Settings", "admin-recovery-word.cache");

    private sealed class Credentials
    {
        public string Username { get; set; } = "";
        public string Salt { get; set; } = "";
        public string PasswordHash { get; set; } = "";
        public int Iterations { get; set; }
        public string? RecoverySalt { get; set; }
        public string? RecoveryHash { get; set; }
        public int RecoveryIterations { get; set; }
        public bool RecoveryIsCustom { get; set; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Length;
        public IntPtr Data;
    }

    [DllImport("Crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DataBlob input, string? description, IntPtr optionalEntropy,
        IntPtr reserved, IntPtr prompt, int flags, out DataBlob output);

    [DllImport("Crypt32.dll", SetLastError = true)]
    private static extern bool CryptUnprotectData(
        ref DataBlob input, IntPtr description, IntPtr optionalEntropy,
        IntPtr reserved, IntPtr prompt, int flags, out DataBlob output);

    [DllImport("Kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    public static bool HasCredentials => File.Exists(FilePath);

    public static bool TryGetStoredUsername(out string username)
    {
        username = "";
        if (!File.Exists(FilePath))
            return false;

        try
        {
            lock (Sync)
            {
                username = Load().Username;
                return !string.IsNullOrWhiteSpace(username);
            }
        }
        catch
        {
            username = "";
            return false;
        }
    }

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

            // Older accounts receive a recovery token only after a successful password login.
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

    public static void SetPasswordWithoutAuthentication(string newPassword)
    {
        ValidatePassword(newPassword);
        lock (Sync)
        {
            if (!File.Exists(FilePath))
                throw new InvalidOperationException("Учётная запись администратора ещё не создана.");

            Credentials stored = Load();
            byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
            byte[] hash = HashSecret(newPassword, salt, Iterations);
            stored.Salt = Convert.ToBase64String(salt);
            stored.PasswordHash = Convert.ToBase64String(hash);
            stored.Iterations = Iterations;
            Save(stored);
        }
    }

    public static void SetRecoveryCode(string recoveryCode)
    {
        string normalizedCode = NormalizeRecoveryCode(recoveryCode);
        if (normalizedCode.Length is < 4 or > 128)
            throw new InvalidOperationException("Кодовое слово должно содержать от 4 до 128 символов.");

        lock (Sync)
        {
            if (!File.Exists(FilePath))
                throw new InvalidOperationException("Учётная запись администратора ещё не создана.");

            Credentials stored = Load();
            byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
            byte[] hash = HashSecret(normalizedCode, salt, Iterations);
            stored.RecoverySalt = Convert.ToBase64String(salt);
            stored.RecoveryHash = Convert.ToBase64String(hash);
            stored.RecoveryIterations = Iterations;
            stored.RecoveryIsCustom = true;
            Save(stored);
        }
    }

    public static bool ResetPasswordWithRecovery(
        string username, string recoveryCode, string newPassword, out string? newRecoveryCode)
    {
        newRecoveryCode = null;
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
            if (normalizedCode.Length is < 4 or > 128)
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

            // Preserve the original one-time-token behavior for older accounts.
            // A user-defined recovery word remains valid until changed in account settings.
            if (!stored.RecoveryIsCustom)
                newRecoveryCode = SetNewRecoveryCode(stored);

            Save(stored);
            return true;
        }
    }

    public static void SaveRememberedPassword(string password)
    {
        byte[] plainText = Encoding.UTF8.GetBytes(password);
        try
        {
            byte[] protectedBytes = ProtectForCurrentWindowsUser(plainText, "ExplorerTemplate administrator password");
            try
            {
                string directory = Path.GetDirectoryName(RememberedPasswordPath)!;
                Directory.CreateDirectory(directory);
                string temporaryPath = RememberedPasswordPath + ".tmp";
                File.WriteAllBytes(temporaryPath, protectedBytes);
                File.Move(temporaryPath, RememberedPasswordPath, true);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(protectedBytes);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plainText);
        }
    }

    public static bool TryGetRememberedPassword(out string password)
    {
        password = "";
        if (!File.Exists(RememberedPasswordPath))
            return false;

        try
        {
            byte[] protectedBytes = File.ReadAllBytes(RememberedPasswordPath);
            byte[] plainText = UnprotectForCurrentWindowsUser(protectedBytes);
            try
            {
                password = Encoding.UTF8.GetString(plainText);
                return password.Length > 0;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plainText);
                CryptographicOperations.ZeroMemory(protectedBytes);
            }
        }
        catch
        {
            // A cache copied to another Windows account or damaged on disk is not usable.
            try { ClearRememberedPassword(); } catch { }
            password = "";
            return false;
        }
    }

    public static void ClearRememberedPassword()
    {
        if (File.Exists(RememberedPasswordPath))
            File.Delete(RememberedPasswordPath);
    }

    public static void SaveRememberedRecoveryWord(string recoveryWord)
    {
        byte[] plainText = Encoding.UTF8.GetBytes(recoveryWord);
        try
        {
            byte[] protectedBytes = ProtectForCurrentWindowsUser(
                plainText, "ExplorerTemplate administrator recovery word");
            try
            {
                string directory = Path.GetDirectoryName(RememberedRecoveryWordPath)!;
                Directory.CreateDirectory(directory);
                string temporaryPath = RememberedRecoveryWordPath + ".tmp";
                File.WriteAllBytes(temporaryPath, protectedBytes);
                File.Move(temporaryPath, RememberedRecoveryWordPath, true);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(protectedBytes);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plainText);
        }
    }

    public static bool TryGetRememberedRecoveryWord(out string recoveryWord)
    {
        recoveryWord = "";
        if (!File.Exists(RememberedRecoveryWordPath))
            return false;

        try
        {
            byte[] protectedBytes = File.ReadAllBytes(RememberedRecoveryWordPath);
            byte[] plainText = UnprotectForCurrentWindowsUser(protectedBytes);
            try
            {
                recoveryWord = Encoding.UTF8.GetString(plainText);
                return recoveryWord.Length > 0;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plainText);
                CryptographicOperations.ZeroMemory(protectedBytes);
            }
        }
        catch
        {
            try { ClearRememberedRecoveryWord(); } catch { }
            recoveryWord = "";
            return false;
        }
    }

    public static void ClearRememberedRecoveryWord()
    {
        if (File.Exists(RememberedRecoveryWordPath))
            File.Delete(RememberedRecoveryWordPath);
    }

    private static byte[] ProtectForCurrentWindowsUser(byte[] plainText, string description)
    {
        DataBlob input = CreateBlob(plainText);
        DataBlob output = default;
        try
        {
            if (!CryptProtectData(ref input, description,
                    IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out output))
                throw new Win32Exception(Marshal.GetLastWin32Error());

            byte[] result = new byte[output.Length];
            Marshal.Copy(output.Data, result, 0, output.Length);
            return result;
        }
        finally
        {
            ClearAndFreeBlob(input, localAllocated: false);
            if (output.Data != IntPtr.Zero)
                ClearAndFreeBlob(output, localAllocated: true);
        }
    }

    private static byte[] UnprotectForCurrentWindowsUser(byte[] protectedBytes)
    {
        DataBlob input = CreateBlob(protectedBytes);
        DataBlob output = default;
        try
        {
            if (!CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero,
                    IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out output))
                throw new Win32Exception(Marshal.GetLastWin32Error());

            byte[] result = new byte[output.Length];
            Marshal.Copy(output.Data, result, 0, output.Length);
            return result;
        }
        finally
        {
            ClearAndFreeBlob(input, localAllocated: false);
            if (output.Data != IntPtr.Zero)
                ClearAndFreeBlob(output, localAllocated: true);
        }
    }

    private static DataBlob CreateBlob(byte[] bytes)
    {
        IntPtr memory = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, memory, bytes.Length);
        return new DataBlob { Length = bytes.Length, Data = memory };
    }

    private static void ClearAndFreeBlob(DataBlob blob, bool localAllocated)
    {
        if (blob.Data == IntPtr.Zero)
            return;

        if (blob.Length > 0)
            Marshal.Copy(new byte[blob.Length], 0, blob.Data, blob.Length);

        if (localAllocated)
            LocalFree(blob.Data);
        else
            Marshal.FreeHGlobal(blob.Data);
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
        credentials.RecoveryIsCustom = false;
        return code;
    }

    private static byte[] HashSecret(string secret, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(secret, salt, iterations, HashAlgorithmName.SHA256, HashSize);

    private static string NormalizeRecoveryCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
            return "";

        string normalized = code.Trim().Normalize(NormalizationForm.FormKC).ToUpperInvariant();
        bool legacyToken = true;
        foreach (char character in normalized)
        {
            if (!Uri.IsHexDigit(character) && character is not '-' and not ' ' and not '\t' and not '\r' and not '\n')
            {
                legacyToken = false;
                break;
            }
        }

        if (legacyToken)
        {
            var builder = new StringBuilder(normalized.Length);
            foreach (char character in normalized)
            {
                if (character is '-' or ' ' or '\t' or '\r' or '\n')
                    continue;
                builder.Append(character);
            }
            return builder.ToString();
        }

        return normalized;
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

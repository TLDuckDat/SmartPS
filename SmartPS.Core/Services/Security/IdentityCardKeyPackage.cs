using System.Security.Cryptography;
using System.Text.Json;

namespace SmartPS.Services.Security;

/// <summary>
/// Gói khoá CCCD để chuyển giữa các máy (ADR-017, PLAN 6.8b/6.9): mã hoá AES-256-GCM bằng khoá dẫn từ mật khẩu
/// (PBKDF2-SHA256, 600 000 vòng). <c>--export-desktop-keys</c> chỉ chứa khoá công khai + pepper (desktop mã hoá và tìm kiếm
/// được nhưng không giải mã được); <c>--backup-keys</c> chứa cả khoá bí mật, chỉ để cất ngoại tuyến.
/// </summary>
public static class IdentityCardKeyPackage
{
    public const int MinPasswordLength = 16;
    private const int Iterations = 600_000;

    /// <summary>Đọc khoá của máy này (file DPAPI) rồi ghi gói mã hoá bằng mật khẩu.</summary>
    public static void Export(string keyFile, string packageFile, string password, bool includePrivateKey)
    {
        RequireStrong(password);
        if (File.Exists(packageFile))
        {
            throw new IOException($"Package file already exists: {packageFile}");
        }

        using var keys = FileIdentityCardKeyStore.LoadExisting(keyFile)
            ?? throw new FileNotFoundException("Identity card key file not found. Run --init-keys first.", keyFile);
        if (includePrivateKey && !keys.CanDecrypt)
        {
            throw new InvalidOperationException("This machine only has the public key; a full backup must be made on the server.");
        }

        var plain = keys.Export(includePrivateKey);
        try
        {
            File.WriteAllBytes(packageFile, Seal(plain, password));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    /// <summary>Giải gói bằng mật khẩu và lưu vào file khoá DPAPI của máy này (không ghi đè khoá đang có).</summary>
    /// <returns>true nếu gói có khoá bí mật (máy này sẽ giải mã được CCCD).</returns>
    public static bool Import(string packageFile, string password, string keyFile)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        var plain = Open(File.ReadAllBytes(packageFile), password);
        try
        {
            using var keys = IdentityCardKeys.Import(plain);
            FileIdentityCardKeyStore.SaveNew(keyFile, keys);
            return keys.CanDecrypt;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    public static byte[] Seal(byte[] plain, string password)
    {
        ArgumentNullException.ThrowIfNull(plain);
        var salt = RandomNumberGenerator.GetBytes(16);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(key, 16))
        {
            aes.Encrypt(nonce, plain, cipher, tag);
        }

        CryptographicOperations.ZeroMemory(key);
        return JsonSerializer.SerializeToUtf8Bytes(new Envelope(1, Iterations, salt, nonce, tag, cipher));
    }

    public static byte[] Open(byte[] package, string password)
    {
        var envelope = JsonSerializer.Deserialize<Envelope>(package) ?? throw new CryptographicException("Invalid key package.");
        if (envelope.Version != 1 || envelope.Iterations < 100_000)
        {
            throw new CryptographicException("Unsupported key package.");
        }

        var key = Rfc2898DeriveBytes.Pbkdf2(password, envelope.Salt, envelope.Iterations, HashAlgorithmName.SHA256, 32);
        var plain = new byte[envelope.Cipher.Length];
        try
        {
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(envelope.Nonce, envelope.Cipher, envelope.Tag, plain);
            return plain;
        }
        catch (AuthenticationTagMismatchException)
        {
            throw new CryptographicException("Wrong password or the package was modified.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private static void RequireStrong(string password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinPasswordLength)
        {
            throw new ArgumentException($"The package password must be at least {MinPasswordLength} characters.", nameof(password));
        }
    }

    private sealed record Envelope(int Version, int Iterations, byte[] Salt, byte[] Nonce, byte[] Tag, byte[] Cipher);
}

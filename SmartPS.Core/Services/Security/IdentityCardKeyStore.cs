using System.Runtime.Versioning;
using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;

namespace SmartPS.Services.Security;

/// <summary>Nguồn khoá CCCD; null khi máy này chưa được cấp khoá (khi đó không lưu được CCCD mới).</summary>
public interface IIdentityCardKeyStore
{
    IdentityCardKeys? Keys { get; }
}

/// <summary>
/// Khoá CCCD lưu trong file được mã hoá DPAPI theo máy (SEC-85), mặc định
/// <c>C:\ProgramData\SmartPS\keys\identity-card.keys</c> (cấu hình <c>Security:IdentityCardKeyFile</c>).
/// Khi <c>Security:CreateIdentityCardKeysIfMissing</c> = true (chỉ môi trường phát triển) thì tự tạo khoá mới.
/// </summary>
public sealed class FileIdentityCardKeyStore : IIdentityCardKeyStore, IDisposable
{
    private readonly Lazy<IdentityCardKeys?> _keys;

    public FileIdentityCardKeyStore(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var path = configuration["Security:IdentityCardKeyFile"];
        if (string.IsNullOrWhiteSpace(path))
        {
            path = DefaultPath;
        }

        var createIfMissing = bool.TryParse(configuration["Security:CreateIdentityCardKeysIfMissing"], out var create) && create;
        _keys = new Lazy<IdentityCardKeys?>(() => Load(path, createIfMissing));
    }

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SmartPS", "keys", "identity-card.keys");

    public IdentityCardKeys? Keys => _keys.Value;

    /// <summary>Tạo bộ khoá mới (lệnh --init-keys trên máy chủ). Không ghi đè file đã có.</summary>
    public static void CreateNew(string path)
    {
        if (File.Exists(path))
        {
            throw new IOException($"Identity card key file already exists: {path}");
        }

        using var keys = IdentityCardKeys.Generate();
        Save(path, keys, includePrivateKey: true);
    }

    /// <summary>Đọc file khoá có sẵn (null nếu chưa có) – dùng cho lệnh xuất gói khoá.</summary>
    public static IdentityCardKeys? LoadExisting(string path) => Load(path, createIfMissing: false);

    /// <summary>Lưu bộ khoá nhập từ gói vào file DPAPI của máy này; không ghi đè khoá đang có.</summary>
    public static void SaveNew(string path, IdentityCardKeys keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        if (File.Exists(path))
        {
            throw new IOException($"Identity card key file already exists: {path}");
        }

        Save(path, keys, includePrivateKey: keys.CanDecrypt);
    }

    public void Dispose()
    {
        if (_keys.IsValueCreated)
        {
            _keys.Value?.Dispose();
        }
    }

    private static IdentityCardKeys? Load(string path, bool createIfMissing)
    {
        if (!File.Exists(path))
        {
            if (!createIfMissing)
            {
                return null;
            }

            CreateNew(path);
        }

        return IdentityCardKeys.Import(Unprotect(File.ReadAllBytes(path)));
    }

    private static void Save(string path, IdentityCardKeys keys, bool includePrivateKey)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Protect(keys.Export(includePrivateKey)));
    }

    private static byte[] Protect(byte[] data)
        => OperatingSystem.IsWindows() ? ProtectWindows(data) : data;

    private static byte[] Unprotect(byte[] data)
        => OperatingSystem.IsWindows() ? UnprotectWindows(data) : data;

    [SupportedOSPlatform("windows")]
    private static byte[] ProtectWindows(byte[] data) => ProtectedData.Protect(data, Entropy, DataProtectionScope.LocalMachine);

    [SupportedOSPlatform("windows")]
    private static byte[] UnprotectWindows(byte[] data) => ProtectedData.Unprotect(data, Entropy, DataProtectionScope.LocalMachine);

    private static readonly byte[] Entropy = "SmartPS.IdentityCardKeys.v1"u8.ToArray();
}

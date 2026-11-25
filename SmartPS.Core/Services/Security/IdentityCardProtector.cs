using System.Security.Cryptography;
using System.Text;

namespace SmartPS.Services.Security;

/// <summary>Số CCCD đã bảo vệ để lưu DB: bản mã, blind index (tìm kiếm khớp đủ số) và 4 số cuối (hiển thị che).</summary>
public sealed record ProtectedIdentityCard(byte[] Encrypted, byte[] Hash, string Last4);

/// <summary>
/// Mã hoá CCCD (ADR-012 + ADR-017). Mã hoá lai: mỗi số dùng một khoá AES-256-GCM ngẫu nhiên, khoá AES được bọc
/// bằng RSA-3072-OAEP-SHA256 – máy chỉ có khoá công khai (desktop) mã hoá được nhưng không giải mã được.
/// Định dạng: [phiên bản 1][keyId 1][khoá AES đã bọc 384][nonce 12][tag 16][bản mã].
/// </summary>
public sealed class IdentityCardProtector(IIdentityCardKeyStore keyStore)
{
    private const byte FormatVersion = 1;
    private const int WrappedKeyLength = 384;
    private const int NonceLength = 12;
    private const int TagLength = 16;
    private const int HeaderLength = 2 + WrappedKeyLength + NonceLength + TagLength;

    public bool IsConfigured => keyStore.Keys is not null;

    public bool CanDecrypt => keyStore.Keys?.CanDecrypt == true;

    /// <summary>Chỉ giữ chữ số: "001 203-004 567" → "001203004567".</summary>
    public static string Normalize(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new string(value.Where(char.IsAsciiDigit).ToArray());
    }

    /// <summary>Hiển thị che: chỉ 4 số cuối.</summary>
    public static string Mask(string? last4) => string.IsNullOrEmpty(last4) ? string.Empty : "********" + last4;

    public ProtectedIdentityCard Protect(string identityCard)
    {
        var normalized = Normalize(identityCard);
        if (normalized.Length == 0)
        {
            throw new ArgumentException("The identity card number has no digits.", nameof(identityCard));
        }

        var keys = RequireKeys();
        return new ProtectedIdentityCard(Encrypt(keys, normalized), ComputeHash(keys, normalized), normalized[^Math.Min(4, normalized.Length)..]);
    }

    /// <summary>Blind index để tìm khách theo số CCCD đầy đủ (không cần giải mã).</summary>
    public byte[] Hash(string identityCard) => ComputeHash(RequireKeys(), Normalize(identityCard));

    /// <summary>Giải mã – chỉ máy chủ (có khoá bí mật) làm được; luôn kiểm quyền + ghi nhật ký ở nơi gọi.</summary>
    public string Decrypt(byte[] encrypted)
    {
        ArgumentNullException.ThrowIfNull(encrypted);
        var keys = RequireKeys();
        if (keys.PrivateKey is null)
        {
            throw new InvalidOperationException("This machine has no private key for identity card decryption.");
        }

        if (encrypted.Length <= HeaderLength || encrypted[0] != FormatVersion || encrypted[1] != keys.KeyId)
        {
            throw new CryptographicException("Unsupported identity card cipher text.");
        }

        var span = encrypted.AsSpan();
        var key = keys.PrivateKey.Decrypt(span.Slice(2, WrappedKeyLength).ToArray(), RSAEncryptionPadding.OaepSHA256);
        try
        {
            var nonce = span.Slice(2 + WrappedKeyLength, NonceLength);
            var tag = span.Slice(2 + WrappedKeyLength + NonceLength, TagLength);
            var cipher = span[HeaderLength..];
            var plain = new byte[cipher.Length];
            using var aes = new AesGcm(key, TagLength);
            aes.Decrypt(nonce, cipher, tag, plain);
            return Encoding.ASCII.GetString(plain);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private IdentityCardKeys RequireKeys()
        => keyStore.Keys ?? throw new InvalidOperationException("Identity card encryption keys are not configured on this machine.");

    private static byte[] Encrypt(IdentityCardKeys keys, string normalized)
    {
        var key = RandomNumberGenerator.GetBytes(32);
        try
        {
            var plain = Encoding.ASCII.GetBytes(normalized);
            var output = new byte[HeaderLength + plain.Length];
            output[0] = FormatVersion;
            output[1] = keys.KeyId;

            var wrapped = keys.PublicKey.Encrypt(key, RSAEncryptionPadding.OaepSHA256);
            wrapped.CopyTo(output, 2);

            var nonce = output.AsSpan(2 + WrappedKeyLength, NonceLength);
            RandomNumberGenerator.Fill(nonce);
            var tag = output.AsSpan(2 + WrappedKeyLength + NonceLength, TagLength);

            using var aes = new AesGcm(key, TagLength);
            aes.Encrypt(nonce, plain, output.AsSpan(HeaderLength), tag);
            return output;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private static byte[] ComputeHash(IdentityCardKeys keys, string normalized)
        => HMACSHA256.HashData(keys.Pepper, Encoding.ASCII.GetBytes(normalized));
}

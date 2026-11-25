using System.Security.Cryptography;
using System.Text.Json;

namespace SmartPS.Services.Security;

/// <summary>
/// Khoá mã hoá CCCD (ADR-017): khoá công khai RSA để mã hoá, pepper HMAC cho blind index, và khoá bí mật RSA
/// để giải mã – khoá bí mật chỉ có trên máy chủ, máy desktop không có.
/// </summary>
public sealed class IdentityCardKeys : IDisposable
{
    private IdentityCardKeys(byte keyId, RSA publicKey, RSA? privateKey, byte[] pepper)
    {
        KeyId = keyId;
        PublicKey = publicKey;
        PrivateKey = privateKey;
        Pepper = pepper;
    }

    public byte KeyId { get; }

    public RSA PublicKey { get; }

    public RSA? PrivateKey { get; }

    public byte[] Pepper { get; }

    public bool CanDecrypt => PrivateKey is not null;

    public static IdentityCardKeys Generate(byte keyId = 1)
    {
        var rsa = RSA.Create(3072);
        var publicKey = RSA.Create();
        publicKey.ImportSubjectPublicKeyInfo(rsa.ExportSubjectPublicKeyInfo(), out _);
        return new IdentityCardKeys(keyId, publicKey, rsa, RandomNumberGenerator.GetBytes(32));
    }

    /// <summary>JSON của bộ khoá; <paramref name="includePrivateKey"/> = false cho gói gửi máy desktop.</summary>
    public byte[] Export(bool includePrivateKey)
    {
        var document = new KeyDocument(
            1,
            KeyId,
            Convert.ToBase64String(PublicKey.ExportSubjectPublicKeyInfo()),
            includePrivateKey && PrivateKey is not null ? Convert.ToBase64String(PrivateKey.ExportPkcs8PrivateKey()) : null,
            Convert.ToBase64String(Pepper));
        return JsonSerializer.SerializeToUtf8Bytes(document);
    }

    public static IdentityCardKeys Import(ReadOnlySpan<byte> json)
    {
        var document = JsonSerializer.Deserialize<KeyDocument>(json)
            ?? throw new CryptographicException("Invalid identity card key file.");

        var publicKey = RSA.Create();
        publicKey.ImportSubjectPublicKeyInfo(Convert.FromBase64String(document.PublicKey), out _);

        RSA? privateKey = null;
        if (document.PrivateKey is { Length: > 0 } pkcs8)
        {
            privateKey = RSA.Create();
            privateKey.ImportPkcs8PrivateKey(Convert.FromBase64String(pkcs8), out _);
        }

        return new IdentityCardKeys(document.KeyId, publicKey, privateKey, Convert.FromBase64String(document.Pepper));
    }

    public void Dispose()
    {
        PublicKey.Dispose();
        PrivateKey?.Dispose();
        CryptographicOperations.ZeroMemory(Pepper);
    }

    private sealed record KeyDocument(int Version, byte KeyId, string PublicKey, string? PrivateKey, string Pepper);
}

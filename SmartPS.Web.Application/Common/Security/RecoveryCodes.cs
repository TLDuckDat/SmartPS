using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SmartPS.Web.Application.Common.Security;

/// <summary>
/// Mã khôi phục dùng một lần khi mất thiết bị Authenticator (SECURITY.md SEC-17).
/// Chỉ hiển thị cho người dùng một lần; DB lưu hash SHA-256 (mã đủ ngẫu nhiên nên không cần hàm băm chậm).
/// </summary>
public static class RecoveryCodes
{
    public const int Count = 10;

    // Bỏ các ký tự dễ nhầm (0/O, 1/I/L) để đọc chép tay không sai
    private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    public static IReadOnlyList<string> Generate()
    {
        var codes = new List<string>(Count);
        for (var i = 0; i < Count; i++)
        {
            var chars = new char[8];
            for (var j = 0; j < chars.Length; j++)
            {
                chars[j] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
            }

            codes.Add($"{new string(chars, 0, 4)}-{new string(chars, 4, 4)}");
        }

        return codes;
    }

    public static string HashAll(IEnumerable<string> codes)
        => JsonSerializer.Serialize(codes.Select(Hash).ToList());

    /// <summary>
    /// Thử dùng <paramref name="code"/>: thành công thì trả JSON hash còn lại (mã đã dùng bị xoá), sai thì trả null.
    /// </summary>
    public static string? TryConsume(string storedHashesJson, string code)
    {
        var hashes = JsonSerializer.Deserialize<List<string>>(storedHashesJson) ?? [];
        var candidate = Hash(code);
        var match = hashes.FirstOrDefault(h => CryptographicOperations.FixedTimeEquals(
            Convert.FromHexString(h), Convert.FromHexString(candidate)));

        if (match is null)
        {
            return null;
        }

        hashes.Remove(match);
        return JsonSerializer.Serialize(hashes);
    }

    private static string Hash(string code)
    {
        var normalized = code.Trim().Replace("-", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
    }
}

using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using SmartPS.Models.Portal;
using SmartPS.Web.Application.Abstractions;

namespace SmartPS.Web.Infrastructure.Security;

/// <summary>Cấu hình "Otp": <see cref="HmacKey"/> (base64, ≥ 32 byte) để ở secrets (SEC-61).</summary>
public sealed class OtpOptions
{
    public const string SectionName = "Otp";

    public string? HmacKey { get; set; }
}

/// <summary>
/// HMAC-SHA256(khoá bí mật, mục đích | địa chỉ | mã): lộ bảng VerificationCodes cũng không dò ngược được mã OTP.
/// Không cấu hình khoá (chỉ khi phát triển) thì dùng khoá ngẫu nhiên theo tiến trình – mã cũ mất hiệu lực khi khởi động lại.
/// </summary>
internal sealed class HmacOtpCodeHasher(IOptions<OtpOptions> options) : IOtpCodeHasher
{
    private readonly byte[] _key = string.IsNullOrWhiteSpace(options.Value.HmacKey)
        ? RandomNumberGenerator.GetBytes(32)
        : Convert.FromBase64String(options.Value.HmacKey);

    public byte[] Hash(string target, VerificationPurpose purpose, string code)
        => HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes($"{(int)purpose}|{target}|{code}"));
}

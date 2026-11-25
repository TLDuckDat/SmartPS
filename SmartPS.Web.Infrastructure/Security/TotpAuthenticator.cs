using OtpNet;
using SmartPS.Web.Application.Abstractions;

namespace SmartPS.Web.Infrastructure.Security;

/// <summary>TOTP RFC 6238 (SHA-1, 6 số, 30 giây) tương thích Google/Microsoft Authenticator.</summary>
internal sealed class TotpAuthenticator(TimeProvider clock) : ITotpAuthenticator
{
    private const int SecretBytes = 20;
    private static readonly VerificationWindow s_window = new(previous: 1, future: 1);

    public string GenerateSecret() => Base32Encoding.ToString(KeyGeneration.GenerateRandomKey(SecretBytes));

    public string BuildProvisioningUri(string secret, string accountName)
    {
        var label = Uri.EscapeDataString(accountName);
        return $"otpauth://totp/{label}?secret={secret}&issuer=SmartPS&algorithm=SHA1&digits=6&period=30";
    }

    public bool TryVerify(string secret, string code, long lastUsedTimeStep, out long matchedTimeStep)
    {
        matchedTimeStep = 0;
        if (string.IsNullOrWhiteSpace(secret) || string.IsNullOrWhiteSpace(code))
        {
            return false;
        }

        var totp = new Totp(Base32Encoding.ToBytes(secret));
        if (!totp.VerifyTotp(clock.GetUtcNow().UtcDateTime, code.Trim(), out var step, s_window))
        {
            return false;
        }

        // Chống dùng lại: mã thuộc bước đã dùng (hoặc cũ hơn) bị từ chối dù vẫn trong cửa sổ hợp lệ
        if (step <= lastUsedTimeStep)
        {
            return false;
        }

        matchedTimeStep = step;
        return true;
    }
}

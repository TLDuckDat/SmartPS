namespace SmartPS.Web.Application.Abstractions;

/// <summary>Mã một lần theo thời gian (TOTP, RFC 6238) cho xác thực hai lớp của nhân viên (SECURITY.md SEC-17).</summary>
public interface ITotpAuthenticator
{
    /// <summary>Sinh secret ngẫu nhiên mới (Base32).</summary>
    string GenerateSecret();

    /// <summary>URI <c>otpauth://</c> để ứng dụng Authenticator quét.</summary>
    string BuildProvisioningUri(string secret, string accountName);

    /// <summary>
    /// Kiểm tra <paramref name="code"/> trong cửa sổ ±1 bước; từ chối mã thuộc bước đã dùng
    /// (<paramref name="lastUsedTimeStep"/>) để chống dùng lại. Trả về bước khớp qua <paramref name="matchedTimeStep"/>.
    /// </summary>
    bool TryVerify(string secret, string code, long lastUsedTimeStep, out long matchedTimeStep);
}

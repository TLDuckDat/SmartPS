using System.Text;

namespace SmartPS.Web.Application.Common.Security;

/// <summary>
/// Chính sách mật khẩu theo NIST SP 800-63B (SECURITY.md SEC-11): đủ dài, không ép ký tự đặc biệt,
/// không chứa tên đăng nhập, không vượt 72 byte (giới hạn của BCrypt – thừa sẽ bị cắt âm thầm).
/// Kiểm tra mật khẩu đã lộ nằm ở <see cref="Abstractions.IPasswordBreachChecker"/>.
/// </summary>
public static class PasswordPolicy
{
    public const int StaffMinLength = 12;
    public const int CustomerMinLength = 10;
    public const int MaxLength = 128;
    public const int BcryptMaxBytes = 72;
    public const int BcryptWorkFactor = 12;

    public const string TooShort = "Password.TooShort";
    public const string TooLong = "Password.TooLong";
    public const string ContainsUsername = "Password.ContainsUsername";
    public const string RepeatedCharacter = "Password.RepeatedCharacter";

    /// <summary>Mã lỗi đầu tiên vi phạm, hoặc null khi hợp lệ.</summary>
    public static string? Check(string password, int minLength, string? username)
    {
        ArgumentNullException.ThrowIfNull(password);

        if (password.Length < minLength)
        {
            return TooShort;
        }

        if (password.Length > MaxLength || Encoding.UTF8.GetByteCount(password) > BcryptMaxBytes)
        {
            return TooLong;
        }

        if (!string.IsNullOrWhiteSpace(username) && username.Trim().Length >= 3
            && password.Contains(username.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return ContainsUsername;
        }

        if (password.Distinct().Count() <= 2)
        {
            return RepeatedCharacter;
        }

        return null;
    }
}

using System.Text;
using SmartPS.Services.Security;

namespace SmartPS.Web.Application.Common.Security;

/// <summary>
/// Chính sách mật khẩu dùng chung cho cổng web: tối thiểu 6 ký tự, không ép ký tự đặc biệt,
/// không chứa tên đăng nhập, không vượt 72 byte (giới hạn của BCrypt – thừa sẽ bị cắt âm thầm).
/// Kiểm tra mật khẩu đã lộ nằm ở <see cref="Abstractions.IPasswordBreachChecker"/>.
/// </summary>
public static class PasswordPolicy
{
    public const int StaffMinLength = 6;
    public const int CustomerMinLength = 6;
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
        var normalized = CredentialNormalizer.NormalizePassword(password);
        var normalizedUser = CredentialNormalizer.NormalizeUsername(username);

        if (normalized.Length < minLength)
        {
            return TooShort;
        }

        if (normalized.Length > MaxLength || Encoding.UTF8.GetByteCount(normalized) > BcryptMaxBytes)
        {
            return TooLong;
        }

        if (normalizedUser.Length >= 3
            && normalized.Contains(normalizedUser, StringComparison.OrdinalIgnoreCase))
        {
            return ContainsUsername;
        }

        if (normalized.Distinct().Count() <= 2)
        {
            return RepeatedCharacter;
        }

        return null;
    }
}

using System.Net.Mail;
using System.Text.RegularExpressions;
using SmartPS.Services.Security;

namespace SmartPS.Web.Application.Common.Security;

/// <summary>Chuẩn hoá và kiểm tra email, SĐT di động Việt Nam (SECURITY.md SEC-37).</summary>
public static partial class ContactRules
{
    public const int EmailMaxLength = 254;

    public static string NormalizeEmail(string email) => CredentialNormalizer.NormalizeEmail(email);

    public static bool IsValidEmail(string email)
    {
        var normalized = NormalizeEmail(email);
        if (normalized.Length is 0 or > EmailMaxLength || normalized.Any(char.IsControl))
        {
            return false;
        }

        return MailAddress.TryCreate(normalized, out var address)
               && string.Equals(address.Address, normalized, StringComparison.Ordinal)
               && address.Host.Contains('.', StringComparison.Ordinal);
    }

    /// <summary>Họ tên người: chữ cái (có dấu), dấu cách, chấm, nháy đơn, gạch nối; ≥ 2 ký tự sau khi cắt khoảng trắng.</summary>
    public static bool IsValidPersonName(string name)
    {
        var trimmed = (name ?? string.Empty).Trim();
        return trimmed.Length >= 2 && PersonName().IsMatch(trimmed);
    }

    /// <summary>"+84 912 345 678" → "0912345678"; chỉ giữ chữ số.</summary>
    public static string NormalizePhone(string phone)
    {
        var digits = new string((phone ?? string.Empty).Where(char.IsAsciiDigit).ToArray());
        return digits.StartsWith("84", StringComparison.Ordinal) && digits.Length == 11 ? "0" + digits[2..] : digits;
    }

    /// <summary>Đầu số di động Việt Nam: 03, 05, 07, 08, 09 + 8 chữ số.</summary>
    public static bool IsVietnamMobile(string phone) => VietnamMobile().IsMatch(NormalizePhone(phone));

    /// <summary>"nguyenvana@gmail.com" → "n***@gmail.com" cho nhật ký (SEC-73).</summary>
    public static string MaskEmail(string email)
    {
        var at = email.IndexOf('@', StringComparison.Ordinal);
        return at <= 0 ? "***" : email[0] + "***" + email[at..];
    }

    [GeneratedRegex(@"^[\p{L}\p{M}][\p{L}\p{M} .'’-]*$")]
    private static partial Regex PersonName();

    [GeneratedRegex("^0(3|5|7|8|9)[0-9]{8}$")]
    private static partial Regex VietnamMobile();
}

using System.Text.RegularExpressions;
using SmartPS.Services.GateControl;

namespace SmartPS.Services.Validation;

/// <summary>
/// Bộ quy tắc kiểm tra dữ liệu nhập dùng chung giữa Desktop ViewModels và Core Services
/// (SĐT Việt Nam, CCCD/CMND, biển số xe, hộ gia đình cư dân).
/// </summary>
public static class InputValidationRules
{
    private static readonly Regex PhoneDigitsRegex = new(@"^0\d{8,10}$", RegexOptions.Compiled);
    private static readonly Regex IdentityCardRegex = new(@"^(\d{9}|\d{12})$", RegexOptions.Compiled);

    /// <summary>Chuẩn hóa số điện thoại: bỏ khoảng trắng, dấu chấm, dấu gạch ngang.</summary>
    public static string NormalizePhone(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        return Regex.Replace(raw.Trim(), @"[\s\.\-\(\)]", string.Empty);
    }

    /// <summary>
    /// Kiểm tra số điện thoại: 9–11 chữ số bắt đầu bằng 0.
    /// Trả về null nếu hợp lệ, ngược lại trả thông báo lỗi tiếng Việt.
    /// </summary>
    public static string? ValidatePhoneNumber(string? raw, bool required = true)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return required ? "Vui lòng nhập số điện thoại (9–11 chữ số, bắt đầu bằng 0)." : null;
        }

        var normalized = NormalizePhone(raw);
        if (!PhoneDigitsRegex.IsMatch(normalized))
        {
            return "Số điện thoại phải gồm 9–11 chữ số và bắt đầu bằng số 0.";
        }

        return null;
    }

    /// <summary>
    /// Kiểm tra CCCD/CMND: nếu có nhập phải đúng 9 hoặc 12 chữ số.
    /// Bỏ qua giá trị đã che dạng "********1234" khi đang chỉnh sửa.
    /// </summary>
    public static string? ValidateIdentityCard(string? raw, bool required = false, bool allowMasked = false)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return required ? "Vui lòng nhập số CCCD/CMND (9 hoặc 12 chữ số)." : null;
        }

        var trimmed = raw.Trim();
        if (allowMasked && trimmed.Contains('*', StringComparison.Ordinal))
        {
            return null;
        }

        var compact = Regex.Replace(trimmed, @"\s+", string.Empty);
        if (!IdentityCardRegex.IsMatch(compact))
        {
            return "CCCD/CMND phải gồm đúng 9 hoặc 12 chữ số.";
        }

        return null;
    }

    /// <summary>
    /// Kiểm tra biển số xe dùng chung <see cref="LicensePlateNormalizer"/> (5–12 ký tự chữ/số ASCII).
    /// </summary>
    public static string? ValidateLicensePlate(string? raw, bool required = true)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return required ? "Vui lòng nhập biển số xe." : null;
        }

        var trimmed = raw.Trim();
        if (trimmed.Length > 20)
        {
            return "Biển số xe không được vượt quá 20 ký tự.";
        }

        if (!LicensePlateNormalizer.IsValid(trimmed))
        {
            return "Biển số xe không hợp lệ (cần 5–12 ký tự chữ và số, ví dụ: 59X1-23843 hoặc 30A-123.45).";
        }

        return null;
    }

    /// <summary>
    /// Kiểm tra ràng buộc hộ gia đình đối với khách hàng cư dân.
    /// </summary>
    public static string? ValidateResidentHousehold(bool isResident, int? householdId)
    {
        if (isResident && (!householdId.HasValue || householdId.Value <= 0))
        {
            return "Khách hàng cư dân bắt buộc phải chọn hộ gia đình hợp lệ.";
        }

        return null;
    }
}

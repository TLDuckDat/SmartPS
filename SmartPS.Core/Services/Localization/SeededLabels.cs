using System.Text.RegularExpressions;

namespace SmartPS.Services.Localization;

/// <summary>
/// Hiển thị theo ngôn ngữ đang chọn cho dữ liệu do chính SmartPS tạo sẵn (khu đỗ, tài khoản quản trị, lý do mặc định).
/// Giá trị trong cơ sở dữ liệu giữ nguyên; chữ do người dùng tự nhập trả về y như cũ.
/// </summary>
public static partial class SeededLabels
{
    private static readonly IReadOnlyDictionary<string, string> KeysByValue = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Quản trị viên Hệ thống"] = "Str_Seed_AdminName",
        ["Khu A - Xe Máy (Tầng B1)"] = "Str_Seed_ZoneA",
        ["Khu B - Ô Tô (Tầng B2)"] = "Str_Seed_ZoneB",
        ["Khu C - Xe máy khách (Tầng B1)"] = "Str_Seed_ZoneC",
        ["Khu D - Ô tô (Tầng B2)"] = "Str_Seed_ZoneD2",
        ["Khu D - Ô tô (Tầng B3)"] = "Str_Seed_ZoneD",
        ["Khu E - Xe đạp, xe điện (Sân sau)"] = "Str_Seed_ZoneE",
        ["Khu Cư dân (B2)"] = "Str_Seed_ZoneR",
        ["Khu A - Xe Máy"] = "Str_Seed_ZoneAShort",
        ["Khu B - Ô Tô"] = "Str_Seed_ZoneBShort",
        ["Ô tô con"] = "Str_UI_Car",
        ["Xe tải / Xe khách"] = "Str_Seed_Truck",
        ["MBBank (Ngân hàng Quân Đội)"] = "Str_Seed_MbBank",
        ["Cấp mới vé tháng"] = "Str_TicketReason_Issue",
        ["Đổi phương tiện / biển số"] = "Str_UI_PlateReason",
        ["Khóa vé tạm thời"] = "Str_TicketReason_Lock",
        ["Mở khóa vé hoạt động lại"] = "Str_TicketReason_Unlock",
        ["Tạm khóa thẻ vé tháng"] = "Str_TicketReason_Lock",
        ["Mở khóa thẻ vé tháng"] = "Str_TicketReason_Unlock",
        ["Hủy vé tháng"] = "Str_TicketReason_Cancel",
        ["Hủy vé theo yêu cầu"] = "Str_TicketReason_CancelRequested",
        ["Hoàn tiền được xác nhận từ màn hình Sổ giao dịch"] = "Str_Seed_RefundReason"
    };

    /// <summary>Các khóa cần chụp lại khi xuất báo cáo ở luồng nền.</summary>
    public static IEnumerable<string> Keys => KeysByValue.Values.Distinct();

    public static string Display(string? value, Func<string, string>? lookup = null)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        // Dữ liệu gốc là tiếng Việt nên tiếng Việt hiện đúng câu đã lưu
        if (Money.CurrentCode == "VND") return VehicleTypeLabels.Display(value, lookup);
        if (KeysByValue.TryGetValue(value, out var key))
        {
            var text = lookup is null ? AppText.Get(key) : lookup(key);
            return string.IsNullOrWhiteSpace(text) || text == key ? value : text;
        }

        if (RenewedPattern().Match(value) is { Success: true } renewed)
            return AppText.Get("Str_TicketReason_Renew", renewed.Groups[1].Value) is var r && r != "Str_TicketReason_Renew" ? r : value;

        if (OverstayPattern().Match(value) is { Success: true } o)
            return AppText.Get("Str_Seed_Overstay", o.Groups[1].Value, o.Groups[2].Value, o.Groups[3].Value) is var s && s != "Str_Seed_Overstay" ? s : value;

        return VehicleTypeLabels.Display(value, lookup);
    }

    /// <summary>Dịch phần tên đứng sau mã, ví dụ "CA-0001 - Quản trị viên Hệ thống".</summary>
    public static string DisplayAfterCode(string value)
    {
        var index = value.IndexOf(" - ", StringComparison.Ordinal);
        return index < 0 ? Display(value) : value[..(index + 3)] + Display(value[(index + 3)..]);
    }

    [GeneratedRegex(@"^Gia hạn thêm (\d+) tháng$", RegexOptions.CultureInvariant)]
    private static partial Regex RenewedPattern();

    [GeneratedRegex(@"^Xe gửi quá (\d+) giờ chưa xuất bãi \(vé (.+), vào lúc (.+)\)\.$", RegexOptions.CultureInvariant)]
    private static partial Regex OverstayPattern();
}

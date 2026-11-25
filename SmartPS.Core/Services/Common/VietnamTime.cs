namespace SmartPS.Services.Common;

/// <summary>
/// Giờ Việt Nam (UTC+7, không có giờ mùa hè). Dữ liệu luôn lưu UTC; chỉ đổi sang giờ Việt Nam khi hiển thị,
/// cấp mã chứng từ theo ngày, tính phụ phí qua đêm hoặc lọc theo ngày. Không dùng <c>ToLocalTime()</c>
/// vì múi giờ của máy chủ có thể khác Việt Nam.
/// </summary>
public static class VietnamTime
{
    public static readonly TimeSpan Offset = TimeSpan.FromHours(7);

    /// <summary>Giờ Việt Nam của thời điểm UTC <paramref name="utc"/> (Kind = Unspecified).</summary>
    public static DateTime FromUtc(DateTime utc)
    {
        var value = utc.Kind == DateTimeKind.Local ? utc.ToUniversalTime() : utc;
        return DateTime.SpecifyKind(value + Offset, DateTimeKind.Unspecified);
    }

    /// <summary>Thời điểm UTC của 00:00 ngày <paramref name="vietnamDate"/> theo giờ Việt Nam.</summary>
    public static DateTime DateStartUtc(DateOnly vietnamDate)
        => DateTime.SpecifyKind(vietnamDate.ToDateTime(TimeOnly.MinValue) - Offset, DateTimeKind.Utc);
}

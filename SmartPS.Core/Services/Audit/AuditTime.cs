using SmartPS.Services.Common;

namespace SmartPS.Services.Audit;

/// <summary>Vietnam-time (UTC+7) helpers for audit filtering and display.</summary>
public static class AuditTime
{
    public static readonly TimeSpan VietnamOffset = VietnamTime.Offset;

    public static DateTime VietnamDateStartUtc(DateOnly vietnamDate) => VietnamTime.DateStartUtc(vietnamDate);

    public static DateTime ToVietnamTime(DateTime utc) => VietnamTime.FromUtc(utc);
}

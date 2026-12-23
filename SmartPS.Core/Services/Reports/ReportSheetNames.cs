namespace SmartPS.Services.Reports;

/// <summary>Tên trang tính gốc (tiếng Việt); tệp xuất ra dùng <see cref="ReportWorkbookLabels.SheetName"/> theo ngôn ngữ đang chọn.</summary>
public static class ReportSheetNames
{
    public const string Overview = "Tổng quan";
    public const string Daily = "Theo ngày";
    public const string Hourly = "Theo giờ";
    public const string Shifts = "Theo ca";
    public const string VehicleTypes = "Theo loại xe";
    public const string Sessions = "Chi tiết lượt gửi";

    public static IReadOnlyList<string> All { get; } = new[] { Overview, Daily, Hourly, Shifts, VehicleTypes, Sessions };
}

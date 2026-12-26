namespace SmartPS.Models.Parking;

public class ParkingSettings
{
    public int ExternalMaxTickets { get; set; } = 1;
    public int ExtraPricePercent { get; set; } = 150;
    public int ExternalPricePercent { get; set; } = 200;
    public string? TicketPortalUrl { get; set; }
    public int SettingsId { get; set; }
    public int DefaultMaxVehiclesPerHousehold { get; set; } = 2;

    /// <summary>Xe đang gửi lâu hơn số giờ này được coi là quá hạn (quét sự cố "Xe gửi quá hạn").</summary>
    public int OverstayThresholdHours { get; set; } = 48;

    // ---- Cổng khách (DATA-MODEL §4, Q7–Q9) ----

    /// <summary>Tự duyệt đơn gia hạn đủ điều kiện (bật/tắt được – Q7).</summary>
    public bool AutoApproveRenewals { get; set; } = true;

    /// <summary>Giữ đơn đã duyệt chờ thanh toán bao nhiêu giờ (Q8).</summary>
    public int PaymentHoldHours { get; set; } = 24;

    /// <summary>Cho phép khách chọn thanh toán tại quầy (Q9).</summary>
    public bool AllowPayAtCounter { get; set; } = true;

    /// <summary>Cho phép khách gửi đơn đăng ký mới trên web.</summary>
    public bool AllowOnlineRegistration { get; set; } = true;
}

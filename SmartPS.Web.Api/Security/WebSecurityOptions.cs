using System.ComponentModel.DataAnnotations;

namespace SmartPS.Web.Api.Security;

/// <summary>Cấu hình bảo mật của host (mục "WebSecurity" trong appsettings).</summary>
public sealed class WebSecurityOptions
{
    public const string SectionName = "WebSecurity";

    /// <summary>
    /// true khi chạy sau Cloudflare Tunnel (Production): IP thật lấy từ CF-Connecting-IP và request thiếu header này
    /// bị từ chối (SEC-91, T-SEC-18).
    /// </summary>
    public bool BehindCloudflare { get; set; }

    [Range(1, 1000)]
    public int LoginPermitPerMinute { get; set; } = 5;

    [Range(10, 100_000)]
    public int GlobalPermitPerMinute { get; set; } = 300;

    [Range(1, 1000)]
    public int ExportPermitPerMinute { get; set; } = 5;

    /// <summary>Gửi mã OTP / đăng ký / quên mật khẩu: số lần mỗi giờ cho một IP.</summary>
    [Range(1, 10_000)]
    public int OtpPermitPerHour { get; set; } = 10;

    [Range(1, 10_000)]
    public int PublicLookupPermitPerMinute { get; set; } = 20;

    [Range(1, 10_000)]
    public int PublicReadPermitPerMinute { get; set; } = 60;

    /// <summary>Hỏi chatbot: số câu mỗi phút cho một IP (chống spam).</summary>
    [Range(1, 10_000)]
    public int ChatPermitPerMinute { get; set; } = 15;

    /// <summary>Thao tác ghi trên cổng khách (gửi đơn, tải giấy tờ, khởi tạo thanh toán): mỗi phút theo tài khoản.</summary>
    [Range(1, 10_000)]
    public int PortalWritePermitPerMinute { get; set; } = 20;

    /// <summary>Thao tác quản lý phiên đã đăng nhập (đăng xuất khỏi mọi thiết bị...): mỗi phút theo tài khoản.</summary>
    [Range(1, 10_000)]
    public int SessionActionPermitPerMinute { get; set; } = 15;
}

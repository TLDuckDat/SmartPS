namespace SmartPS.Web.Api.Security;

/// <summary>Scheme xác thực và tên claim của cổng web (SECURITY.md SEC-01).</summary>
internal static class AuthSchemes
{
    /// <summary>Phiên đầy đủ của nhân viên (sau mật khẩu + xác thực hai lớp).</summary>
    public const string Staff = "Staff";

    /// <summary>Phiên tạm giữa các bước đăng nhập (đổi mật khẩu, thiết lập/nhập mã hai lớp); hết hạn sau 10 phút.</summary>
    public const string StaffPending = "StaffPending";

    /// <summary>Phiên khách hàng trên cổng web (30 ngày trượt).</summary>
    public const string Customer = "Customer";

    public const string StaffCookie = "__Host-smartps.staff";
    public const string CustomerCookie = "__Host-smartps.cust";
    public const string StaffPendingCookie = "__Secure-smartps.pending";
    public const string StaffPendingCookiePath = "/api/v1/auth";
    public const string AntiforgeryCookie = "__Host-smartps.af";

    /// <summary>Cookie Angular đọc để gửi lại trong header <see cref="XsrfHeader"/> (không HttpOnly theo thiết kế).</summary>
    public const string XsrfCookie = "__Host-XSRF-TOKEN";
    public const string XsrfHeader = "X-XSRF-TOKEN";

    public static readonly TimeSpan StaffIdleTimeout = TimeSpan.FromHours(8);
    public static readonly TimeSpan StaffAbsoluteLifetime = TimeSpan.FromHours(12);
    public static readonly TimeSpan StaffPendingLifetime = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan CustomerIdleTimeout = TimeSpan.FromDays(30);
}

internal static class SmartPsClaims
{
    public const string SecurityStamp = "sps:stamp";
    public const string Stage = "sps:stage";
}

/// <summary>Tên policy phân quyền.</summary>
internal static class Policies
{
    /// <summary>Nhân viên đã đăng nhập đầy đủ và có quyền Web.AdminPortal.</summary>
    public const string AdminPortal = "AdminPortal";

    /// <summary>Đổi mật khẩu: phiên đầy đủ hoặc phiên tạm ở bước bắt buộc đổi mật khẩu.</summary>
    public const string StaffPasswordChange = "StaffPasswordChange";

    /// <summary>Khách hàng đã đăng nhập cổng khách.</summary>
    public const string Customer = "Customer";

    public const string PendingSetupMfa = "StaffPending:SetupMfa";
    public const string PendingVerifyMfa = "StaffPending:VerifyMfa";

    /// <summary>Tiền tố policy động theo permission, vd "perm:Report.View".</summary>
    public const string PermissionPrefix = "perm:";

    public static string Permission(string permission) => PermissionPrefix + permission;
}

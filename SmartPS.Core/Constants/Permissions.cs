using System.Reflection;

namespace SmartPS.Constants;

public static class Permissions
{
    // Quản lý người dùng
    public const string UserView = "User.View";
    public const string UserCreate = "User.Create";
    public const string UserEdit = "User.Edit";
    public const string UserDelete = "User.Delete";

    // Quản lý vai trò & quyền hạn
    public const string RoleView = "Role.View";
    public const string RoleManage = "Role.Manage";

    // Quản lý bãi đỗ xe & phương tiện ra vào
    public const string ParkingView = "Parking.View";
    public const string ParkingCheckIn = "Parking.CheckIn";
    public const string ParkingCheckOut = "Parking.CheckOut";
    public const string ParkingConfigure = "Parking.Configure";

    // Quản lý biểu phí & báo cáo doanh thu
    public const string PricingManage = "Pricing.Manage";
    public const string ReportView = "Report.View";
    public const string ReportExport = "Report.Export";

    public const string ShiftView = "Shift.View";
    public const string ShiftOpen = "Shift.Open";
    public const string ShiftClose = "Shift.Close";
    public const string ShiftReview = "Shift.Review";
    public const string ShiftAdjust = "Shift.Adjust";

    // Hoàn tiền, nhật ký hệ thống, cài đặt, sự cố
    public const string PaymentRefund = "Payment.Refund";
    public const string AuditView = "Audit.View";
    public const string AuditVerify = "Audit.Verify";
    public const string SettingsManage = "Settings.Manage";
    public const string IncidentManage = "Incident.Manage";

    // Cổng web: được đăng nhập khu quản trị web (mặc định Admin + Manager; Operator chỉ dùng desktop)
    public const string WebAdminPortal = "Web.AdminPortal";
    // Quản lý tài khoản web của khách (khoá, gỡ liên kết, xoá theo yêu cầu – SEC-83); mặc định chỉ Admin
    public const string WebManageCustomerAccounts = "Web.ManageCustomerAccounts";
    // Xem số CCCD đầy đủ (giải mã trên server, có nhật ký – ADR-012); mặc định Admin + Manager
    public const string WebViewIdentityCard = "Web.ViewIdentityCard";

    // Đơn đăng ký/gia hạn vé tháng gửi từ cổng khách (mặc định Admin + Manager)
    public const string RegistrationView = "Registration.View";
    public const string RegistrationReview = "Registration.Review";

    public static readonly IReadOnlyList<string> ModuleOrder = new[]
    {
        "User", "Role", "Parking", "Pricing", "Report", "Shift", "Payment", "Audit", "Settings", "Incident", "Web", "Registration"
    };

    public static IReadOnlyList<string> GetAll()
    {
        return typeof(Permissions)
            .GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
            .Where(fi => fi.IsLiteral && !fi.IsInitOnly && fi.FieldType == typeof(string))
            .Select(fi => (string)fi.GetValue(null)!)
            .ToList();
    }

    public static string GetModule(string permissionName)
    {
        var dot = permissionName?.IndexOf('.') ?? -1;
        if (dot <= 0)
        {
            throw new ArgumentException("Permission name must have the form 'Module.Action'.", nameof(permissionName));
        }

        return permissionName![..dot];
    }
}

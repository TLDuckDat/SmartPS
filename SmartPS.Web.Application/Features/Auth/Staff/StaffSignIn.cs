namespace SmartPS.Web.Application.Features.Auth.Staff;

/// <summary>
/// Bước tiếp theo nhân viên phải hoàn thành trước khi có phiên đăng nhập web đầy đủ.
/// Thứ tự: đổi mật khẩu (nếu mật khẩu do quản trị cấp) → thiết lập hoặc nhập mã xác thực hai lớp.
/// </summary>
public enum StaffSignInStage
{
    ChangePassword,
    SetupMfa,
    VerifyMfa,
}

/// <summary>
/// Kết quả một bước đăng nhập. <see cref="NextStage"/> = null nghĩa là đã hoàn tất: tầng API cấp phiên đầy đủ;
/// ngược lại tầng API cấp phiên tạm chỉ dùng được cho bước <see cref="NextStage"/>.
/// </summary>
public sealed record StaffSignInTicket(int UserId, string Username, string SecurityStamp, StaffSignInStage? NextStage)
{
    public bool IsCompleted => NextStage is null;
}

/// <summary>Mã lỗi ổn định của luồng đăng nhập nhân viên (frontend tra chuỗi i18n theo mã).</summary>
public static class StaffAuthErrors
{
    public const string InvalidCredentials = "Auth.InvalidCredentials";
    public const string LockedOut = "Auth.LockedOut";
    public const string NoWebAccess = "Auth.NoWebAccess";
    public const string InvalidCode = "Auth.InvalidMfaCode";
    public const string MfaAlreadyEnabled = "Auth.MfaAlreadyEnabled";
    public const string MfaNotStarted = "Auth.MfaNotStarted";
    public const string WrongStage = "Auth.WrongStage";
    public const string SessionExpired = "Auth.SessionExpired";
    public const string PasswordReused = "Password.SameAsCurrent";
    public const string PasswordBreached = "Password.Breached";
}

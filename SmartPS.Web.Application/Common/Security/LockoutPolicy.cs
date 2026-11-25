namespace SmartPS.Web.Application.Common.Security;

/// <summary>
/// Khoá đăng nhập web sau nhiều lần sai liên tiếp, thời gian khoá tăng dần (SECURITY.md SEC-13).
/// Không khoá vĩnh viễn để kẻ gian không thể cố tình khoá tài khoản quản trị mãi mãi.
/// </summary>
public static class LockoutPolicy
{
    public const int MaxFailedAttempts = 5;

    /// <summary>Thời gian khoá cho lần khoá thứ <paramref name="level"/> (0 = lần đầu): 15, 30, rồi 60 phút.</summary>
    public static TimeSpan Duration(byte level) => level switch
    {
        0 => TimeSpan.FromMinutes(15),
        1 => TimeSpan.FromMinutes(30),
        _ => TimeSpan.FromMinutes(60),
    };
}

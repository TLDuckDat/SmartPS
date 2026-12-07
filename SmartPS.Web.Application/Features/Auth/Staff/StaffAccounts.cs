using Microsoft.EntityFrameworkCore;
using SmartPS.Constants;
using SmartPS.Data;
using SmartPS.Models.Audit;
using SmartPS.Models.Auth;
using SmartPS.Services.Audit;
using SmartPS.Services.Authorization;
using SmartPS.Services.Security;
using SmartPS.Web.Application.Common.Results;
using SmartPS.Web.Application.Common.Security;

namespace SmartPS.Web.Application.Features.Auth.Staff;

/// <summary>Logic dùng chung của các bước đăng nhập nhân viên trên web.</summary>
internal static class StaffAccounts
{
    private const string Channel = "web";

    /// <summary>Hash giả để thời gian xử lý tên đăng nhập không tồn tại giống tên có thật (SEC-12).</summary>
    private static readonly Lazy<string> s_dummyHash =
        new(() => BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString("N"), PasswordPolicy.BcryptWorkFactor));

    public static void BurnPasswordCheck(string password) => BCrypt.Net.BCrypt.Verify(password, s_dummyHash.Value);

    public static Task<User?> FindByUsernameAsync(SmartPsDbContext db, string username, CancellationToken ct)
    {
        var normalized = CredentialNormalizer.NormalizeUsername(username);
        return WithRoleAndMfa(db).FirstOrDefaultAsync(
            u => EF.Functions.Collate(u.Username, SmartPsDbContext.CaseInsensitiveCollation) == normalized, ct);
    }

    public static Task<User?> FindByIdAsync(SmartPsDbContext db, int userId, CancellationToken ct)
        => WithRoleAndMfa(db).FirstOrDefaultAsync(u => u.UserId == userId, ct);

    public static bool HasWebAccess(User user)
        => user.IsActive
           && (SystemRoles.IsSystemAdmin(user.Role?.RoleName)
               || (user.Role?.RolePermissions.Any(rp => rp.Permission?.PermissionName == Permissions.WebAdminPortal) ?? false));

    public static bool IsLockedOut(User user, DateTime nowUtc) => user.LockoutEndUtc is { } end && end > nowUtc;

    /// <summary>Mật khẩu do quản trị viên đặt (hoặc tạo từ desktop) phải đổi trước lần dùng web đầu tiên.</summary>
    public static StaffSignInStage? NextStageAfterPassword(User user)
    {
        if (user.PasswordChangedAt is null)
        {
            return StaffSignInStage.ChangePassword;
        }

        return NextStageAfterPasswordChange(user);
    }

    public static StaffSignInStage NextStageAfterPasswordChange(User user)
        => user.Mfa?.EnabledAt is null ? StaffSignInStage.SetupMfa : StaffSignInStage.VerifyMfa;

    public static StaffSignInTicket Ticket(User user, StaffSignInStage? nextStage)
        => new(user.UserId, user.Username, user.SecurityStamp, nextStage);

    public static void ResetFailures(User user)
    {
        user.FailedLoginCount = 0;
        user.LockoutLevel = 0;
        user.LockoutEndUtc = null;
    }

    /// <summary>
    /// Ghi nhận một lần nhập sai (mật khẩu hoặc mã xác thực). Đủ <see cref="LockoutPolicy.MaxFailedAttempts"/> lần thì khoá
    /// theo thời gian tăng dần. Trả về true khi lần sai này làm tài khoản bị khoá.
    /// </summary>
    public static bool RegisterFailure(User user, DateTime nowUtc)
    {
        user.FailedLoginCount++;
        if (user.FailedLoginCount < LockoutPolicy.MaxFailedAttempts)
        {
            return false;
        }

        user.LockoutEndUtc = nowUtc + LockoutPolicy.Duration(user.LockoutLevel);
        user.LockoutLevel = (byte)Math.Min(user.LockoutLevel + 1, byte.MaxValue);
        user.FailedLoginCount = 0;
        return true;
    }

    public static Error InvalidCredentials()
        => Error.Unauthorized(StaffAuthErrors.InvalidCredentials, "The username or password is incorrect.");

    public static Error LockedOut()
        => Error.Locked(StaffAuthErrors.LockedOut, "Sign-in is temporarily locked. Try again later.");

    public static Error SessionExpired()
        => Error.Unauthorized(StaffAuthErrors.SessionExpired, "The sign-in session is no longer valid. Sign in again.");

    public static AuditActor Actor(User user) => new(user.UserId, user.Username, user.Role?.RoleName ?? string.Empty);

    public static Task LogFailedAsync(IAuditService audit, User? user, string attemptedUsername, string reason)
    {
        var name = attemptedUsername.Length > AuditRecordFactory.MaxUsernameLength
            ? attemptedUsername[..AuditRecordFactory.MaxUsernameLength]
            : attemptedUsername;
        var actor = user is null ? new AuditActor(null, name, string.Empty) : Actor(user);

        return audit.LogAsync(new AuditEntry(
            AuditActions.AuthLoginFailed,
            AuditOutcome.Failed,
            Details: new { AttemptedUsername = name, Reason = reason, Channel },
            Actor: actor));
    }

    public static Task LogAsync(IAuditService audit, User user, string action, object? details = null)
        => audit.LogAsync(new AuditEntry(action, AuditOutcome.Success, "User", user.UserId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            details ?? new { Channel }, Actor(user)));

    /// <summary>Hoàn tất đăng nhập: cập nhật lần đăng nhập web cuối và ghi AUTH_LOGIN_SUCCESS.</summary>
    public static async Task<StaffSignInTicket> CompleteAsync(
        SmartPsDbContext db, IAuditService audit, User user, DateTime nowUtc, string method, CancellationToken ct)
    {
        ResetFailures(user);
        user.LastWebLoginAt = nowUtc;
        await db.SaveChangesAsync(ct);
        await LogAsync(audit, user, AuditActions.AuthLoginSuccess, new { Channel, Method = method });
        return Ticket(user, null);
    }

    private static IQueryable<User> WithRoleAndMfa(SmartPsDbContext db)
        => db.Users
            .Include(u => u.Role)
                .ThenInclude(r => r.RolePermissions)
                    .ThenInclude(rp => rp.Permission)
            .Include(u => u.Mfa)
            .AsSplitQuery();
}

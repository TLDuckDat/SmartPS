using System.Globalization;
using SmartPS.Constants;
using SmartPS.Models.Audit;
using SmartPS.Models.Portal;
using SmartPS.Services.Audit;
using SmartPS.Web.Application.Abstractions;
using SmartPS.Web.Application.Common.Results;
using SmartPS.Web.Application.Common.Security;

namespace SmartPS.Web.Application.Features.Auth.Customer;

/// <summary>Kết quả đăng nhập khách: tầng API cấp cookie phiên khách từ thông tin này.</summary>
public sealed record CustomerSignInTicket(int AccountId, string Email, string SecurityStamp);

/// <summary>Mã lỗi ổn định của luồng tài khoản khách hàng.</summary>
public static class CustomerAuthErrors
{
    public const string InvalidCredentials = "Auth.InvalidCredentials";
    public const string LockedOut = "Auth.LockedOut";
    public const string InvalidCode = "Auth.InvalidOtp";
    public const string CaptchaFailed = "Security.CaptchaFailed";
    public const string ConsentRequired = "Auth.ConsentRequired";
    public const string LinkNoMatch = "Portal.LinkNoMatch";
    public const string LinkAmbiguous = "Portal.LinkAmbiguous";
    public const string LinkLocked = "Portal.LinkLocked";
    public const string AlreadyLinked = "Portal.AlreadyLinked";
}

/// <summary>Logic dùng chung của tài khoản khách (đăng nhập, khoá tạm, nhật ký, nội dung email).</summary>
internal static class CustomerAccounts
{
    public const string RoleName = "Customer";

    /// <summary>Phiên bản chính sách quyền riêng tư hiện hành (trang /privacy) – khách phải đồng ý khi đăng ký.</summary>
    public const string CurrentConsentVersion = "2026-11";

    public static Error InvalidCredentials()
        => Error.Unauthorized(CustomerAuthErrors.InvalidCredentials, "The email or password is incorrect.");

    public static Error LockedOut()
        => Error.Locked(CustomerAuthErrors.LockedOut, "Sign-in is temporarily locked. Try again later.");

    public static Error CaptchaFailed()
        => Error.Validation(CustomerAuthErrors.CaptchaFailed, "The anti-bot check failed. Please try again.");

    public static bool IsLockedOut(CustomerAccount account, DateTime now) => account.LockoutEndUtc is { } end && end > now;

    public static bool RegisterFailure(CustomerAccount account, DateTime now)
    {
        account.FailedLoginCount++;
        if (account.FailedLoginCount < LockoutPolicy.MaxFailedAttempts)
        {
            return false;
        }

        account.LockoutEndUtc = now + LockoutPolicy.Duration(account.LockoutLevel);
        account.LockoutLevel = (byte)Math.Min(account.LockoutLevel + 1, byte.MaxValue);
        account.FailedLoginCount = 0;
        return true;
    }

    public static void ResetFailures(CustomerAccount account)
    {
        account.FailedLoginCount = 0;
        account.LockoutLevel = 0;
        account.LockoutEndUtc = null;
    }

    public static CustomerSignInTicket Ticket(CustomerAccount account) => new(account.CustomerAccountId, account.Email, account.SecurityStamp);

    /// <summary>Định danh trong nhật ký: không ghi email đầy đủ (SEC-73).</summary>
    public static AuditActor Actor(CustomerAccount? account, string email)
        => new(null, account is null
            ? "customer:" + ContactRules.MaskEmail(email)
            : "customer:" + account.CustomerAccountId.ToString(CultureInfo.InvariantCulture), RoleName);

    public static Task LogAsync(IAuditService audit, CustomerAccount account, string action, object? details = null)
        => audit.LogAsync(new AuditEntry(
            action, AuditOutcome.Success, "CustomerAccount",
            account.CustomerAccountId.ToString(CultureInfo.InvariantCulture),
            details ?? new { Channel = "web" }, Actor(account, account.Email)));

    public static Task LogFailedAsync(IAuditService audit, CustomerAccount? account, string email, string reason)
        => audit.LogAsync(new AuditEntry(
            AuditActions.AuthLoginFailed, AuditOutcome.Failed,
            Details: new { Reason = reason, Channel = "web", Email = ContactRules.MaskEmail(email) },
            Actor: Actor(account, email)));
}

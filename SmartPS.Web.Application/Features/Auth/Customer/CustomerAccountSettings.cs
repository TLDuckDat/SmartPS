using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SmartPS.Constants;
using SmartPS.Data;
using SmartPS.Models.Portal;
using SmartPS.Services.Audit;
using SmartPS.Services.Security;
using SmartPS.Web.Application.Abstractions;
using SmartPS.Web.Application.Common.Results;
using SmartPS.Web.Application.Common.Security;
using SmartPS.Web.Application.Features.Portal;

namespace SmartPS.Web.Application.Features.Auth.Customer;

public sealed record RequestEmailChangeCommand(int AccountId, string NewEmail, string CurrentPassword);

public sealed record ConfirmEmailChangeCommand(int AccountId, string NewEmail, string Code);

public sealed record UpdateCustomerPreferencesCommand(
    int AccountId, string DisplayName, string ContactPhone, bool NotifyByEmail, string PreferredLanguage);

public sealed class RequestEmailChangeValidator : AbstractValidator<RequestEmailChangeCommand>
{
    public RequestEmailChangeValidator()
    {
        RuleFor(x => x.NewEmail).NotEmpty().MaximumLength(ContactRules.EmailMaxLength)
            .Must(ContactRules.IsValidEmail).WithErrorCode("Contact.InvalidEmail")
            .Must(e => !DisposableEmailDomains.IsDisposable(e)).WithErrorCode(DisposableEmailDomains.ErrorCode);
        RuleFor(x => x.CurrentPassword).NotEmpty().MaximumLength(PasswordPolicy.MaxLength);
    }
}

public sealed class ConfirmEmailChangeValidator : AbstractValidator<ConfirmEmailChangeCommand>
{
    public ConfirmEmailChangeValidator()
    {
        RuleFor(x => x.NewEmail).NotEmpty().MaximumLength(ContactRules.EmailMaxLength);
        RuleFor(x => x.Code).NotEmpty().Matches("^[0-9]{6}$");
    }
}

public sealed class UpdateCustomerPreferencesValidator : AbstractValidator<UpdateCustomerPreferencesCommand>
{
    public UpdateCustomerPreferencesValidator()
    {
        RuleFor(x => x.DisplayName).NotEmpty().MaximumLength(100)
            .Must(ContactRules.IsValidPersonName).WithErrorCode("Contact.InvalidName");
        RuleFor(x => x.ContactPhone).NotEmpty().MaximumLength(20)
            .Must(ContactRules.IsVietnamMobile).WithErrorCode("Contact.InvalidPhone");
        RuleFor(x => x.PreferredLanguage).Must(l => CustomerEmails.Languages.Contains(l));
    }
}

/// <summary>
/// Đổi email đăng nhập (PLAN 3.3): bước 1 kiểm mật khẩu hiện tại rồi gửi mã tới email mới. Email mới đã có tài khoản
/// thì chủ email đó nhận thư báo thay vì mã – người yêu cầu nhận cùng một câu trả lời (chống dò tài khoản).
/// </summary>
public sealed class RequestEmailChangeHandler(
    IDbContextFactory<SmartPsDbContext> dbFactory, IEmailSender email, OtpService otp, TimeProvider clock)
{
    public async Task<Result> HandleAsync(RequestEmailChangeCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        var now = clock.GetUtcNow().UtcDateTime;
        var newEmail = ContactRules.NormalizeEmail(command.NewEmail);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var account = await CustomerAccountSettings.FindActiveAsync(db, command.AccountId, ct);
        if (account is null)
        {
            return CustomerAccountSettings.SessionExpired();
        }

        if (await CustomerAccountSettings.CheckPasswordAsync(db, account, command.CurrentPassword, now, ct) is { } passwordError)
        {
            return passwordError;
        }

        if (newEmail == account.Email)
        {
            return Error.Validation("Contact.SameEmail", "The new email is the same as the current one.",
                new Dictionary<string, string[]> { ["newEmail"] = ["Contact.SameEmail"] });
        }

        if (await db.CustomerAccounts.AnyAsync(a => a.Email == newEmail, ct))
        {
            await email.SendAsync(CustomerEmails.AlreadyRegistered(newEmail, account.PreferredLanguage), ct);
            return Result.Success();
        }

        await otp.IssueAsync(newEmail, VerificationPurpose.ChangeEmail,
            code => CustomerEmails.ChangeEmailCode(newEmail, code, account.PreferredLanguage), ct);
        return Result.Success();
    }
}

/// <summary>
/// Đổi email bước 2: mã đúng thì đổi email, huỷ mọi phiên (SecurityStamp mới), báo về email cũ và trả phiên mới
/// cho trình duyệt đang thao tác.
/// </summary>
public sealed class ConfirmEmailChangeHandler(
    IDbContextFactory<SmartPsDbContext> dbFactory, IEmailSender email, OtpService otp, IAuditService audit, TimeProvider clock)
{
    public async Task<Result<CustomerSignInTicket>> HandleAsync(ConfirmEmailChangeCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        var now = clock.GetUtcNow().UtcDateTime;
        var newEmail = ContactRules.NormalizeEmail(command.NewEmail);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var account = await CustomerAccountSettings.FindActiveAsync(db, command.AccountId, ct);
        if (account is null)
        {
            return CustomerAccountSettings.SessionExpired();
        }

        if (!await otp.VerifyAsync(newEmail, VerificationPurpose.ChangeEmail, command.Code, ct)
            || await db.CustomerAccounts.AnyAsync(a => a.Email == newEmail, ct))
        {
            return Error.Validation(CustomerAuthErrors.InvalidCode, "The verification code is not valid or has expired.");
        }

        var oldEmail = account.Email;
        account.Email = newEmail;
        account.EmailVerifiedAt = now;
        account.SecurityStamp = Guid.NewGuid().ToString("N");
        account.UpdatedAt = now;
        PortalNotifications.Add(db, account.CustomerAccountId, NotificationType.EmailChanged, now,
            new Dictionary<string, string> { ["email"] = ContactRules.MaskEmail(newEmail) });
        await db.SaveChangesAsync(ct);

        await CustomerAccounts.LogAsync(audit, account, AuditActions.CustomerEmailChanged,
            new { Channel = "web", From = ContactRules.MaskEmail(oldEmail), To = ContactRules.MaskEmail(newEmail) });
        await email.SendAsync(CustomerEmails.EmailChanged(oldEmail, ContactRules.MaskEmail(newEmail), account.PreferredLanguage), ct);
        return CustomerAccounts.Ticket(account);
    }
}

/// <summary>Đăng xuất mọi thiết bị: đổi SecurityStamp nên mọi cookie phiên khách cũ bị từ chối ở lần kiểm tra kế tiếp.</summary>
public sealed class RevokeCustomerSessionsHandler(IDbContextFactory<SmartPsDbContext> dbFactory, IAuditService audit, TimeProvider clock)
{
    public async Task<Result> HandleAsync(int accountId, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var account = await CustomerAccountSettings.FindActiveAsync(db, accountId, ct);
        if (account is null)
        {
            return CustomerAccountSettings.SessionExpired();
        }

        account.SecurityStamp = Guid.NewGuid().ToString("N");
        account.UpdatedAt = now;
        PortalNotifications.Add(db, account.CustomerAccountId, NotificationType.SessionsRevoked, now);
        await db.SaveChangesAsync(ct);
        await CustomerAccounts.LogAsync(audit, account, AuditActions.CustomerSessionsRevoked);
        return Result.Success();
    }
}

/// <summary>Cập nhật tên hiển thị, SĐT liên hệ, ngôn ngữ email và tuỳ chọn nhận thông báo qua email.</summary>
public sealed class UpdateCustomerPreferencesHandler(IDbContextFactory<SmartPsDbContext> dbFactory, TimeProvider clock)
{
    public async Task<Result> HandleAsync(UpdateCustomerPreferencesCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var account = await CustomerAccountSettings.FindActiveAsync(db, command.AccountId, ct);
        if (account is null)
        {
            return CustomerAccountSettings.SessionExpired();
        }

        account.DisplayName = command.DisplayName.Trim();
        account.ContactPhone = ContactRules.NormalizePhone(command.ContactPhone);
        account.NotifyByEmail = command.NotifyByEmail;
        account.PreferredLanguage = CustomerEmails.Normalize(command.PreferredLanguage);
        account.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

internal static class CustomerAccountSettings
{
    public static Task<CustomerAccount?> FindActiveAsync(SmartPsDbContext db, int accountId, CancellationToken ct)
        => db.CustomerAccounts.FirstOrDefaultAsync(a => a.CustomerAccountId == accountId && a.Status == CustomerAccountStatus.Active, ct);

    public static Error SessionExpired() => Error.Unauthorized("Auth.SessionExpired", "The session is no longer valid.");

    /// <summary>Kiểm mật khẩu hiện tại cho thao tác nhạy cảm; sai nhiều lần thì khoá tạm như đăng nhập.</summary>
    public static async Task<Error?> CheckPasswordAsync(
        SmartPsDbContext db, CustomerAccount account, string password, DateTime now, CancellationToken ct)
    {
        if (CustomerAccounts.IsLockedOut(account, now))
        {
            return CustomerAccounts.LockedOut();
        }

        if (CredentialNormalizer.VerifyPassword(password, account.PasswordHash, out var needsLegacyRehash))
        {
            if (needsLegacyRehash)
            {
                account.PasswordHash = BCrypt.Net.BCrypt.HashPassword(
                    CredentialNormalizer.NormalizePassword(password), PasswordPolicy.BcryptWorkFactor);
                await db.SaveChangesAsync(ct);
            }

            return null;
        }

        CustomerAccounts.RegisterFailure(account, now);
        await db.SaveChangesAsync(ct);
        return Error.Validation(CustomerAuthErrors.InvalidCredentials, "The current password is incorrect.",
            new Dictionary<string, string[]> { ["currentPassword"] = [CustomerAuthErrors.InvalidCredentials] });
    }
}

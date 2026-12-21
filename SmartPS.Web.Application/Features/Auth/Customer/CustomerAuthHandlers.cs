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

public sealed record RegisterCustomerCommand(
    string Email, string DisplayName, string ContactPhone, string Password, bool AcceptPrivacyPolicy, string? CaptchaToken,
    string? PreferredLanguage = null);

public sealed record VerifyCustomerEmailCommand(string Email, string Code);

public sealed record CustomerLoginCommand(string Email, string Password, string? CaptchaToken, bool RememberMe = true);

public sealed record ForgotCustomerPasswordCommand(string Email, string? CaptchaToken);

public sealed record ResetCustomerPasswordCommand(string Email, string Code, string NewPassword);

public sealed record VerifyResetCodeCommand(string Email, string Code);

public sealed record ChangeCustomerPasswordCommand(int AccountId, string CurrentPassword, string NewPassword);

public sealed class RegisterCustomerValidator : AbstractValidator<RegisterCustomerCommand>
{
    public RegisterCustomerValidator()
    {
        RuleFor(x => x.Email).NotEmpty().MaximumLength(ContactRules.EmailMaxLength)
            .Must(ContactRules.IsValidEmail).WithErrorCode("Contact.InvalidEmail")
            .Must(e => !DisposableEmailDomains.IsDisposable(e)).WithErrorCode(DisposableEmailDomains.ErrorCode);
        RuleFor(x => x.PreferredLanguage).Must(l => l is null || CustomerEmails.Languages.Contains(l));
        RuleFor(x => x.DisplayName).NotEmpty().MaximumLength(100)
            .Must(ContactRules.IsValidPersonName).WithErrorCode("Contact.InvalidName");
        RuleFor(x => x.ContactPhone).NotEmpty().MaximumLength(20)
            .Must(ContactRules.IsVietnamMobile).WithErrorCode("Contact.InvalidPhone");
        RuleFor(x => x.Password).NotEmpty().MaximumLength(PasswordPolicy.MaxLength);
        RuleFor(x => x.AcceptPrivacyPolicy).Equal(true).WithErrorCode(CustomerAuthErrors.ConsentRequired);
        RuleFor(x => x.CaptchaToken).MaximumLength(4096);
    }
}

public sealed class VerifyCustomerEmailValidator : AbstractValidator<VerifyCustomerEmailCommand>
{
    public VerifyCustomerEmailValidator()
    {
        RuleFor(x => x.Email).NotEmpty().MaximumLength(ContactRules.EmailMaxLength);
        RuleFor(x => x.Code).NotEmpty().Matches("^[0-9]{6}$");
    }
}

public sealed class CustomerLoginValidator : AbstractValidator<CustomerLoginCommand>
{
    public CustomerLoginValidator()
    {
        RuleFor(x => x.Email).NotEmpty().MaximumLength(ContactRules.EmailMaxLength);
        RuleFor(x => x.Password).NotEmpty().MaximumLength(PasswordPolicy.MaxLength);
    }
}

public sealed class ForgotCustomerPasswordValidator : AbstractValidator<ForgotCustomerPasswordCommand>
{
    public ForgotCustomerPasswordValidator()
    {
        RuleFor(x => x.Email).NotEmpty().MaximumLength(ContactRules.EmailMaxLength);
        RuleFor(x => x.CaptchaToken).MaximumLength(4096);
    }
}

public sealed class VerifyResetCodeValidator : AbstractValidator<VerifyResetCodeCommand>
{
    public VerifyResetCodeValidator()
    {
        RuleFor(x => x.Email).NotEmpty().MaximumLength(ContactRules.EmailMaxLength);
        RuleFor(x => x.Code).NotEmpty().Matches("^[0-9]{6}$");
    }
}

public sealed class ResetCustomerPasswordValidator : AbstractValidator<ResetCustomerPasswordCommand>
{
    public ResetCustomerPasswordValidator()
    {
        RuleFor(x => x.Email).NotEmpty().MaximumLength(ContactRules.EmailMaxLength);
        RuleFor(x => x.Code).NotEmpty().Matches("^[0-9]{6}$");
        RuleFor(x => x.NewPassword).NotEmpty().MaximumLength(PasswordPolicy.MaxLength);
    }
}

/// <summary>
/// Đăng ký bằng email (ADR-015). Luôn trả về cùng một kết quả dù email đã có tài khoản hay chưa (chống dò tài khoản,
/// SEC-14): email đã có tài khoản nhận thư báo thay vì mã OTP.
/// </summary>
public sealed class RegisterCustomerHandler(
    IDbContextFactory<SmartPsDbContext> dbFactory,
    ICaptchaVerifier captcha,
    IPasswordBreachChecker breachChecker,
    IEmailSender email,
    IRequestContext request,
    OtpService otp,
    IAuditService audit,
    TimeProvider clock)
{
    public async Task<Result> HandleAsync(RegisterCustomerCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!await captcha.VerifyAsync(command.CaptchaToken, request.ClientIp, ct))
        {
            return CustomerAccounts.CaptchaFailed();
        }

        var address = ContactRules.NormalizeEmail(command.Email);
        var normalizedPassword = CredentialNormalizer.NormalizePassword(command.Password);
        var policyError = PasswordPolicy.Check(normalizedPassword, PasswordPolicy.CustomerMinLength, address.Split('@')[0]);
        if (policyError is not null)
        {
            return PasswordError(policyError);
        }

        if (await breachChecker.IsBreachedAsync(normalizedPassword, ct))
        {
            return PasswordError("Password.Breached");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var account = await db.CustomerAccounts.FirstOrDefaultAsync(a => a.Email == address, ct);

        if (account is { Status: not CustomerAccountStatus.PendingVerification })
        {
            await email.SendAsync(CustomerEmails.AlreadyRegistered(address, command.PreferredLanguage), ct);
            return Result.Success();
        }

        // Tài khoản chưa xác minh được ghi đè (không để người khác "giữ chỗ" email của bạn)
        account ??= db.CustomerAccounts.Add(new CustomerAccount { Email = address, CreatedAt = now }).Entity;
        account.DisplayName = command.DisplayName.Trim();
        account.ContactPhone = ContactRules.NormalizePhone(command.ContactPhone);
        account.PasswordHash = BCrypt.Net.BCrypt.HashPassword(normalizedPassword, PasswordPolicy.BcryptWorkFactor);
        account.ConsentVersion = CustomerAccounts.CurrentConsentVersion;
        account.ConsentAt = now;
        account.PreferredLanguage = CustomerEmails.Normalize(command.PreferredLanguage);
        account.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        await otp.IssueAsync(address, VerificationPurpose.Register, code => CustomerEmails.RegisterCode(address, code, account.PreferredLanguage), ct);
        await CustomerAccounts.LogAsync(audit, account, AuditActions.CustomerRegistered);
        return Result.Success();
    }

    private static Error PasswordError(string code)
        => Error.Validation(code, "The password does not meet the password policy.", new Dictionary<string, string[]> { ["password"] = [code] });
}

/// <summary>Xác minh email bằng mã OTP → tài khoản hoạt động và đăng nhập luôn.</summary>
public sealed class VerifyCustomerEmailHandler(
    IDbContextFactory<SmartPsDbContext> dbFactory, OtpService otp, IAuditService audit, TimeProvider clock)
{
    public async Task<Result<CustomerSignInTicket>> HandleAsync(VerifyCustomerEmailCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        var address = ContactRules.NormalizeEmail(command.Email);
        if (!await otp.VerifyAsync(address, VerificationPurpose.Register, command.Code, ct))
        {
            return Error.Validation(CustomerAuthErrors.InvalidCode, "The verification code is not valid or has expired.");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var account = await db.CustomerAccounts.FirstOrDefaultAsync(a => a.Email == address, ct);
        if (account is null || account.Status is CustomerAccountStatus.Locked or CustomerAccountStatus.Disabled)
        {
            return Error.Validation(CustomerAuthErrors.InvalidCode, "The verification code is not valid or has expired.");
        }

        account.Status = CustomerAccountStatus.Active;
        account.EmailVerifiedAt ??= now;
        account.LastLoginAt = now;
        account.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await CustomerAccounts.LogAsync(audit, account, AuditActions.AuthLoginSuccess, new { Channel = "web", Method = "EmailVerification" });
        return CustomerAccounts.Ticket(account);
    }
}

/// <summary>Đăng nhập khách: cùng cơ chế chống dò và khoá tạm như nhân viên (SEC-12, SEC-13).</summary>
public sealed class CustomerLoginHandler(
    IDbContextFactory<SmartPsDbContext> dbFactory,
    ICaptchaVerifier captcha,
    IRequestContext request,
    IAuditService audit,
    TimeProvider clock)
{
    private static readonly Lazy<string> s_dummyHash =
        new(() => BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString("N"), PasswordPolicy.BcryptWorkFactor));

    public async Task<Result<CustomerSignInTicket>> HandleAsync(CustomerLoginCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        var address = ContactRules.NormalizeEmail(command.Email);
        var now = clock.GetUtcNow().UtcDateTime;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var account = await db.CustomerAccounts.FirstOrDefaultAsync(a => a.Email == address, ct);

        // Sau 3 lần sai liên tiếp phải qua captcha (SECURITY.md §4.6)
        if (account is { FailedLoginCount: >= 3 } && !await captcha.VerifyAsync(command.CaptchaToken, request.ClientIp, ct))
        {
            return CustomerAccounts.CaptchaFailed();
        }

        if (account is null)
        {
            BCrypt.Net.BCrypt.Verify(command.Password, s_dummyHash.Value);
            await CustomerAccounts.LogFailedAsync(audit, null, address, "UnknownAccount");
            return CustomerAccounts.InvalidCredentials();
        }

        if (CustomerAccounts.IsLockedOut(account, now))
        {
            await CustomerAccounts.LogFailedAsync(audit, account, address, "LockedOut");
            return CustomerAccounts.LockedOut();
        }

        if (!CredentialNormalizer.VerifyPassword(command.Password, account.PasswordHash, out var needsLegacyRehash))
        {
            var lockedNow = CustomerAccounts.RegisterFailure(account, now);
            await db.SaveChangesAsync(ct);
            await CustomerAccounts.LogFailedAsync(audit, account, address, "InvalidPassword");
            if (lockedNow)
            {
                await CustomerAccounts.LogAsync(audit, account, AuditActions.AuthLockedOut, new { Channel = "web", account.LockoutEndUtc });
            }

            return CustomerAccounts.InvalidCredentials();
        }

        if (account.Status != CustomerAccountStatus.Active)
        {
            await CustomerAccounts.LogFailedAsync(audit, account, address, account.Status.ToString());
            return CustomerAccounts.InvalidCredentials();
        }

        if (needsLegacyRehash)
        {
            account.PasswordHash = BCrypt.Net.BCrypt.HashPassword(
                CredentialNormalizer.NormalizePassword(command.Password), PasswordPolicy.BcryptWorkFactor);
        }

        CustomerAccounts.ResetFailures(account);
        account.LastLoginAt = now;
        await db.SaveChangesAsync(ct);
        await CustomerAccounts.LogAsync(audit, account, AuditActions.AuthLoginSuccess);
        return CustomerAccounts.Ticket(account);
    }
}

/// <summary>Quên mật khẩu: luôn trả về cùng kết quả; chỉ tài khoản đang hoạt động mới nhận mã.</summary>
public sealed class ForgotCustomerPasswordHandler(
    IDbContextFactory<SmartPsDbContext> dbFactory, ICaptchaVerifier captcha, IRequestContext request, OtpService otp)
{
    public async Task<Result> HandleAsync(ForgotCustomerPasswordCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!await captcha.VerifyAsync(command.CaptchaToken, request.ClientIp, ct))
        {
            return CustomerAccounts.CaptchaFailed();
        }

        var address = ContactRules.NormalizeEmail(command.Email);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var language = await db.CustomerAccounts
            .Where(a => a.Email == address && a.Status == CustomerAccountStatus.Active)
            .Select(a => a.PreferredLanguage)
            .FirstOrDefaultAsync(ct);
        if (language is not null)
        {
            await otp.IssueAsync(address, VerificationPurpose.ResetPassword, code => CustomerEmails.ResetCode(address, code, language), ct);
        }

        return Result.Success();
    }
}

/// <summary>
/// Bước 2 của quên mật khẩu: báo mã đúng hay sai (không tiêu thụ mã) trước khi cho nhập mật khẩu mới.
/// Email không có tài khoản cũng nhận "mã không hợp lệ" như mã sai (chống dò tài khoản).
/// </summary>
public sealed class VerifyResetCodeHandler(OtpService otp)
{
    public async Task<Result> HandleAsync(VerifyResetCodeCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        var address = ContactRules.NormalizeEmail(command.Email);
        return await otp.PeekAsync(address, VerificationPurpose.ResetPassword, command.Code, ct)
            ? Result.Success()
            : Error.Validation(CustomerAuthErrors.InvalidCode, "The verification code is not valid or has expired.");
    }
}

/// <summary>Đặt lại mật khẩu bằng mã OTP: đổi SecurityStamp (mọi phiên cũ bị huỷ) và báo qua email (SEC-15).</summary>
public sealed class ResetCustomerPasswordHandler(
    IDbContextFactory<SmartPsDbContext> dbFactory,
    IPasswordBreachChecker breachChecker,
    IEmailSender email,
    OtpService otp,
    IAuditService audit,
    TimeProvider clock)
{
    public async Task<Result> HandleAsync(ResetCustomerPasswordCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        var address = ContactRules.NormalizeEmail(command.Email);
        var normalizedNewPassword = CredentialNormalizer.NormalizePassword(command.NewPassword);
        var policyError = PasswordPolicy.Check(normalizedNewPassword, PasswordPolicy.CustomerMinLength, address.Split('@')[0]);
        if (policyError is not null)
        {
            return Error.Validation(policyError, "The password does not meet the password policy.");
        }

        if (await breachChecker.IsBreachedAsync(normalizedNewPassword, ct))
        {
            return Error.Validation("Password.Breached", "This password appears in known data breaches.");
        }

        if (!await otp.VerifyAsync(address, VerificationPurpose.ResetPassword, command.Code, ct))
        {
            return Error.Validation(CustomerAuthErrors.InvalidCode, "The verification code is not valid or has expired.");
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var account = await db.CustomerAccounts.FirstOrDefaultAsync(a => a.Email == address && a.Status == CustomerAccountStatus.Active, ct);
        if (account is null)
        {
            return Error.Validation(CustomerAuthErrors.InvalidCode, "The verification code is not valid or has expired.");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        account.PasswordHash = BCrypt.Net.BCrypt.HashPassword(normalizedNewPassword, PasswordPolicy.BcryptWorkFactor);
        account.SecurityStamp = Guid.NewGuid().ToString("N");
        CustomerAccounts.ResetFailures(account);
        account.UpdatedAt = now;
        PortalNotifications.Add(db, account.CustomerAccountId, NotificationType.PasswordChanged, now);
        await db.SaveChangesAsync(ct);
        await CustomerAccounts.LogAsync(audit, account, AuditActions.CustomerPasswordReset);
        await email.SendAsync(CustomerEmails.PasswordChanged(address, account.PreferredLanguage), ct);
        return Result.Success();
    }
}

/// <summary>Đổi mật khẩu khi đang đăng nhập: cần mật khẩu hiện tại; trả phiên mới (stamp mới) cho trình duyệt này.</summary>
public sealed class ChangeCustomerPasswordHandler(
    IDbContextFactory<SmartPsDbContext> dbFactory,
    IPasswordBreachChecker breachChecker,
    IEmailSender email,
    IAuditService audit,
    TimeProvider clock)
{
    public async Task<Result<CustomerSignInTicket>> HandleAsync(ChangeCustomerPasswordCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        var now = clock.GetUtcNow().UtcDateTime;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var account = await db.CustomerAccounts.FirstOrDefaultAsync(
            a => a.CustomerAccountId == command.AccountId && a.Status == CustomerAccountStatus.Active, ct);
        if (account is null)
        {
            return Error.Unauthorized("Auth.SessionExpired", "The session is no longer valid.");
        }

        if (CustomerAccounts.IsLockedOut(account, now))
        {
            return CustomerAccounts.LockedOut();
        }

        if (!CredentialNormalizer.VerifyPassword(command.CurrentPassword, account.PasswordHash, out _))
        {
            CustomerAccounts.RegisterFailure(account, now);
            await db.SaveChangesAsync(ct);
            return Error.Validation(CustomerAuthErrors.InvalidCredentials, "The current password is incorrect.",
                new Dictionary<string, string[]> { ["currentPassword"] = [CustomerAuthErrors.InvalidCredentials] });
        }

        var normalizedNewPassword = CredentialNormalizer.NormalizePassword(command.NewPassword);
        var policyError = PasswordPolicy.Check(normalizedNewPassword, PasswordPolicy.CustomerMinLength, account.Email.Split('@')[0])
            ?? (await breachChecker.IsBreachedAsync(normalizedNewPassword, ct) ? "Password.Breached" : null);
        if (policyError is not null)
        {
            return Error.Validation(policyError, "The new password does not meet the password policy.",
                new Dictionary<string, string[]> { ["newPassword"] = [policyError] });
        }

        account.PasswordHash = BCrypt.Net.BCrypt.HashPassword(normalizedNewPassword, PasswordPolicy.BcryptWorkFactor);
        account.SecurityStamp = Guid.NewGuid().ToString("N");
        CustomerAccounts.ResetFailures(account);
        account.UpdatedAt = now;
        PortalNotifications.Add(db, account.CustomerAccountId, NotificationType.PasswordChanged, now);
        await db.SaveChangesAsync(ct);
        await CustomerAccounts.LogAsync(audit, account, AuditActions.AuthPasswordChanged);
        await email.SendAsync(CustomerEmails.PasswordChanged(account.Email, account.PreferredLanguage), ct);
        return CustomerAccounts.Ticket(account);
    }
}

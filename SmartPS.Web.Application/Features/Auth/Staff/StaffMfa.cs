using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SmartPS.Constants;
using SmartPS.Data;
using SmartPS.Models.Auth;
using SmartPS.Services.Audit;
using SmartPS.Web.Application.Abstractions;
using SmartPS.Web.Application.Common.Results;
using SmartPS.Web.Application.Common.Security;

namespace SmartPS.Web.Application.Features.Auth.Staff;

public sealed record StaffMfaSetup(string Secret, string ProvisioningUri, string QrCodeDataUri);

public sealed record StaffMfaEnabled(StaffSignInTicket Ticket, IReadOnlyList<string> RecoveryCodes);

public sealed record EnableStaffMfaCommand(int UserId, string Code);

public sealed record VerifyStaffMfaCommand(int UserId, string? Code, string? RecoveryCode);

public sealed class EnableStaffMfaValidator : AbstractValidator<EnableStaffMfaCommand>
{
    public EnableStaffMfaValidator()
    {
        RuleFor(x => x.Code).NotEmpty().Matches("^[0-9]{6}$");
    }
}

public sealed class VerifyStaffMfaValidator : AbstractValidator<VerifyStaffMfaCommand>
{
    public VerifyStaffMfaValidator()
    {
        RuleFor(x => x).Must(x => string.IsNullOrWhiteSpace(x.Code) != string.IsNullOrWhiteSpace(x.RecoveryCode))
            .WithErrorCode("Auth.MfaCodeOrRecoveryCode")
            .WithMessage("Provide either an authenticator code or a recovery code.");
        RuleFor(x => x.Code).Matches("^[0-9]{6}$").When(x => !string.IsNullOrWhiteSpace(x.Code));
        RuleFor(x => x.RecoveryCode).MaximumLength(16).When(x => !string.IsNullOrWhiteSpace(x.RecoveryCode));
    }
}

/// <summary>Bước thiết lập: sinh secret TOTP mới (chưa kích hoạt) và mã QR để quét bằng ứng dụng Authenticator.</summary>
public sealed class BeginStaffMfaSetupHandler(
    IDbContextFactory<SmartPsDbContext> dbFactory,
    ITotpAuthenticator totp,
    ISecretProtector protector,
    IQrCodeRenderer qr,
    TimeProvider clock)
{
    private const string Issuer = "SmartPS";

    public async Task<Result<StaffMfaSetup>> HandleAsync(int userId, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var user = await StaffAccounts.FindByIdAsync(db, userId, ct);
        if (user is null || !StaffAccounts.HasWebAccess(user))
        {
            return StaffAccounts.SessionExpired();
        }

        if (user.Mfa?.EnabledAt is not null)
        {
            return Error.Conflict(StaffAuthErrors.MfaAlreadyEnabled, "Two-factor authentication is already enabled.");
        }

        var secret = totp.GenerateSecret();
        user.Mfa ??= new UserMfa { UserId = user.UserId };
        user.Mfa.SecretProtected = protector.Protect(secret);
        user.Mfa.LastUsedTimeStep = 0;
        user.Mfa.CreatedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);

        var uri = totp.BuildProvisioningUri(secret, $"{Issuer}:{user.Username}");
        return new StaffMfaSetup(secret, uri, qr.ToSvgDataUri(uri));
    }
}

/// <summary>Kích hoạt MFA bằng mã đầu tiên từ ứng dụng; trả mã khôi phục (hiển thị một lần) và hoàn tất đăng nhập.</summary>
public sealed class EnableStaffMfaHandler(
    IDbContextFactory<SmartPsDbContext> dbFactory,
    ITotpAuthenticator totp,
    ISecretProtector protector,
    IAuditService audit,
    TimeProvider clock)
{
    public async Task<Result<StaffMfaEnabled>> HandleAsync(EnableStaffMfaCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        var now = clock.GetUtcNow().UtcDateTime;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var user = await StaffAccounts.FindByIdAsync(db, command.UserId, ct);
        if (user is null || !StaffAccounts.HasWebAccess(user))
        {
            return StaffAccounts.SessionExpired();
        }

        if (StaffAccounts.IsLockedOut(user, now))
        {
            return StaffAccounts.LockedOut();
        }

        if (user.Mfa is null || string.IsNullOrEmpty(user.Mfa.SecretProtected))
        {
            return Error.Conflict(StaffAuthErrors.MfaNotStarted, "Start the two-factor setup first.");
        }

        if (user.Mfa.EnabledAt is not null)
        {
            return Error.Conflict(StaffAuthErrors.MfaAlreadyEnabled, "Two-factor authentication is already enabled.");
        }

        var secret = protector.Unprotect(user.Mfa.SecretProtected);
        if (secret is null || !totp.TryVerify(secret, command.Code, user.Mfa.LastUsedTimeStep, out var step))
        {
            return await RejectCodeAsync(db, audit, user, now, ct);
        }

        var recoveryCodes = RecoveryCodes.Generate();
        user.Mfa.EnabledAt = now;
        user.Mfa.LastUsedTimeStep = step;
        user.Mfa.RecoveryCodeHashes = RecoveryCodes.HashAll(recoveryCodes);
        await db.SaveChangesAsync(ct);
        await StaffAccounts.LogAsync(audit, user, AuditActions.AuthMfaEnabled);

        var ticket = await StaffAccounts.CompleteAsync(db, audit, user, now, "MfaSetup", ct);
        return new StaffMfaEnabled(ticket, recoveryCodes);
    }

    internal static async Task<Error> RejectCodeAsync(
        SmartPsDbContext db, IAuditService audit, User user, DateTime now, CancellationToken ct)
    {
        var lockedNow = StaffAccounts.RegisterFailure(user, now);
        await db.SaveChangesAsync(ct);
        await StaffAccounts.LogFailedAsync(audit, user, user.Username, "InvalidMfaCode");
        if (lockedNow)
        {
            await StaffAccounts.LogAsync(audit, user, AuditActions.AuthLockedOut, new { Channel = "web", user.LockoutEndUtc });
            return StaffAccounts.LockedOut();
        }

        return Error.Validation(StaffAuthErrors.InvalidCode, "The verification code is not valid.");
    }
}

/// <summary>Bước xác thực hai lớp khi đăng nhập: mã TOTP (chống dùng lại) hoặc một mã khôi phục.</summary>
public sealed class VerifyStaffMfaHandler(
    IDbContextFactory<SmartPsDbContext> dbFactory,
    ITotpAuthenticator totp,
    ISecretProtector protector,
    IAuditService audit,
    TimeProvider clock)
{
    public async Task<Result<StaffSignInTicket>> HandleAsync(VerifyStaffMfaCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        var now = clock.GetUtcNow().UtcDateTime;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var user = await StaffAccounts.FindByIdAsync(db, command.UserId, ct);
        if (user is null || !StaffAccounts.HasWebAccess(user) || user.Mfa?.EnabledAt is null)
        {
            return StaffAccounts.SessionExpired();
        }

        if (StaffAccounts.IsLockedOut(user, now))
        {
            return StaffAccounts.LockedOut();
        }

        if (!string.IsNullOrWhiteSpace(command.RecoveryCode))
        {
            var remaining = RecoveryCodes.TryConsume(user.Mfa.RecoveryCodeHashes, command.RecoveryCode);
            if (remaining is null)
            {
                return await EnableStaffMfaHandler.RejectCodeAsync(db, audit, user, now, ct);
            }

            user.Mfa.RecoveryCodeHashes = remaining;
            return await StaffAccounts.CompleteAsync(db, audit, user, now, "RecoveryCode", ct);
        }

        var secret = protector.Unprotect(user.Mfa.SecretProtected);
        if (secret is null || !totp.TryVerify(secret, command.Code!, user.Mfa.LastUsedTimeStep, out var step))
        {
            return await EnableStaffMfaHandler.RejectCodeAsync(db, audit, user, now, ct);
        }

        user.Mfa.LastUsedTimeStep = step;
        return await StaffAccounts.CompleteAsync(db, audit, user, now, "Totp", ct);
    }
}

public sealed record RescanStaffMfaCommand(int UserId, string RecoveryCode);

public sealed class RescanStaffMfaValidator : AbstractValidator<RescanStaffMfaCommand>
{
    public RescanStaffMfaValidator() => RuleFor(x => x.RecoveryCode).NotEmpty().MaximumLength(16);
}

/// <summary>
/// Mất điện thoại nhưng còn mã khôi phục: dùng 1 mã để huỷ liên kết ứng dụng cũ và quay lại bước quét QR mới
/// (kèm bộ mã khôi phục mới). Mọi phiên đăng nhập cũ của tài khoản bị huỷ.
/// </summary>
public sealed class RescanStaffMfaHandler(
    IDbContextFactory<SmartPsDbContext> dbFactory,
    IAuditService audit,
    TimeProvider clock)
{
    public async Task<Result<StaffSignInTicket>> HandleAsync(RescanStaffMfaCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        var now = clock.GetUtcNow().UtcDateTime;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var user = await StaffAccounts.FindByIdAsync(db, command.UserId, ct);
        if (user is null || !StaffAccounts.HasWebAccess(user) || user.Mfa?.EnabledAt is null)
        {
            return StaffAccounts.SessionExpired();
        }

        if (StaffAccounts.IsLockedOut(user, now))
        {
            return StaffAccounts.LockedOut();
        }

        if (RecoveryCodes.TryConsume(user.Mfa.RecoveryCodeHashes, command.RecoveryCode) is null)
        {
            return await EnableStaffMfaHandler.RejectCodeAsync(db, audit, user, now, ct);
        }

        db.UserMfa.Remove(user.Mfa);
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        StaffAccounts.ResetFailures(user);
        await db.SaveChangesAsync(ct);
        await StaffAccounts.LogAsync(audit, user, AuditActions.AuthMfaReset, new { Channel = "recovery-code" });
        return StaffAccounts.Ticket(user, StaffSignInStage.SetupMfa);
    }
}

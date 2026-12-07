using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SmartPS.Constants;
using SmartPS.Data;
using SmartPS.Services.Audit;
using SmartPS.Services.Security;
using SmartPS.Web.Application.Abstractions;
using SmartPS.Web.Application.Common.Results;
using SmartPS.Web.Application.Common.Security;

namespace SmartPS.Web.Application.Features.Auth.Staff;

/// <param name="UserId">Lấy từ phiên đăng nhập (claims), không bao giờ từ request.</param>
/// <param name="CurrentPassword">Mật khẩu hiện tại, luôn phải nhập lại.</param>
/// <param name="NewPassword">Mật khẩu mới theo <see cref="Common.Security.PasswordPolicy"/>.</param>
/// <param name="InSignInFlow">true khi đang ở bước bắt buộc đổi mật khẩu của luồng đăng nhập.</param>
public sealed record ChangeStaffPasswordCommand(int UserId, string CurrentPassword, string NewPassword, bool InSignInFlow);

public sealed class ChangeStaffPasswordValidator : AbstractValidator<ChangeStaffPasswordCommand>
{
    public ChangeStaffPasswordValidator()
    {
        RuleFor(x => x.CurrentPassword).NotEmpty().MaximumLength(PasswordPolicy.MaxLength);
        RuleFor(x => x.NewPassword).NotEmpty().MaximumLength(PasswordPolicy.MaxLength);
    }
}

/// <summary>
/// Đổi mật khẩu nhân viên trên web (SEC-11, SEC-15): kiểm tra mật khẩu hiện tại, chính sách độ dài, mật khẩu đã lộ;
/// đổi SecurityStamp để các phiên khác bị huỷ.
/// </summary>
public sealed class ChangeStaffPasswordHandler(
    IDbContextFactory<SmartPsDbContext> dbFactory,
    IAuditService audit,
    IPasswordBreachChecker breachChecker,
    TimeProvider clock)
{
    public async Task<Result<StaffSignInTicket>> HandleAsync(ChangeStaffPasswordCommand command, CancellationToken ct)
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

        if (!CredentialNormalizer.VerifyPassword(command.CurrentPassword, user.PasswordHash, out _))
        {
            var lockedNow = StaffAccounts.RegisterFailure(user, now);
            await db.SaveChangesAsync(ct);
            await StaffAccounts.LogFailedAsync(audit, user, user.Username, "InvalidCurrentPassword");
            if (lockedNow)
            {
                await StaffAccounts.LogAsync(audit, user, AuditActions.AuthLockedOut, new { Channel = "web", user.LockoutEndUtc });
            }

            return Error.Validation(StaffAuthErrors.InvalidCredentials, "The current password is incorrect.",
                Field(nameof(command.CurrentPassword), StaffAuthErrors.InvalidCredentials));
        }

        var normalizedNewPassword = CredentialNormalizer.NormalizePassword(command.NewPassword);
        var policyError = PasswordPolicy.Check(normalizedNewPassword, PasswordPolicy.StaffMinLength, user.Username);
        if (policyError is not null)
        {
            return Error.Validation(policyError, "The new password does not meet the password policy.",
                Field(nameof(command.NewPassword), policyError));
        }

        if (CredentialNormalizer.VerifyPassword(normalizedNewPassword, user.PasswordHash, out _))
        {
            return Error.Validation(StaffAuthErrors.PasswordReused, "The new password must differ from the current one.",
                Field(nameof(command.NewPassword), StaffAuthErrors.PasswordReused));
        }

        if (await breachChecker.IsBreachedAsync(normalizedNewPassword, ct))
        {
            return Error.Validation(StaffAuthErrors.PasswordBreached, "This password appears in known data breaches.",
                Field(nameof(command.NewPassword), StaffAuthErrors.PasswordBreached));
        }

        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(normalizedNewPassword, PasswordPolicy.BcryptWorkFactor);
        user.PasswordChangedAt = now;
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        StaffAccounts.ResetFailures(user);
        await db.SaveChangesAsync(ct);
        await StaffAccounts.LogAsync(audit, user, AuditActions.AuthPasswordChanged);

        var next = command.InSignInFlow ? StaffAccounts.NextStageAfterPasswordChange(user) : (StaffSignInStage?)null;
        return StaffAccounts.Ticket(user, next);
    }

    private static Dictionary<string, string[]> Field(string name, string code) => new() { [name] = [code] };
}

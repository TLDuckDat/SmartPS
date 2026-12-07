using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SmartPS.Constants;
using SmartPS.Data;
using SmartPS.Services.Audit;
using SmartPS.Services.Security;
using SmartPS.Web.Application.Common.Results;
using SmartPS.Web.Application.Common.Security;

namespace SmartPS.Web.Application.Features.Auth.Staff;

public sealed record StaffLoginCommand(string Username, string Password);

public sealed class StaffLoginValidator : AbstractValidator<StaffLoginCommand>
{
    public StaffLoginValidator()
    {
        RuleFor(x => x.Username).NotEmpty().MaximumLength(50);
        RuleFor(x => x.Password).NotEmpty().MaximumLength(PasswordPolicy.MaxLength);
    }
}

/// <summary>
/// Bước 1 đăng nhập nhân viên: kiểm tra mật khẩu, khoá tạm khi sai nhiều lần, chỉ cho tài khoản có quyền
/// <c>Web.AdminPortal</c>. Luôn trả về bước tiếp theo (đổi mật khẩu / xác thực hai lớp) vì MFA là bắt buộc.
/// </summary>
public sealed class StaffLoginHandler(
    IDbContextFactory<SmartPsDbContext> dbFactory,
    IAuditService audit,
    TimeProvider clock)
{
    public async Task<Result<StaffSignInTicket>> HandleAsync(StaffLoginCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        var now = clock.GetUtcNow().UtcDateTime;
        var username = CredentialNormalizer.NormalizeUsername(command.Username);
        var normalizedPassword = CredentialNormalizer.NormalizePassword(command.Password);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var user = await StaffAccounts.FindByUsernameAsync(db, username, ct);

        if (user is null)
        {
            StaffAccounts.BurnPasswordCheck(normalizedPassword);
            await StaffAccounts.LogFailedAsync(audit, null, username, "UnknownUser");
            return StaffAccounts.InvalidCredentials();
        }

        if (StaffAccounts.IsLockedOut(user, now))
        {
            await StaffAccounts.LogFailedAsync(audit, user, username, "LockedOut");
            return StaffAccounts.LockedOut();
        }

        if (!CredentialNormalizer.VerifyPassword(command.Password, user.PasswordHash, out var needsLegacyRehash))
        {
            var lockedNow = StaffAccounts.RegisterFailure(user, now);
            await db.SaveChangesAsync(ct);
            await StaffAccounts.LogFailedAsync(audit, user, username, "InvalidPassword");
            if (lockedNow)
            {
                await StaffAccounts.LogAsync(audit, user, AuditActions.AuthLockedOut, new { Channel = "web", user.LockoutEndUtc });
            }

            return StaffAccounts.InvalidCredentials();
        }

        if (!user.IsActive)
        {
            await StaffAccounts.LogFailedAsync(audit, user, username, "Inactive");
            return StaffAccounts.InvalidCredentials();
        }

        if (!StaffAccounts.HasWebAccess(user))
        {
            await StaffAccounts.LogFailedAsync(audit, user, username, "NoWebAccess");
            return Error.Forbidden(StaffAuthErrors.NoWebAccess, "This account is not allowed to use the web admin portal.");
        }

        // Mật khẩu đúng: xoá đếm sai; chuẩn hoá hash cũ về chữ thường hoặc nâng work factor
        StaffAccounts.ResetFailures(user);
        if (needsLegacyRehash || BCrypt.Net.BCrypt.PasswordNeedsRehash(user.PasswordHash, PasswordPolicy.BcryptWorkFactor))
        {
            user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(normalizedPassword, PasswordPolicy.BcryptWorkFactor);
        }

        await db.SaveChangesAsync(ct);
        return StaffAccounts.Ticket(user, StaffAccounts.NextStageAfterPassword(user));
    }
}

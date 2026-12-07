using System.Globalization;
using System.Text.RegularExpressions;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SmartPS.Constants;
using SmartPS.Data;
using SmartPS.DTOs.Auth;
using SmartPS.Models.Audit;
using SmartPS.Services.Audit;
using SmartPS.Services.Auth;
using SmartPS.Services.Authorization;
using SmartPS.Services.RolePermissions;
using SmartPS.Services.Security;
using SmartPS.Web.Application.Abstractions;
using SmartPS.Web.Application.Common.Results;
using SmartPS.Web.Application.Common.Security;

namespace SmartPS.Web.Application.Features.Admin.Staff;

public sealed record StaffUserItem(
    int UserId, string Username, string FullName, int RoleId, string RoleName, bool IsActive, bool MfaEnabled,
    DateTime? LockedUntil, DateTime? LastWebLoginAt, bool MustChangePassword);

public sealed record CreateStaffCommand(string Username, string FullName, int RoleId, string Password);

public sealed record UpdateStaffCommand(string FullName, int RoleId, bool IsActive);

public sealed record ResetStaffPasswordCommand(string NewPassword);

/// <summary>Admin xác nhận lại bằng mật khẩu + mã TOTP của chính mình trước thao tác nhạy cảm (PLAN 5.6).</summary>
public sealed record ReauthenticateCommand(string Password, string Code);

public sealed record SaveRoleGrantsCommand(IReadOnlyDictionary<int, IReadOnlyList<string>> GrantsByRoleId);

public sealed class CreateStaffValidator : AbstractValidator<CreateStaffCommand>
{
    public CreateStaffValidator()
    {
        RuleFor(x => x.Username)
            .Must(u => !string.IsNullOrEmpty(CredentialNormalizer.NormalizeUsername(u)))
            .Must(u => CredentialNormalizer.NormalizeUsername(u).Length <= 50)
            .Must(u => Regex.IsMatch(CredentialNormalizer.NormalizeUsername(u), "^[a-z0-9._-]+$"));
        RuleFor(x => x.FullName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.RoleId).GreaterThan(0);
        RuleFor(x => x.Password).NotEmpty().MaximumLength(PasswordPolicy.MaxLength);
    }
}

public sealed class UpdateStaffValidator : AbstractValidator<UpdateStaffCommand>
{
    public UpdateStaffValidator()
    {
        RuleFor(x => x.FullName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.RoleId).GreaterThan(0);
    }
}

public sealed class ResetStaffPasswordValidator : AbstractValidator<ResetStaffPasswordCommand>
{
    public ResetStaffPasswordValidator() => RuleFor(x => x.NewPassword).NotEmpty().MaximumLength(PasswordPolicy.MaxLength);
}

public sealed class ReauthenticateValidator : AbstractValidator<ReauthenticateCommand>
{
    public ReauthenticateValidator()
    {
        RuleFor(x => x.Password).NotEmpty().MaximumLength(PasswordPolicy.MaxLength);
        RuleFor(x => x.Code).NotEmpty().Matches("^[0-9]{6}$");
    }
}

public sealed class SaveRoleGrantsValidator : AbstractValidator<SaveRoleGrantsCommand>
{
    public SaveRoleGrantsValidator()
    {
        RuleFor(x => x.GrantsByRoleId).NotNull().Must(g => g.Count <= 50);
        RuleForEach(x => x.GrantsByRoleId).Must(kv => kv.Value.Count <= 200 && kv.Value.All(Permissions.GetAll().Contains));
    }
}

/// <summary>
/// Quản lý nhân viên, vai trò và MFA trên web (PLAN 5.4–5.6). Tạo/sửa/xoá đi qua <see cref="IAuthService"/> của desktop
/// (kiểm quyền, quy tắc "Admin cuối cùng" SEC-24, nhật ký) và thêm chính sách mật khẩu web (dài, không nằm trong danh sách lộ).
/// </summary>
public sealed class StaffAdministration(
    IDbContextFactory<SmartPsDbContext> dbFactory,
    IAuthService auth,
    IRolePermissionService roles,
    IAuthorizationGuard guard,
    ICurrentUserContext currentUser,
    IPasswordBreachChecker breachChecker,
    ITotpAuthenticator totp,
    ISecretProtector protector,
    IAuditService audit,
    TimeProvider clock)
{
    public async Task<IReadOnlyList<StaffUserItem>> ListAsync(CancellationToken ct)
    {
        await guard.DemandAsync(Permissions.UserView, "User", cancellationToken: ct);
        var now = clock.GetUtcNow().UtcDateTime;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Users.AsNoTracking()
            .OrderBy(u => u.Username)
            .Select(u => new StaffUserItem(u.UserId, u.Username, u.FullName, u.RoleId, u.Role!.RoleName, u.IsActive,
                u.Mfa != null && u.Mfa.EnabledAt != null,
                u.LockoutEndUtc > now ? u.LockoutEndUtc : null, u.LastWebLoginAt, u.PasswordChangedAt == null))
            .ToListAsync(ct);
    }

    public Task<RolePermissionMatrix> GetRoleMatrixAsync(CancellationToken ct) => roles.GetMatrixAsync(ct);

    public async Task<Result> CreateAsync(CreateStaffCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        var username = CredentialNormalizer.NormalizeUsername(command.Username);
        var password = CredentialNormalizer.NormalizePassword(command.Password);
        if (await CheckPasswordAsync(password, username, "password", ct) is { } weak)
        {
            return weak;
        }

        return await GuardedAsync(() => auth.RegisterAsync(new RegisterRequest
        {
            Username = username, FullName = command.FullName.Trim(), RoleId = command.RoleId, Password = password,
        }));
    }

    public async Task<Result> UpdateAsync(int userId, UpdateStaffCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        return await GuardedAsync(() => auth.UpdateUserAsync(new UpdateUserRequest
        {
            UserId = userId, FullName = command.FullName.Trim(), RoleId = command.RoleId, IsActive = command.IsActive,
        }));
    }

    /// <summary>Đặt mật khẩu tạm; người dùng phải tự đổi ở lần đăng nhập web kế tiếp và mọi phiên cũ bị huỷ.</summary>
    public async Task<Result> ResetPasswordAsync(int userId, ResetStaffPasswordCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.UserId == userId, ct);
        if (user is null)
        {
            return Error.NotFound("Operation.NotFound", "The user does not exist.");
        }

        var newPassword = CredentialNormalizer.NormalizePassword(command.NewPassword);
        if (await CheckPasswordAsync(newPassword, user.Username, "newPassword", ct) is { } weak)
        {
            return weak;
        }

        return await GuardedAsync(() => auth.UpdateUserAsync(new UpdateUserRequest
        {
            UserId = userId, FullName = user.FullName, PhoneNumber = user.PhoneNumber, Email = user.Email,
            RoleId = user.RoleId, IsActive = user.IsActive, NewPassword = newPassword,
        }));
    }

    public Task<Result> DeleteAsync(int userId) => GuardedAsync(() => auth.DeleteUserAsync(userId));

    /// <summary>Gỡ khoá tạm do nhập sai mật khẩu nhiều lần.</summary>
    public async Task<Result> UnlockAsync(int userId, CancellationToken ct)
    {
        await guard.DemandAsync(Permissions.UserEdit, "User", userId.ToString(CultureInfo.InvariantCulture), ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var user = await db.Users.FirstOrDefaultAsync(u => u.UserId == userId, ct);
        if (user is null)
        {
            return Error.NotFound("Operation.NotFound", "The user does not exist.");
        }

        user.FailedLoginCount = 0;
        user.LockoutEndUtc = null;
        user.LockoutLevel = 0;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditActions.UserUnlocked, AuditOutcome.Success, "User", userId.ToString(CultureInfo.InvariantCulture)), ct);
        return Result.Success();
    }

    public async Task<Result> SaveRoleGrantsAsync(SaveRoleGrantsCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        try
        {
            await roles.SaveAsync(command.GrantsByRoleId.ToDictionary(kv => kv.Key, kv => (IReadOnlyCollection<string>)kv.Value), ct);
            return Result.Success();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return Rejected(ex.Message);
        }
    }

    /// <summary>
    /// Đặt lại MFA cho nhân viên mất điện thoại (PLAN 5.6): chỉ Admin, phải nhập lại mật khẩu + mã TOTP của chính mình.
    /// Người được đặt lại phải thiết lập MFA lại ở lần đăng nhập kế tiếp; mọi phiên cũ của họ bị huỷ.
    /// </summary>
    public async Task<Result> ResetMfaAsync(int userId, ReauthenticateCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!currentUser.IsSystemAdmin)
        {
            await guard.DenyAsync([SystemRoles.Admin], "AdminOnly", "User", userId.ToString(CultureInfo.InvariantCulture), ct);
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (await ReauthenticateAsync(db, command, ct) is { } failed)
        {
            return failed;
        }

        var target = await db.Users.Include(u => u.Mfa).FirstOrDefaultAsync(u => u.UserId == userId, ct);
        if (target is null)
        {
            return Error.NotFound("Operation.NotFound", "The user does not exist.");
        }

        if (target.Mfa is not null)
        {
            db.UserMfa.Remove(target.Mfa);
        }

        target.SecurityStamp = Guid.NewGuid().ToString("N");
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditActions.AuthMfaReset, AuditOutcome.Success, "User", userId.ToString(CultureInfo.InvariantCulture)), ct);
        return Result.Success();
    }

    /// <summary>Nhân viên tự tạo lại 10 mã khôi phục (mã cũ hết hiệu lực) sau khi xác nhận mật khẩu + TOTP.</summary>
    public async Task<Result<IReadOnlyList<string>>> RegenerateRecoveryCodesAsync(ReauthenticateCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (await ReauthenticateAsync(db, command, ct) is { } failed)
        {
            return failed;
        }

        var me = await db.Users.Include(u => u.Mfa).FirstAsync(u => u.UserId == currentUser.User!.UserId, ct);
        var codes = RecoveryCodes.Generate();
        me.Mfa!.RecoveryCodeHashes = RecoveryCodes.HashAll(codes);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditActions.AuthRecoveryCodesRegenerated, AuditOutcome.Success, "User",
            me.UserId.ToString(CultureInfo.InvariantCulture)), ct);
        return Result.Success<IReadOnlyList<string>>(codes);
    }

    private async Task<Error?> ReauthenticateAsync(SmartPsDbContext db, ReauthenticateCommand command, CancellationToken ct)
    {
        var me = await db.Users.Include(u => u.Mfa).FirstOrDefaultAsync(u => u.UserId == currentUser.User!.UserId, ct);
        var secret = me?.Mfa is { EnabledAt: not null } mfa ? protector.Unprotect(mfa.SecretProtected) : null;
        if (me is null || secret is null || !CredentialNormalizer.VerifyPassword(command.Password, me.PasswordHash, out var needsLegacyRehash)
            || !totp.TryVerify(secret, command.Code, me.Mfa!.LastUsedTimeStep, out var step))
        {
            await audit.LogAsync(new AuditEntry(AuditActions.AuthLoginFailed, AuditOutcome.Failed, "User",
                me?.UserId.ToString(CultureInfo.InvariantCulture), new { Reason = "ReauthenticationFailed" }), ct);
            return Error.Validation("Auth.ReauthenticationFailed", "The password or authenticator code is incorrect.");
        }

        if (needsLegacyRehash)
        {
            me.PasswordHash = BCrypt.Net.BCrypt.HashPassword(
                CredentialNormalizer.NormalizePassword(command.Password), PasswordPolicy.BcryptWorkFactor);
        }

        me.Mfa.LastUsedTimeStep = step;
        await db.SaveChangesAsync(ct);
        return null;
    }

    private async Task<Error?> CheckPasswordAsync(string password, string username, string field, CancellationToken ct)
    {
        var normalized = CredentialNormalizer.NormalizePassword(password);
        var code = PasswordPolicy.Check(normalized, PasswordPolicy.StaffMinLength, username)
            ?? (await breachChecker.IsBreachedAsync(normalized, ct) ? "Password.Breached" : null);
        return code is null
            ? null
            : Error.Validation(code, "The password does not meet the password policy.", new Dictionary<string, string[]> { [field] = [code] });
    }

    /// <summary>IAuthService của desktop báo lỗi nghiệp vụ bằng ngoại lệ (thông điệp đã bản địa hoá) – đổi sang Result.</summary>
    private static async Task<Result> GuardedAsync(Func<Task<bool>> action)
    {
        try
        {
            return await action() ? Result.Success() : Rejected(null);
        }
        catch (KeyNotFoundException ex)
        {
            return Error.NotFound("Operation.NotFound", "The record does not exist.") with { Detail = ex.Message };
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return Rejected(ex.Message);
        }
    }

    private static Error Rejected(string? detail)
        => Error.Validation("Operation.Rejected", "The request was rejected by a business rule.") with { Detail = detail };
}

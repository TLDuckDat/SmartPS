using Microsoft.EntityFrameworkCore;
using SmartPS.Constants;
using SmartPS.Data;
using SmartPS.Models.Auth;
using SmartPS.Services.Audit;
using SmartPS.Services.Authorization;
using SmartPS.Web.Application.Common.Results;

namespace SmartPS.Web.Application.Features.Auth.Staff;

/// <summary>Thông tin phiên của nhân viên trả cho frontend (không chứa dữ liệu nhạy cảm).</summary>
public sealed record StaffProfile(
    int UserId,
    string Username,
    string FullName,
    string RoleName,
    bool IsSystemAdmin,
    IReadOnlyList<string> Permissions);

/// <summary>Trạng thái hiện tại của một tài khoản dùng để kiểm tra lại phiên đăng nhập (SEC-04).</summary>
public sealed record StaffSessionState(User User, bool HasWebAccess);

/// <summary>Đọc tài khoản đang đăng nhập: cho kiểm tra phiên, nạp quyền mỗi request và trả hồ sơ.</summary>
public sealed class StaffSessionReader(IDbContextFactory<SmartPsDbContext> dbFactory)
{
    /// <summary>Tài khoản kèm vai trò, quyền (không theo dõi thay đổi); null khi không còn tồn tại.</summary>
    public async Task<StaffSessionState?> LoadAsync(int userId, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var user = await db.Users.AsNoTracking()
            .Include(u => u.Role)
                .ThenInclude(r => r.RolePermissions)
                    .ThenInclude(rp => rp.Permission)
            .AsSplitQuery()
            .FirstOrDefaultAsync(u => u.UserId == userId, ct);

        return user is null ? null : new StaffSessionState(user, StaffAccounts.HasWebAccess(user));
    }

    public static StaffProfile ToProfile(User user)
    {
        ArgumentNullException.ThrowIfNull(user);
        var isAdmin = SystemRoles.IsSystemAdmin(user.Role?.RoleName);
        var permissions = isAdmin
            ? Permissions.GetAll()
            : user.Role?.RolePermissions.Select(rp => rp.Permission.PermissionName).Order(StringComparer.Ordinal).ToList()
              ?? [];

        return new StaffProfile(user.UserId, user.Username, user.FullName, user.Role?.RoleName ?? string.Empty, isAdmin, permissions);
    }
}

/// <summary>Ghi AUTH_LOGOUT khi nhân viên đăng xuất khỏi web.</summary>
public sealed class StaffLogoutHandler(IDbContextFactory<SmartPsDbContext> dbFactory, IAuditService audit)
{
    public async Task<Result> HandleAsync(int userId, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var user = await db.Users.AsNoTracking().Include(u => u.Role).FirstOrDefaultAsync(u => u.UserId == userId, ct);
        if (user is not null)
        {
            await StaffAccounts.LogAsync(audit, user, AuditActions.AuthLogout);
        }

        return Result.Success();
    }
}

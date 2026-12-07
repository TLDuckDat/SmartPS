using System.Globalization;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using SmartPS.Constants;
using SmartPS.Data;
using SmartPS.Models.Audit;
using SmartPS.Models.Auth;
using SmartPS.Services.Audit;
using SmartPS.Services.Security;
using SmartPS.Web.Application.Common.Security;

namespace SmartPS.Web.Application.Features.Admin.Staff;

/// <summary>
/// Tạo nhân viên từ dòng lệnh trên máy chủ (<c>SmartPS.Web.Api --create-staff &lt;tên&gt; &lt;vai trò&gt;</c>) – dùng khi chưa có
/// Admin nào đăng nhập web được (triển khai lần đầu) hoặc cho E2E. Mật khẩu tạm ngẫu nhiên chỉ in ra một lần; người dùng
/// phải đổi mật khẩu và bật MFA ở lần đăng nhập web đầu tiên.
/// </summary>
public static class StaffBootstrap
{
    private const string Alphabet = "abcdefghijkmnpqrstuvwxyz23456789";

    public static async Task<string> CreateAsync(SmartPsDbContext db, IAuditService audit, string username, string roleName, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(audit);
        var name = CredentialNormalizer.NormalizeUsername(username);
        if (name.Length is < 3 or > 50 || !name.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '.' or '_' or '-'))
        {
            throw new ArgumentException("Username must be 3–50 characters: letters, digits, '.', '_' or '-'.", nameof(username));
        }

        var role = await db.Roles.FirstOrDefaultAsync(r => r.RoleName == roleName, ct)
            ?? throw new ArgumentException($"Role '{roleName}' does not exist.", nameof(roleName));
        if (await db.Users.AnyAsync(
            u => EF.Functions.Collate(u.Username, SmartPsDbContext.CaseInsensitiveCollation) == name, ct))
        {
            throw new InvalidOperationException($"User '{name}' already exists.");
        }

        var password = RandomNumberGenerator.GetString(Alphabet, 24);
        var user = new User
        {
            Username = name,
            FullName = name,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(password, PasswordPolicy.BcryptWorkFactor),
            RoleId = role.RoleId,
            IsActive = true,
            PasswordChangedAt = null,
        };
        db.Users.Add(user);
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(AuditActions.UserCreate, AuditOutcome.Success, "User",
            user.UserId.ToString(CultureInfo.InvariantCulture), new { Username = name, Role = role.RoleName, Channel = "cli" },
            new AuditActor(null, "system", "System")), ct);
        return password;
    }
}

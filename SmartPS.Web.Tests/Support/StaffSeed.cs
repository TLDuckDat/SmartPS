using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OtpNet;
using SmartPS.Models.Auth;
using SmartPS.Web.Application.Abstractions;
using SmartPS.Web.Application.Common.Security;

namespace SmartPS.Web.Tests.Support;

/// <summary>Tạo tài khoản nhân viên trực tiếp trong DB test.</summary>
public static class StaffSeed
{
    public const string Password = "Correct#Horse-Battery9";

    public sealed record SeededStaff(int UserId, string Username, string? MfaSecret, IReadOnlyList<string> RecoveryCodes);

    /// <param name="passwordChanged">false: mật khẩu do quản trị đặt → buộc đổi ở lần đăng nhập web đầu.</param>
    /// <param name="withMfa">true: đã bật xác thực hai lớp với secret trả về trong kết quả.</param>
    public static async Task<SeededStaff> CreateAsync(
        WebAppFactory factory, string roleName, bool passwordChanged = true, bool withMfa = false, bool isActive = true)
    {
        await using var db = factory.CreateDbContext();
        var role = await db.Roles.SingleAsync(r => r.RoleName == roleName);
        var username = $"{roleName.ToLowerInvariant()}_{Guid.NewGuid():N}"[..20];

        var user = new User
        {
            Username = username,
            FullName = $"Test {roleName}",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(Password, 4),
            RoleId = role.RoleId,
            IsActive = isActive,
            PasswordChangedAt = passwordChanged ? DateTime.UtcNow.AddDays(-1) : null,
        };

        string? secret = null;
        IReadOnlyList<string> recoveryCodes = [];
        if (withMfa)
        {
            secret = Base32Encoding.ToString(KeyGeneration.GenerateRandomKey(20));
            recoveryCodes = RecoveryCodes.Generate();
            var protector = factory.Services.GetRequiredService<ISecretProtector>();
            user.Mfa = new UserMfa
            {
                SecretProtected = protector.Protect(secret),
                EnabledAt = DateTime.UtcNow.AddDays(-1),
                RecoveryCodeHashes = RecoveryCodes.HashAll(recoveryCodes),
            };
        }

        db.Users.Add(user);
        await db.SaveChangesAsync();
        return new SeededStaff(user.UserId, username, secret, recoveryCodes);
    }

    public static string CurrentCode(string secret) => new Totp(Base32Encoding.ToBytes(secret)).ComputeTotp(DateTime.UtcNow);
}

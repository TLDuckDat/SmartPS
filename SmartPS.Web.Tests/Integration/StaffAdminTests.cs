using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using OtpNet;
using SmartPS.Constants;
using SmartPS.Web.Tests.Support;

namespace SmartPS.Web.Tests.Integration;

/// <summary>Quản lý nhân viên, vai trò, MFA trên web (PLAN 5.4–5.6, 5.9; SEC-23, SEC-24).</summary>
[Trait("Category", "Integration")]
public sealed class StaffAdminTests(WebAppFactory factory) : IClassFixture<WebAppFactory>
{
    private void ClearSessionCache() => ((MemoryCache)factory.Services.GetRequiredService<IMemoryCache>()).Clear();

    /// <summary>Mã TOTP của bước kế tiếp: bước hiện tại đã dùng khi đăng nhập nên bị chống dùng lại.</summary>
    private static string NextCode(string secret) => new Totp(Base32Encoding.ToBytes(secret)).ComputeTotp(DateTime.UtcNow.AddSeconds(30));

    private async Task<int> RoleIdAsync(string name)
    {
        await using var db = factory.CreateDbContext();
        return await db.Roles.Where(r => r.RoleName == name).Select(r => r.RoleId).SingleAsync();
    }

    [Fact]
    public async Task Admin_creates_staff_with_a_strong_password_that_must_be_changed_on_first_web_login()
    {
        using var admin = await AdminSession.SignInAsync(factory, "Admin");
        var username = $"op{Random.Shared.Next(100000, 999999)}";
        var roleId = await RoleIdAsync("Operator");

        using (var weak = await admin.PostAsync("/api/v1/admin/users", new { Username = username, FullName = "Nhân viên mới", RoleId = roleId, Password = "short" }))
        {
            (await weak.ProblemCodeAsync()).ShouldBe("Password.TooShort");
        }

        (await admin.PostAsync("/api/v1/admin/users", new { Username = username, FullName = "Nhân viên mới", RoleId = roleId, Password = "Mot-Mat-Khau-Rat-Dai-2026" }))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var users = await (await admin.GetAsync("/api/v1/admin/users")).JsonAsync();
        var created = users.EnumerateArray().Single(u => u.GetProperty("username").GetString() == username);
        created.GetProperty("mustChangePassword").GetBoolean().ShouldBeTrue();
        created.GetProperty("mfaEnabled").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task Locking_or_resetting_a_password_ends_that_persons_web_sessions()
    {
        var target = await StaffSeed.CreateAsync(factory, "Manager", withMfa: true);
        using var targetSession = await AdminSession.SignInAsync(factory, target);
        using var admin = await AdminSession.SignInAsync(factory, "Admin");

        (await admin.PostAsync($"/api/v1/admin/users/{target.UserId}/reset-password", new { NewPassword = "Mat-Khau-Tam-Thoi-2026" }))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);
        ClearSessionCache();
        (await targetSession.GetAsync("/api/v1/admin/me")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        await using (var db = factory.CreateDbContext())
        {
            (await db.Users.SingleAsync(u => u.UserId == target.UserId)).PasswordChangedAt.ShouldBeNull();
        }

        (await admin.SendJsonAsync(HttpMethod.Put, $"/api/v1/admin/users/{target.UserId}",
            new { FullName = "Đã nghỉ", RoleId = await RoleIdAsync("Manager"), IsActive = false })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Business_rules_and_permissions_of_the_desktop_apply()
    {
        var adminStaff = await StaffSeed.CreateAsync(factory, "Admin", withMfa: true);
        using var admin = await AdminSession.SignInAsync(factory, adminStaff);
        using (var self = await admin.SendJsonAsync(HttpMethod.Put, $"/api/v1/admin/users/{adminStaff.UserId}",
                   new { FullName = "Tự khoá", RoleId = await RoleIdAsync("Admin"), IsActive = false }))
        {
            var problem = await self.JsonAsync();
            problem.GetProperty("code").GetString().ShouldBe("Operation.Rejected");
            problem.GetProperty("detail").GetString().ShouldNotBeNullOrWhiteSpace();
        }

        using var manager = await AdminSession.SignInAsync(factory, "Manager");
        (await manager.PostAsync("/api/v1/admin/users", new { Username = "x1", FullName = "X", RoleId = 1, Password = "Mot-Mat-Khau-Rat-Dai-2026" }))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Changing_a_roles_permissions_signs_its_members_out()
    {
        var member = await AdminSession.CreateStaffWithPermissionsAsync(factory, Permissions.ParkingView);
        using var memberSession = await AdminSession.SignInAsync(factory, member);
        (await memberSession.GetAsync("/api/v1/admin/dashboard")).StatusCode.ShouldBe(HttpStatusCode.OK);

        int roleId;
        await using (var db = factory.CreateDbContext())
        {
            roleId = await db.Users.Where(u => u.UserId == member.UserId).Select(u => u.RoleId).SingleAsync();
        }

        using var admin = await AdminSession.SignInAsync(factory, "Admin");
        var matrix = await (await admin.GetAsync("/api/v1/admin/roles/matrix")).JsonAsync();
        matrix.GetProperty("roles").GetArrayLength().ShouldBeGreaterThan(3);

        using (var save = await admin.SendJsonAsync(HttpMethod.Put, "/api/v1/admin/roles/matrix",
                   new { GrantsByRoleId = new Dictionary<string, string[]> { [roleId.ToString(System.Globalization.CultureInfo.InvariantCulture)] = [Permissions.WebAdminPortal] } }))
        {
            save.StatusCode.ShouldBe(HttpStatusCode.NoContent, await save.Content.ReadAsStringAsync());
        }

        ClearSessionCache();
        (await memberSession.GetAsync("/api/v1/admin/dashboard")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Only_an_admin_who_reauthenticates_can_reset_someone_elses_mfa()
    {
        var target = await StaffSeed.CreateAsync(factory, "Manager", withMfa: true);
        var adminStaff = await StaffSeed.CreateAsync(factory, "Admin", withMfa: true);
        using var admin = await AdminSession.SignInAsync(factory, adminStaff);

        using (var wrong = await admin.PostAsync($"/api/v1/admin/users/{target.UserId}/reset-mfa", new { Password = "sai-mat-khau-1234", Code = NextCode(adminStaff.MfaSecret!) }))
        {
            (await wrong.ProblemCodeAsync()).ShouldBe("Auth.ReauthenticationFailed");
        }

        (await admin.PostAsync($"/api/v1/admin/users/{target.UserId}/reset-mfa", new { StaffSeed.Password, Code = NextCode(adminStaff.MfaSecret!) }))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);

        await using var db = factory.CreateDbContext();
        (await db.UserMfa.AnyAsync(m => m.UserId == target.UserId)).ShouldBeFalse();
        (await db.AuditLogs.AnyAsync(a => a.Action == AuditActions.AuthMfaReset)).ShouldBeTrue();

        var managerStaff = await StaffSeed.CreateAsync(factory, "Manager", withMfa: true);
        using var manager = await AdminSession.SignInAsync(factory, managerStaff);
        (await manager.PostAsync($"/api/v1/admin/users/{target.UserId}/reset-mfa", new { StaffSeed.Password, Code = NextCode(managerStaff.MfaSecret!) }))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Staff_can_regenerate_their_own_recovery_codes()
    {
        var me = await StaffSeed.CreateAsync(factory, "Manager", withMfa: true);
        using var session = await AdminSession.SignInAsync(factory, me);

        using var response = await session.PostAsync("/api/v1/admin/me/recovery-codes", new { StaffSeed.Password, Code = NextCode(me.MfaSecret!) });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var codes = (await response.JsonAsync()).GetProperty("recoveryCodes");
        codes.GetArrayLength().ShouldBe(10);
        codes.EnumerateArray().Select(c => c.GetString()).ShouldNotContain(me.RecoveryCodes[0]);
    }
}

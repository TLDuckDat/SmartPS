using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using SmartPS.Constants;
using SmartPS.Web.Tests.Support;

namespace SmartPS.Web.Tests.Integration;

/// <summary>Luồng đăng nhập nhân viên trên web: mật khẩu → (đổi mật khẩu) → xác thực hai lớp → phiên đầy đủ.</summary>
[Trait("Category", "Integration")]
public sealed class StaffSignInTests(WebAppFactory factory) : IClassFixture<WebAppFactory>
{
    private const string NewPassword = "Fresh&Strong-Passphrase42";

    [Fact]
    public async Task Session_for_a_new_visitor_is_anonymous_and_issues_an_xsrf_cookie()
    {
        using var client = factory.CreateSmartPsClient();

        var session = await client.GetSessionAsync();

        session.GetProperty("kind").GetString().ShouldBe("Anonymous");
        client.XsrfToken.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task Login_without_the_xsrf_header_is_rejected()
    {
        var staff = await StaffSeed.CreateAsync(factory, "Manager");
        using var client = factory.CreateSmartPsClient();
        await client.GetSessionAsync();
        client.SendXsrfHeader = false;

        using var response = await client.PostAsync("/api/v1/auth/staff/login", new { staff.Username, StaffSeed.Password });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.ProblemCodeAsync()).ShouldBe("Security.AntiforgeryFailed");
    }

    [Fact]
    public async Task First_web_sign_in_requires_password_change_then_mfa_setup_and_then_grants_the_admin_area()
    {
        var staff = await StaffSeed.CreateAsync(factory, "Manager", passwordChanged: false);
        using var client = factory.CreateSmartPsClient();
        await client.GetSessionAsync();

        using var login = await client.PostAsync("/api/v1/auth/staff/login", new { staff.Username, StaffSeed.Password });
        login.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await login.JsonAsync()).GetProperty("stage").GetString().ShouldBe("ChangePassword");

        // Phiên tạm không dùng được cho khu quản trị
        using (var blocked = await client.GetAsync("/api/v1/admin/me"))
        {
            blocked.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        using var change = await client.PostAsync("/api/v1/auth/staff/password",
            new { CurrentPassword = StaffSeed.Password, NewPassword });
        change.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await change.JsonAsync()).GetProperty("stage").GetString().ShouldBe("SetupMfa");

        using var setup = await client.PostAsync("/api/v1/auth/staff/mfa/setup");
        setup.StatusCode.ShouldBe(HttpStatusCode.OK);
        var setupJson = await setup.JsonAsync();
        var secret = setupJson.GetProperty("secret").GetString()!;
        setupJson.GetProperty("qrCodeDataUri").GetString()!.ShouldStartWith("data:image/svg+xml;base64,");

        using var enable = await client.PostAsync("/api/v1/auth/staff/mfa/enable", new { Code = StaffSeed.CurrentCode(secret) });
        enable.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await enable.JsonAsync()).GetProperty("recoveryCodes").GetArrayLength().ShouldBe(10);

        using var me = await client.GetAsync("/api/v1/admin/me");
        me.StatusCode.ShouldBe(HttpStatusCode.OK);
        var profile = await me.JsonAsync();
        profile.GetProperty("username").GetString().ShouldBe(staff.Username);
        profile.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()).ShouldContain(Permissions.WebAdminPortal);

        await using var db = factory.CreateDbContext();
        var actions = await db.AuditLogs.Where(a => a.UserId == staff.UserId).Select(a => a.Action).ToListAsync();
        actions.ShouldContain(AuditActions.AuthPasswordChanged);
        actions.ShouldContain(AuditActions.AuthMfaEnabled);
        actions.ShouldContain(AuditActions.AuthLoginSuccess);
        var user = await db.Users.Include(u => u.Mfa).SingleAsync(u => u.UserId == staff.UserId);
        user.PasswordChangedAt.ShouldNotBeNull();
        user.Mfa!.SecretProtected.ShouldNotContain(secret);
    }

    [Fact]
    public async Task Returning_staff_signs_in_with_an_authenticator_code()
    {
        var staff = await StaffSeed.CreateAsync(factory, "Admin", withMfa: true);
        using var client = factory.CreateSmartPsClient();
        await client.GetSessionAsync();

        using var login = await client.PostAsync("/api/v1/auth/staff/login", new { staff.Username, StaffSeed.Password });
        (await login.JsonAsync()).GetProperty("stage").GetString().ShouldBe("VerifyMfa");

        var pending = await client.GetSessionAsync();
        pending.GetProperty("kind").GetString().ShouldBe("StaffPending");
        pending.GetProperty("stage").GetString().ShouldBe("VerifyMfa");

        using (var wrong = await client.PostAsync("/api/v1/auth/staff/mfa/verify", new { Code = "000000" }))
        {
            wrong.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            (await wrong.ProblemCodeAsync()).ShouldBe("Auth.InvalidMfaCode");
        }

        using var verify = await client.PostAsync("/api/v1/auth/staff/mfa/verify", new { Code = StaffSeed.CurrentCode(staff.MfaSecret!) });
        verify.StatusCode.ShouldBe(HttpStatusCode.OK);

        var session = await client.GetSessionAsync();
        session.GetProperty("kind").GetString().ShouldBe("Staff");
        session.GetProperty("staff").GetProperty("isSystemAdmin").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task The_same_authenticator_code_cannot_be_used_twice()
    {
        var staff = await StaffSeed.CreateAsync(factory, "Manager", withMfa: true);
        var code = StaffSeed.CurrentCode(staff.MfaSecret!);

        using (var first = factory.CreateSmartPsClient())
        {
            await first.GetSessionAsync();
            await first.PostAsync("/api/v1/auth/staff/login", new { staff.Username, StaffSeed.Password });
            using var ok = await first.PostAsync("/api/v1/auth/staff/mfa/verify", new { Code = code });
            ok.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using var second = factory.CreateSmartPsClient();
        await second.GetSessionAsync();
        await second.PostAsync("/api/v1/auth/staff/login", new { staff.Username, StaffSeed.Password });
        using var replay = await second.PostAsync("/api/v1/auth/staff/mfa/verify", new { Code = code });

        replay.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_recovery_code_works_once()
    {
        var staff = await StaffSeed.CreateAsync(factory, "Manager", withMfa: true);
        var recovery = staff.RecoveryCodes[0];

        using (var first = factory.CreateSmartPsClient())
        {
            await first.GetSessionAsync();
            await first.PostAsync("/api/v1/auth/staff/login", new { staff.Username, StaffSeed.Password });
            using var ok = await first.PostAsync("/api/v1/auth/staff/mfa/verify", new { RecoveryCode = recovery.ToLowerInvariant() });
            ok.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using var second = factory.CreateSmartPsClient();
        await second.GetSessionAsync();
        await second.PostAsync("/api/v1/auth/staff/login", new { staff.Username, StaffSeed.Password });
        using var reused = await second.PostAsync("/api/v1/auth/staff/mfa/verify", new { RecoveryCode = recovery });

        reused.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Wrong_password_and_unknown_user_get_the_same_answer()
    {
        var staff = await StaffSeed.CreateAsync(factory, "Manager");
        using var client = factory.CreateSmartPsClient();
        await client.GetSessionAsync();

        using var wrongPassword = await client.PostAsync("/api/v1/auth/staff/login", new { staff.Username, Password = "Not-the-password-1" });
        using var unknownUser = await client.PostAsync("/api/v1/auth/staff/login", new { Username = "nobody_here", StaffSeed.Password });

        wrongPassword.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        unknownUser.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await wrongPassword.ProblemCodeAsync()).ShouldBe("Auth.InvalidCredentials");
        (await unknownUser.ProblemCodeAsync()).ShouldBe("Auth.InvalidCredentials");
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account_even_for_the_right_password()
    {
        var staff = await StaffSeed.CreateAsync(factory, "Manager");
        using var client = factory.CreateSmartPsClient();
        await client.GetSessionAsync();

        for (var i = 0; i < 5; i++)
        {
            using var wrong = await client.PostAsync("/api/v1/auth/staff/login", new { staff.Username, Password = $"Wrong-password-{i}" });
            wrong.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        using var locked = await client.PostAsync("/api/v1/auth/staff/login", new { staff.Username, StaffSeed.Password });

        locked.StatusCode.ShouldBe((HttpStatusCode)423);
        (await locked.ProblemCodeAsync()).ShouldBe("Auth.LockedOut");
        await using var db = factory.CreateDbContext();
        (await db.AuditLogs.AnyAsync(a => a.UserId == staff.UserId && a.Action == AuditActions.AuthLockedOut)).ShouldBeTrue();
    }

    [Fact]
    public async Task Operator_cannot_use_the_web_admin_portal()
    {
        var staff = await StaffSeed.CreateAsync(factory, "Operator");
        using var client = factory.CreateSmartPsClient();
        await client.GetSessionAsync();

        using var response = await client.PostAsync("/api/v1/auth/staff/login", new { staff.Username, StaffSeed.Password });

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await response.ProblemCodeAsync()).ShouldBe("Auth.NoWebAccess");
    }

    [Fact]
    public async Task Inactive_account_is_refused_like_a_wrong_password()
    {
        var staff = await StaffSeed.CreateAsync(factory, "Manager", isActive: false);
        using var client = factory.CreateSmartPsClient();
        await client.GetSessionAsync();

        using var response = await client.PostAsync("/api/v1/auth/staff/login", new { staff.Username, StaffSeed.Password });

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("a1b2!", "Password.TooShort")]
    [InlineData("Breached-Password-2024", "Password.Breached")]
    public async Task Password_change_enforces_the_policy(string newPassword, string expectedCode)
    {
        var staff = await StaffSeed.CreateAsync(factory, "Manager", passwordChanged: false);
        using var client = factory.CreateSmartPsClient();
        await client.GetSessionAsync();
        await client.PostAsync("/api/v1/auth/staff/login", new { staff.Username, StaffSeed.Password });

        using var response = await client.PostAsync("/api/v1/auth/staff/password",
            new { CurrentPassword = StaffSeed.Password, NewPassword = newPassword });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.ProblemCodeAsync()).ShouldBe(expectedCode);
    }

    [Fact]
    public async Task Login_normalizes_case_and_whitespace_and_accepts_six_char_new_password()
    {
        var staff = await StaffSeed.CreateAsync(factory, "Manager", passwordChanged: false);
        using var client = factory.CreateSmartPsClient();
        await client.GetSessionAsync();

        // Đăng nhập bằng tài khoản in hoa + khoảng trắng thừa (hash cũ có chữ hoa tự nâng cấp về chữ thường)
        using var login = await client.PostAsync("/api/v1/auth/staff/login",
            new { Username = $"  {staff.Username.ToUpperInvariant()}  ", Password = $"  {StaffSeed.Password}  " });
        login.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await login.JsonAsync()).GetProperty("stage").GetString().ShouldBe("ChangePassword");

        // Đổi sang mật khẩu 6 ký tự có chữ hoa + khoảng trắng thừa
        using var change = await client.PostAsync("/api/v1/auth/staff/password",
            new { CurrentPassword = StaffSeed.Password.ToLowerInvariant(), NewPassword = "  K9m#2Q  " });
        change.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await change.JsonAsync()).GetProperty("stage").GetString().ShouldBe("SetupMfa");

        // Đăng nhập lại bằng phiên mới, gõ chữ thường + hoa lẫn lộn và khoảng trắng thừa
        using var second = factory.CreateSmartPsClient();
        await second.GetSessionAsync();
        using var relogin = await second.PostAsync("/api/v1/auth/staff/login",
            new { Username = $" {staff.Username.ToUpperInvariant()} ", Password = " k9M#2q " });
        relogin.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await relogin.JsonAsync()).GetProperty("stage").GetString().ShouldBe("SetupMfa");
    }

    [Fact]
    public async Task Changing_the_security_stamp_ends_existing_sessions()
    {
        var staff = await StaffSeed.CreateAsync(factory, "Manager", withMfa: true);
        using var client = factory.CreateSmartPsClient();
        await client.GetSessionAsync();
        await client.PostAsync("/api/v1/auth/staff/login", new { staff.Username, StaffSeed.Password });
        await client.PostAsync("/api/v1/auth/staff/mfa/verify", new { Code = StaffSeed.CurrentCode(staff.MfaSecret!) });
        using (var before = await client.GetAsync("/api/v1/admin/me"))
        {
            before.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        await using (var db = factory.CreateDbContext())
        {
            var user = await db.Users.SingleAsync(u => u.UserId == staff.UserId);
            user.SecurityStamp = Guid.NewGuid().ToString("N");
            await db.SaveChangesAsync();
        }

        // Bỏ cache trạng thái (thường hết hạn sau 30 giây)
        factory.Services.GetRequiredService<IMemoryCache>().Remove($"staff-session:{staff.UserId}");

        using var after = await client.GetAsync("/api/v1/admin/me");
        after.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Logout_ends_the_session_and_is_audited()
    {
        var staff = await StaffSeed.CreateAsync(factory, "Manager", withMfa: true);
        using var client = factory.CreateSmartPsClient();
        await client.GetSessionAsync();
        await client.PostAsync("/api/v1/auth/staff/login", new { staff.Username, StaffSeed.Password });
        await client.PostAsync("/api/v1/auth/staff/mfa/verify", new { Code = StaffSeed.CurrentCode(staff.MfaSecret!) });

        using var logout = await client.PostAsync("/api/v1/auth/logout");
        logout.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        using var me = await client.GetAsync("/api/v1/admin/me");
        me.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        await using var db = factory.CreateDbContext();
        (await db.AuditLogs.AnyAsync(a => a.UserId == staff.UserId && a.Action == AuditActions.AuthLogout)).ShouldBeTrue();
    }
}

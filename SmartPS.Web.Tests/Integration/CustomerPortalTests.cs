using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SmartPS.Constants;
using SmartPS.Models.Portal;
using SmartPS.Web.Tests.Support;

namespace SmartPS.Web.Tests.Integration;

/// <summary>Cổng khách hàng (PLAN.md giai đoạn 3): tài khoản email + OTP, liên kết hồ sơ, dữ liệu riêng của từng khách.</summary>
[Trait("Category", "Integration")]
public sealed class CustomerPortalTests(WebAppFactory factory) : IClassFixture<WebAppFactory>
{
    private static string NewIdentity() => "0" + Random.Shared.NextInt64(10_000_000_000, 99_999_999_999);

    [Fact]
    public async Task Register_verify_and_sign_in_with_email()
    {
        var email = CustomerSession.UniqueEmail();
        using var client = await CustomerSession.RegisterAndSignInAsync(factory, email, CustomerSession.UniquePhone());

        var session = await client.GetSessionAsync();
        session.GetProperty("kind").GetString().ShouldBe("Customer");
        session.GetProperty("customer").GetProperty("isLinked").GetBoolean().ShouldBeFalse();

        await using var db = factory.CreateDbContext();
        var account = await db.CustomerAccounts.SingleAsync(a => a.Email == email);
        account.Status.ShouldBe(CustomerAccountStatus.Active);
        account.PasswordHash.ShouldNotContain(CustomerSession.Password);
        (await db.VerificationCodes.Where(v => v.Target == email).AllAsync(v => v.CodeHash.Length == 32)).ShouldBeTrue();
        (await db.AuditLogs.AnyAsync(a => a.Action == AuditActions.CustomerRegistered && a.EntityId == account.CustomerAccountId.ToString(System.Globalization.CultureInfo.InvariantCulture))).ShouldBeTrue();
    }

    [Fact]
    public async Task Remember_me_controls_whether_the_customer_cookie_persists()
    {
        var email = CustomerSession.UniqueEmail();
        (await CustomerSession.RegisterAndSignInAsync(factory, email, CustomerSession.UniquePhone())).Dispose();

        using var sessionOnly = factory.CreateSmartPsClient();
        await sessionOnly.GetSessionAsync();
        using var r1 = await sessionOnly.PostAsync("/api/v1/auth/customer/login", new
        {
            Email = email, Password = CustomerSession.Password, RememberMe = false,
        });
        r1.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var c1 = r1.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("__Host-smartps.cust=", StringComparison.Ordinal));
        c1.ShouldNotContain("expires=", Case.Insensitive);

        using var remembered = factory.CreateSmartPsClient();
        await remembered.GetSessionAsync();
        using var r2 = await remembered.PostAsync("/api/v1/auth/customer/login", new
        {
            Email = email, Password = CustomerSession.Password, RememberMe = true,
        });
        r2.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var c2 = r2.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("__Host-smartps.cust=", StringComparison.Ordinal));
        c2.ShouldContain("expires=", Case.Insensitive);
    }

    [Fact]
    public async Task Registering_an_existing_email_answers_the_same_but_sends_no_code()
    {
        var email = CustomerSession.UniqueEmail();
        (await CustomerSession.RegisterAndSignInAsync(factory, email, CustomerSession.UniquePhone())).Dispose();
        using var other = factory.CreateSmartPsClient();
        await other.GetSessionAsync();

        using var again = await other.PostAsync("/api/v1/auth/customer/register", new
        {
            Email = email, DisplayName = "Kẻ gian", ContactPhone = CustomerSession.UniquePhone(),
            Password = "Mat-Khau-Khac-2026", AcceptPrivacyPolicy = true,
        });

        again.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        factory.Emails.To(email)[^1].TemplateKey.ShouldBe("customer.register.exists");
    }

    [Fact]
    public async Task Registration_requires_privacy_consent_a_strong_password_and_a_vietnamese_mobile()
    {
        using var client = factory.CreateSmartPsClient();
        await client.GetSessionAsync();

        using var response = await client.PostAsync("/api/v1/auth/customer/register", new
        {
            Email = CustomerSession.UniqueEmail(), DisplayName = "A", ContactPhone = "12345", Password = "short", AcceptPrivacyPolicy = false,
        });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var errors = (await response.JsonAsync()).GetProperty("errors");
        errors.GetProperty("acceptPrivacyPolicy")[0].GetString().ShouldBe("Auth.ConsentRequired");
        errors.GetProperty("contactPhone")[0].GetString().ShouldBe("Contact.InvalidPhone");
    }

    [Fact]
    public async Task A_wrong_code_is_rejected_and_five_wrong_codes_burn_it()
    {
        var email = CustomerSession.UniqueEmail();
        using var client = factory.CreateSmartPsClient();
        await client.GetSessionAsync();
        await client.PostAsync("/api/v1/auth/customer/register", new
        {
            Email = email, DisplayName = "Khách", ContactPhone = CustomerSession.UniquePhone(),
            Password = CustomerSession.Password, AcceptPrivacyPolicy = true,
        });
        var code = factory.Emails.LatestCode(email, "customer.register.code");
        var wrong = code == "000000" ? "111111" : "000000";

        for (var i = 0; i < 5; i++)
        {
            using var attempt = await client.PostAsync("/api/v1/auth/customer/register/verify", new { Email = email, Code = wrong });
            (await attempt.ProblemCodeAsync()).ShouldBe("Auth.InvalidOtp");
        }

        using var afterBurn = await client.PostAsync("/api/v1/auth/customer/register/verify", new { Email = email, Code = code });
        afterBurn.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Login_and_lockout_after_five_wrong_passwords()
    {
        var email = CustomerSession.UniqueEmail();
        (await CustomerSession.RegisterAndSignInAsync(factory, email, CustomerSession.UniquePhone())).Dispose();
        using var client = factory.CreateSmartPsClient();
        await client.GetSessionAsync();

        using (var ok = await client.PostAsync("/api/v1/auth/customer/login", new { Email = email, CustomerSession.Password }))
        {
            ok.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        // Không phân biệt hoa/thường và loại bỏ khoảng trắng thừa cho email & mật khẩu
        using (var normalized = await client.PostAsync("/api/v1/auth/customer/login", new
        {
            Email = $"  {email.ToUpperInvariant()}  ",
            Password = $"  {CustomerSession.Password.ToLowerInvariant()}  ",
        }))
        {
            normalized.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        // Đang đăng nhập vẫn gửi được form ẩn danh: XSRF kiểm theo danh tính mà /auth/session cấp token
        for (var i = 0; i < 5; i++)
        {
            using var wrong = await client.PostAsync("/api/v1/auth/customer/login", new { Email = email, Password = $"Sai-mat-khau-{i}" });
            (await wrong.ProblemCodeAsync()).ShouldBe("Auth.InvalidCredentials");
        }

        using var locked = await client.PostAsync("/api/v1/auth/customer/login", new { Email = email, CustomerSession.Password });
        locked.StatusCode.ShouldBe((HttpStatusCode)423);
    }

    [Fact]
    public async Task Password_reset_by_email_code_ends_other_sessions()
    {
        var email = CustomerSession.UniqueEmail();
        using var oldSession = await CustomerSession.RegisterAndSignInAsync(factory, email, CustomerSession.UniquePhone());
        using var resetter = factory.CreateSmartPsClient();
        await resetter.GetSessionAsync();

        using (var forgot = await resetter.PostAsync("/api/v1/auth/customer/forgot-password", new { Email = email }))
        {
            forgot.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        }

        var code = factory.Emails.LatestCode(email, "customer.reset.code");
        using (var reset = await resetter.PostAsync("/api/v1/auth/customer/reset-password",
                   new { Email = email, Code = code, NewPassword = "Mat-Khau-Moi-An-Toan-2026" }))
        {
            reset.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        ((Microsoft.Extensions.Caching.Memory.MemoryCache)factory.Services.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>()).Clear();
        using var stale = await oldSession.GetAsync("/api/v1/portal/me");
        stale.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        factory.Emails.To(email)[^1].TemplateKey.ShouldBe("customer.password.changed");
    }

    [Fact]
    public async Task Forgot_password_for_an_unknown_email_looks_the_same_and_sends_nothing()
    {
        var email = CustomerSession.UniqueEmail();
        using var client = factory.CreateSmartPsClient();
        await client.GetSessionAsync();

        using var response = await client.PostAsync("/api/v1/auth/customer/forgot-password", new { Email = email });

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        factory.Emails.To(email).ShouldBeEmpty();
    }

    [Fact]
    public async Task Linking_with_the_full_identity_number_shows_own_tickets_and_sessions()
    {
        var phone = CustomerSession.UniquePhone();
        var identity = NewIdentity();
        var sample = await CustomerSession.CreateCounterCustomerAsync(factory, phone, identity);
        using var client = await CustomerSession.RegisterAndSignInAsync(factory, CustomerSession.UniqueEmail(), phone);

        using (var link = await client.PostAsync("/api/v1/auth/customer/link-profile", new { ProofType = "IdentityCard", Value = identity }))
        {
            link.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        var dashboard = await (await client.GetAsync("/api/v1/portal/dashboard")).JsonAsync();
        dashboard.GetProperty("profile").GetProperty("isLinked").GetBoolean().ShouldBeTrue();
        dashboard.GetProperty("tickets")[0].GetProperty("ticketCode").GetString().ShouldBe(sample.TicketCode);

        using var sessions = await client.GetAsync("/api/v1/portal/parking-sessions");
        (await sessions.JsonAsync()).GetProperty("totalCount").GetInt32().ShouldBe(1);
        using var history = await client.GetAsync($"/api/v1/portal/monthly-tickets/{sample.TicketCode}/history");
        history.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Linking_with_a_registered_plate_works_too()
    {
        var phone = CustomerSession.UniquePhone();
        var sample = await CustomerSession.CreateCounterCustomerAsync(factory, phone, NewIdentity());
        using var client = await CustomerSession.RegisterAndSignInAsync(factory, CustomerSession.UniqueEmail(), phone);

        using var link = await client.PostAsync("/api/v1/auth/customer/link-profile",
            new { ProofType = "LicensePlate", Value = sample.Plate.Replace("-", " ", StringComparison.Ordinal).ToLowerInvariant() });

        link.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Wrong_proofs_are_refused_and_lock_linking_after_five_tries()
    {
        var phone = CustomerSession.UniquePhone();
        await CustomerSession.CreateCounterCustomerAsync(factory, phone, NewIdentity());
        using var client = await CustomerSession.RegisterAndSignInAsync(factory, CustomerSession.UniqueEmail(), phone);

        for (var i = 0; i < 5; i++)
        {
            using var wrong = await client.PostAsync("/api/v1/auth/customer/link-profile", new { ProofType = "IdentityCard", Value = NewIdentity() });
            (await wrong.ProblemCodeAsync()).ShouldBe("Portal.LinkNoMatch");
        }

        using var locked = await client.PostAsync("/api/v1/auth/customer/link-profile", new { ProofType = "IdentityCard", Value = NewIdentity() });
        locked.StatusCode.ShouldBe((HttpStatusCode)423);
    }

    [Fact]
    public async Task T_SEC_02_a_customer_cannot_read_another_customers_ticket()
    {
        var phoneA = CustomerSession.UniquePhone();
        var identityA = NewIdentity();
        var sampleA = await CustomerSession.CreateCounterCustomerAsync(factory, phoneA, identityA);
        using (var a = await CustomerSession.RegisterAndSignInAsync(factory, CustomerSession.UniqueEmail(), phoneA))
        {
            (await a.PostAsync("/api/v1/auth/customer/link-profile", new { ProofType = "IdentityCard", Value = identityA })).Dispose();
        }

        var phoneB = CustomerSession.UniquePhone();
        var identityB = NewIdentity();
        await CustomerSession.CreateCounterCustomerAsync(factory, phoneB, identityB);
        using var b = await CustomerSession.RegisterAndSignInAsync(factory, CustomerSession.UniqueEmail(), phoneB);
        (await b.PostAsync("/api/v1/auth/customer/link-profile", new { ProofType = "IdentityCard", Value = identityB })).Dispose();

        using var foreign = await b.GetAsync($"/api/v1/portal/monthly-tickets/{sampleA.TicketCode}/history");
        foreign.StatusCode.ShouldBe(HttpStatusCode.NotFound);

        var tickets = await (await b.GetAsync("/api/v1/portal/monthly-tickets")).JsonAsync();
        tickets.EnumerateArray().Select(t => t.GetProperty("ticketCode").GetString()).ShouldNotContain(sampleA.TicketCode);
    }

    [Fact]
    public async Task Customer_and_staff_sessions_cannot_cross()
    {
        using var customer = await CustomerSession.RegisterAndSignInAsync(factory, CustomerSession.UniqueEmail(), CustomerSession.UniquePhone());
        using (var admin = await customer.GetAsync("/api/v1/admin/me"))
        {
            admin.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        using var staff = await AdminSession.SignInAsync(factory, "Manager");
        using var portal = await staff.GetAsync("/api/v1/portal/me");
        portal.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Public_pricing_availability_and_session_lookup()
    {
        var sample = await AdminTestData.CreateCustomerWithTicketAsync(factory);
        using var client = factory.CreateSmartPsClient();
        await client.GetSessionAsync();

        (await (await client.GetAsync("/api/v1/public/pricing")).JsonAsync()).GetArrayLength().ShouldBeGreaterThan(0);

        using (var anonAvailability = await client.GetAsync("/api/v1/portal/availability"))
        {
            anonAvailability.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        using var customer = await CustomerSession.RegisterAndSignInAsync(factory, CustomerSession.UniqueEmail(), CustomerSession.UniquePhone());
        (await (await customer.GetAsync("/api/v1/portal/availability")).JsonAsync()).GetArrayLength().ShouldBeGreaterThan(0);

        var last4 = new string(sample.Plate.Where(char.IsLetterOrDigit).ToArray())[^4..];
        await using (var db = factory.CreateDbContext())
        {
            var ticketCode = await db.ParkingSessions.Where(s => s.SessionId == sample.SessionId).Select(s => s.TicketCode).SingleAsync();
            using var found = await client.PostAsync("/api/v1/public/lookup/session", new { TicketCode = ticketCode, PlateLast4 = last4 });
            found.StatusCode.ShouldBe(HttpStatusCode.OK);
            var body = await found.Content.ReadAsStringAsync();
            body.ShouldNotContain(sample.Plate);

            using var wrongPlate = await client.PostAsync("/api/v1/public/lookup/session", new { TicketCode = ticketCode, PlateLast4 = "ZZZZ" });
            wrongPlate.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }
    }
}

/// <summary>Host bật captcha (khoá bí mật giả): thiếu token phải bị từ chối mà không cần gọi Cloudflare.</summary>
public sealed class CaptchaWebAppFactory : WebAppFactory
{
    protected override IReadOnlyDictionary<string, string?> ExtraSettings { get; } = new Dictionary<string, string?>
    {
        ["Captcha:Enabled"] = "true",
        ["Captcha:SiteKey"] = "test-site-key",
        ["Captcha:SecretKey"] = "test-secret-key",
    };
}

[Trait("Category", "Integration")]
public sealed class CaptchaTests(CaptchaWebAppFactory factory) : IClassFixture<CaptchaWebAppFactory>
{
    [Fact]
    public async Task Registration_and_lookup_without_a_captcha_token_are_refused()
    {
        using var client = factory.CreateSmartPsClient();
        await client.GetSessionAsync();

        using var register = await client.PostAsync("/api/v1/auth/customer/register", new
        {
            Email = CustomerSession.UniqueEmail(), DisplayName = "Bot", ContactPhone = CustomerSession.UniquePhone(),
            Password = CustomerSession.Password, AcceptPrivacyPolicy = true,
        });
        using var lookup = await client.PostAsync("/api/v1/public/lookup/session", new { TicketCode = "VL-1", PlateLast4 = "1234" });
        var config = await (await client.GetAsync("/api/v1/public/config")).JsonAsync();

        (await register.ProblemCodeAsync()).ShouldBe("Security.CaptchaFailed");
        (await lookup.ProblemCodeAsync()).ShouldBe("Security.CaptchaFailed");
        config.GetProperty("captchaSiteKey").GetString().ShouldBe("test-site-key");
    }
}

using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using SmartPS.Constants;
using SmartPS.Web.Tests.Support;

namespace SmartPS.Web.Tests.Integration;

/// <summary>Quản lý tài khoản khách (PLAN 3.3, 3.5, 3.6): đổi email, đăng xuất mọi thiết bị, tuỳ chọn, thông báo, tra cứu vé tháng.</summary>
[Trait("Category", "Integration")]
public sealed class CustomerAccountSettingsTests(WebAppFactory factory) : IClassFixture<WebAppFactory>
{
    private static string NewIdentity() => "0" + Random.Shared.NextInt64(10_000_000_000, 99_999_999_999);

    private void ClearSessionCache()
        => ((MemoryCache)factory.Services.GetRequiredService<IMemoryCache>()).Clear();

    [Fact]
    public async Task Changing_email_needs_the_password_and_a_code_sent_to_the_new_address()
    {
        var oldEmail = CustomerSession.UniqueEmail();
        var newEmail = CustomerSession.UniqueEmail();
        using var client = await CustomerSession.RegisterAndSignInAsync(factory, oldEmail, CustomerSession.UniquePhone());

        using (var wrongPassword = await client.PostAsync("/api/v1/auth/customer/email", new { NewEmail = newEmail, CurrentPassword = "Sai-mat-khau-2026" }))
        {
            (await wrongPassword.ProblemCodeAsync()).ShouldBe("Auth.InvalidCredentials");
        }

        using (var request = await client.PostAsync("/api/v1/auth/customer/email", new { NewEmail = newEmail, CurrentPassword = CustomerSession.Password }))
        {
            request.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        }

        var code = factory.Emails.LatestCode(newEmail, "customer.email.code");
        using (var confirm = await client.PostAsync("/api/v1/auth/customer/email/confirm", new { NewEmail = newEmail, Code = code }))
        {
            confirm.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        (await (await client.GetAsync("/api/v1/portal/me")).JsonAsync()).GetProperty("email").GetString().ShouldBe(newEmail);
        factory.Emails.To(oldEmail)[^1].TemplateKey.ShouldBe("customer.email.changed");
        factory.Emails.To(oldEmail)[^1].TextBody.ShouldNotContain(newEmail);

        using var other = factory.CreateSmartPsClient();
        await other.GetSessionAsync();
        using (var oldLogin = await other.PostAsync("/api/v1/auth/customer/login", new { Email = oldEmail, CustomerSession.Password }))
        {
            oldLogin.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        using var newLogin = await other.PostAsync("/api/v1/auth/customer/login", new { Email = newEmail, CustomerSession.Password });
        newLogin.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        await using var db = factory.CreateDbContext();
        (await db.AuditLogs.AnyAsync(a => a.Action == AuditActions.CustomerEmailChanged && a.Details.Contains("***"))).ShouldBeTrue();
    }

    [Fact]
    public async Task Changing_to_an_email_that_already_has_an_account_reveals_nothing_and_cannot_be_confirmed()
    {
        var taken = CustomerSession.UniqueEmail();
        (await CustomerSession.RegisterAndSignInAsync(factory, taken, CustomerSession.UniquePhone())).Dispose();
        using var client = await CustomerSession.RegisterAndSignInAsync(factory, CustomerSession.UniqueEmail(), CustomerSession.UniquePhone());

        using var request = await client.PostAsync("/api/v1/auth/customer/email", new { NewEmail = taken, CurrentPassword = CustomerSession.Password });
        using var confirm = await client.PostAsync("/api/v1/auth/customer/email/confirm", new { NewEmail = taken, Code = "123456" });

        request.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        factory.Emails.To(taken)[^1].TemplateKey.ShouldBe("customer.register.exists");
        (await confirm.ProblemCodeAsync()).ShouldBe("Auth.InvalidOtp");
    }

    [Fact]
    public async Task Disposable_email_domains_are_refused()
    {
        using var client = factory.CreateSmartPsClient();
        await client.GetSessionAsync();

        using var response = await client.PostAsync("/api/v1/auth/customer/register", new
        {
            Email = "khach@sub.mailinator.com", DisplayName = "Rác", ContactPhone = CustomerSession.UniquePhone(),
            CustomerSession.Password, AcceptPrivacyPolicy = true,
        });

        (await response.JsonAsync()).GetProperty("errors").GetProperty("email")[0].GetString().ShouldBe("Contact.DisposableEmail");
    }

    [Fact]
    public async Task Logout_all_ends_every_session_including_this_one()
    {
        var email = CustomerSession.UniqueEmail();
        using var first = await CustomerSession.RegisterAndSignInAsync(factory, email, CustomerSession.UniquePhone());
        using var second = factory.CreateSmartPsClient();
        await second.GetSessionAsync();
        (await second.PostAsync("/api/v1/auth/customer/login", new { Email = email, CustomerSession.Password })).Dispose();

        using (var revoke = await second.PostAsync("/api/v1/auth/customer/logout-all"))
        {
            revoke.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        ClearSessionCache();
        (await first.GetAsync("/api/v1/portal/me")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await second.GetAsync("/api/v1/portal/me")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Preferences_are_saved_and_validated()
    {
        using var client = await CustomerSession.RegisterAndSignInAsync(factory, CustomerSession.UniqueEmail(), CustomerSession.UniquePhone());

        using (var bad = await client.SendJsonAsync(HttpMethod.Put, "/api/v1/portal/me",
                   new { DisplayName = "Tên", ContactPhone = "0912345678", NotifyByEmail = false, PreferredLanguage = "fr" }))
        {
            bad.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        using (var ok = await client.SendJsonAsync(HttpMethod.Put, "/api/v1/portal/me",
                   new { DisplayName = "Tên mới", ContactPhone = "+84 912 345 678", NotifyByEmail = false, PreferredLanguage = "ja" }))
        {
            ok.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        var me = await (await client.GetAsync("/api/v1/portal/me")).JsonAsync();
        me.GetProperty("displayName").GetString().ShouldBe("Tên mới");
        me.GetProperty("contactPhone").GetString().ShouldBe("0912345678");
        me.GetProperty("notifyByEmail").GetBoolean().ShouldBeFalse();
        me.GetProperty("preferredLanguage").GetString().ShouldBe("ja");
    }

    [Fact]
    public async Task Emails_follow_the_chosen_language_and_carry_an_escaped_html_part()
    {
        var email = CustomerSession.UniqueEmail();
        using var client = factory.CreateSmartPsClient();
        await client.GetSessionAsync();

        (await client.PostAsync("/api/v1/auth/customer/register", new
        {
            Email = email, DisplayName = "Khách", ContactPhone = CustomerSession.UniquePhone(),
            CustomerSession.Password, AcceptPrivacyPolicy = true, PreferredLanguage = "en",
        })).Dispose();

        var message = factory.Emails.To(email)[^1];
        message.Subject.ShouldBe("SmartPS – Email verification code");
        message.HtmlBody.ShouldNotBeNull();
        message.HtmlBody.ShouldContain("lang=\"en\"");
        message.HtmlBody.ShouldContain(factory.Emails.LatestCode(email, "customer.register.code"));
    }

    [Fact]
    public async Task Notifications_are_private_and_can_be_marked_read()
    {
        var phone = CustomerSession.UniquePhone();
        var identity = NewIdentity();
        await CustomerSession.CreateCounterCustomerAsync(factory, phone, identity);
        using var owner = await CustomerSession.RegisterAndSignInAsync(factory, CustomerSession.UniqueEmail(), phone);
        (await owner.PostAsync("/api/v1/auth/customer/link-profile", new { ProofType = "IdentityCard", Value = identity })).Dispose();

        var list = await (await owner.GetAsync("/api/v1/portal/notifications")).JsonAsync();
        list.GetProperty("unreadCount").GetInt32().ShouldBe(1);
        var item = list.GetProperty("page").GetProperty("items")[0];
        item.GetProperty("type").GetString().ShouldBe("ProfileLinked");
        var id = item.GetProperty("notificationId").GetInt64();

        using var stranger = await CustomerSession.RegisterAndSignInAsync(factory, CustomerSession.UniqueEmail(), CustomerSession.UniquePhone());
        using (var foreign = await stranger.PostAsync($"/api/v1/portal/notifications/{id}/read"))
        {
            foreign.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }

        using (var read = await owner.PostAsync("/api/v1/portal/notifications/read-all"))
        {
            read.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        (await (await owner.GetAsync("/api/v1/portal/notifications")).JsonAsync()).GetProperty("unreadCount").GetInt32().ShouldBe(0);
    }

    [Fact]
    public async Task Public_monthly_ticket_lookup_needs_the_plate_ending()
    {
        var sample = await AdminTestData.CreateCustomerWithTicketAsync(factory);
        using var client = factory.CreateSmartPsClient();
        await client.GetSessionAsync();
        var last4 = new string(sample.Plate.Where(char.IsLetterOrDigit).ToArray())[^4..];

        using var found = await client.PostAsync("/api/v1/public/lookup/monthly-ticket", new { sample.TicketCode, PlateLast4 = last4 });
        using var wrong = await client.PostAsync("/api/v1/public/lookup/monthly-ticket", new { sample.TicketCode, PlateLast4 = "ZZZZ" });

        found.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await found.Content.ReadAsStringAsync();
        body.ShouldNotContain(sample.Plate);
        (await found.JsonAsync()).GetProperty("status").GetString().ShouldBe("Active");
        wrong.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}

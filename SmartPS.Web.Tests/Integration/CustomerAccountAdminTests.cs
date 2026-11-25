using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using SmartPS.Constants;
using SmartPS.Models.Portal;
using SmartPS.Web.Tests.Support;

namespace SmartPS.Web.Tests.Integration;

/// <summary>Tài khoản web của khách (PLAN 5.7, SEC-83) và xem CCCD đầy đủ có nhật ký (ADR-012).</summary>
[Trait("Category", "Integration")]
public sealed class CustomerAccountAdminTests(WebAppFactory factory) : IClassFixture<WebAppFactory>
{
    private void ClearSessionCache() => ((MemoryCache)factory.Services.GetRequiredService<IMemoryCache>()).Clear();

    private async Task<(SmartPsClient Client, int AccountId, string Email, string Identity, int CustomerId)> LinkedAsync()
    {
        var phone = CustomerSession.UniquePhone();
        var identity = "0" + Random.Shared.NextInt64(10_000_000_000, 99_999_999_999);
        var sample = await CustomerSession.CreateCounterCustomerAsync(factory, phone, identity);
        var email = CustomerSession.UniqueEmail();
        var client = await CustomerSession.RegisterAndSignInAsync(factory, email, phone);
        (await client.PostAsync("/api/v1/auth/customer/link-profile", new { ProofType = "IdentityCard", Value = identity })).Dispose();
        await using var db = factory.CreateDbContext();
        var id = await db.CustomerAccounts.Where(a => a.Email == email).Select(a => a.CustomerAccountId).SingleAsync();
        return (client, id, email, identity, sample.CustomerId);
    }

    [Fact]
    public async Task Admin_locks_unlocks_and_unlinks_an_account_and_each_change_signs_the_customer_out()
    {
        var (customer, accountId, email, _, _) = await LinkedAsync();
        using var admin = await AdminSession.SignInAsync(factory, "Admin");

        var list = await (await admin.GetAsync($"/api/v1/admin/customer-accounts?Search={Uri.EscapeDataString(email)}")).JsonAsync();
        list.GetProperty("items")[0].GetProperty("customerAccountId").GetInt32().ShouldBe(accountId);

        (await admin.PostAsync($"/api/v1/admin/customer-accounts/{accountId}/lock", new { Reason = "Nghi bị chiếm tài khoản" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        ClearSessionCache();
        (await customer.GetAsync("/api/v1/portal/me")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await admin.PostAsync($"/api/v1/admin/customer-accounts/{accountId}/lock", new { Reason = "Lần hai" })).StatusCode.ShouldBe(HttpStatusCode.Conflict);

        (await admin.PostAsync($"/api/v1/admin/customer-accounts/{accountId}/unlock", new { Reason = "Đã xác minh" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await admin.PostAsync($"/api/v1/admin/customer-accounts/{accountId}/unlink", new { Reason = "Liên kết nhầm" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        await using var db = factory.CreateDbContext();
        var account = await db.CustomerAccounts.SingleAsync(a => a.CustomerAccountId == accountId);
        account.Status.ShouldBe(CustomerAccountStatus.Active);
        account.CustomerId.ShouldBeNull();
        (await db.AuditLogs.CountAsync(a => a.EntityType == "CustomerAccount" && a.EntityId == accountId.ToString(System.Globalization.CultureInfo.InvariantCulture)
            && (a.Action == AuditActions.CustomerAccountLocked || a.Action == AuditActions.CustomerAccountUnlinked))).ShouldBe(2);
        customer.Dispose();
    }

    [Fact]
    public async Task Erasing_an_account_on_request_removes_personal_data_and_blocks_sign_in()
    {
        var (customer, accountId, email, _, _) = await LinkedAsync();
        using var admin = await AdminSession.SignInAsync(factory, "Admin");

        (await admin.PostAsync($"/api/v1/admin/customer-accounts/{accountId}/erase", new { Reason = "Khách yêu cầu xoá dữ liệu" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        await using (var db = factory.CreateDbContext())
        {
            var account = await db.CustomerAccounts.SingleAsync(a => a.CustomerAccountId == accountId);
            account.Email.ShouldEndWith("@deleted.invalid");
            account.ContactPhone.ShouldBeEmpty();
            account.CustomerId.ShouldBeNull();
            (await db.CustomerNotifications.AnyAsync(n => n.CustomerAccountId == accountId)).ShouldBeFalse();
        }

        using var again = factory.CreateSmartPsClient();
        await again.GetSessionAsync();
        (await again.PostAsync("/api/v1/auth/customer/login", new { Email = email, CustomerSession.Password })).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        customer.Dispose();
    }

    [Fact]
    public async Task Viewing_a_full_identity_number_needs_the_permission_and_is_audited_with_a_reason()
    {
        var (customer, _, _, identity, customerId) = await LinkedAsync();
        using var manager = await AdminSession.SignInAsync(factory, "Manager");

        (await manager.GetAsync("/api/v1/admin/customer-accounts")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        using (var noReason = await manager.PostAsync($"/api/v1/admin/customers/{customerId}/identity-card", new { Reason = "" }))
        {
            noReason.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        using (var view = await manager.PostAsync($"/api/v1/admin/customers/{customerId}/identity-card", new { Reason = "Đối chiếu khi làm vé" }))
        {
            view.StatusCode.ShouldBe(HttpStatusCode.OK);
            view.Headers.CacheControl!.NoStore.ShouldBeTrue();
            (await view.JsonAsync()).GetProperty("identityCard").GetString().ShouldBe(identity);
        }

        var limited = await AdminSession.CreateStaffWithPermissionsAsync(factory, Permissions.ParkingConfigure);
        using var operatorLike = await AdminSession.SignInAsync(factory, limited);
        (await operatorLike.PostAsync($"/api/v1/admin/customers/{customerId}/identity-card", new { Reason = "Tò mò" })).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        await using var db = factory.CreateDbContext();
        var log = await db.AuditLogs.Where(a => a.Action == AuditActions.CustomerIdentityViewed && a.EntityId == customerId.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .SingleAsync();
        log.Details.ShouldContain("Đối chiếu khi làm vé");
        log.Details.ShouldNotContain(identity);
        customer.Dispose();
    }
}

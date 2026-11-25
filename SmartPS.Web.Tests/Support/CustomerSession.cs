using System.Net;
using Microsoft.EntityFrameworkCore;

namespace SmartPS.Web.Tests.Support;

/// <summary>Đăng ký + xác minh một tài khoản khách và đăng nhập sẵn (cho test cổng khách).</summary>
public static class CustomerSession
{
    public const string Password = "Mot-Mat-Khau-Dai-2026";

    public static string UniqueEmail() => $"khach.{Guid.NewGuid():N}"[..22] + "@example.com";

    public static string UniquePhone() => "09" + Random.Shared.Next(10_000_000, 99_999_999);

    public static async Task<SmartPsClient> RegisterAndSignInAsync(WebAppFactory factory, string email, string phone)
    {
        var client = factory.CreateSmartPsClient();
        await client.GetSessionAsync();

        using (var register = await client.PostAsync("/api/v1/auth/customer/register", new
               {
                   Email = email, DisplayName = "Khách Test", ContactPhone = phone, Password, AcceptPrivacyPolicy = true,
               }))
        {
            register.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        }

        var code = factory.Emails.LatestCode(email, "customer.register.code");
        using (var verify = await client.PostAsync("/api/v1/auth/customer/register/verify", new { Email = email, Code = code }))
        {
            verify.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        }

        return client;
    }

    /// <summary>Khách có sẵn trong DB (như nhân viên tạo ở quầy) để tài khoản web liên kết vào.</summary>
    public static async Task<SampleCustomer> CreateCounterCustomerAsync(WebAppFactory factory, string phone, string identityCard)
    {
        var sample = await AdminTestData.CreateCustomerWithTicketAsync(factory, identityCard);
        await using var db = factory.CreateDbContext();
        var customer = await db.Customers.SingleAsync(c => c.CustomerId == sample.CustomerId);
        customer.PhoneNumber = phone;
        await db.SaveChangesAsync();
        return sample;
    }
}

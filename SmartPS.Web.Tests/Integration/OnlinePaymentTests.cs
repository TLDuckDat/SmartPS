using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SmartPS.Models.Parking;
using SmartPS.Services.Payment;
using SmartPS.Services.Payment.Mock;
using SmartPS.Web.Tests.Support;

namespace SmartPS.Web.Tests.Integration;

/// <summary>Host bật thanh toán online (Payments:OnlineEnabled) với cổng PayOS giả lập.</summary>
public sealed class OnlinePaymentWebAppFactory : WebAppFactory
{
    protected override IReadOnlyDictionary<string, string?> ExtraSettings { get; } = new Dictionary<string, string?>
    {
        ["Payments:OnlineEnabled"] = "true",
        ["PayOS:UseMock"] = "true",
    };

    public MockPaymentGateway Gateway => (MockPaymentGateway)Services.GetRequiredService<IPaymentGateway>();
}

/// <summary>Thanh toán online vé tháng (PLAN 4.6/4.7, T-SEC-08): chữ ký, số tiền, idempotent, đối soát.</summary>
[Trait("Category", "Integration")]
public sealed class OnlinePaymentTests(OnlinePaymentWebAppFactory factory) : IClassFixture<OnlinePaymentWebAppFactory>
{
    /// <summary>Khách đã liên kết gửi đơn gia hạn (được tự duyệt) chọn thanh toán online rồi mở giao dịch VietQR.</summary>
    private async Task<(SmartPsClient Client, string Code, long OrderCode, decimal Amount, int TicketId)> AwaitingOnlinePaymentAsync()
    {
        var phone = CustomerSession.UniquePhone();
        var identity = "0" + Random.Shared.NextInt64(10_000_000_000, 99_999_999_999);
        var sample = await CustomerSession.CreateCounterCustomerAsync(factory, phone, identity);
        var client = await CustomerSession.RegisterAndSignInAsync(factory, CustomerSession.UniqueEmail(), phone);
        (await client.PostAsync("/api/v1/auth/customer/link-profile", new { ProofType = "IdentityCard", Value = identity })).Dispose();

        using var submit = await client.PostAsync("/api/v1/portal/registrations",
            new { Type = "Renew", DurationMonths = 1, PaymentPreference = "Online", sample.TicketCode });
        submit.StatusCode.ShouldBe(HttpStatusCode.Created, await submit.Content.ReadAsStringAsync());
        var code = (await submit.JsonAsync()).GetProperty("requestCode").GetString()!;

        using var pay = await client.PostAsync($"/api/v1/portal/registrations/{code}/pay");
        pay.StatusCode.ShouldBe(HttpStatusCode.OK, await pay.Content.ReadAsStringAsync());
        var info = await pay.JsonAsync();
        info.GetProperty("qrImage").GetString()!.ShouldStartWith("data:image/svg+xml");
        return (client, code, info.GetProperty("orderCode").GetInt64(), info.GetProperty("amount").GetDecimal(), sample.TicketId);
    }

    private async Task<HttpResponseMessage> PostWebhookAsync(string payload)
    {
        using var http = factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { BaseAddress = SmartPsClient.BaseAddress });
        return await http.PostAsync(new Uri("/api/payment/webhook", UriKind.Relative), new StringContent(payload, Encoding.UTF8, "application/json"));
    }

    private static async Task<string> StatusAsync(SmartPsClient client, string code)
        => (await (await client.GetAsync($"/api/v1/portal/registrations/{code}")).JsonAsync()).GetProperty("status").GetString()!;

    [Fact]
    public async Task A_valid_webhook_completes_the_application_once_and_rejects_forgeries()
    {
        // Cổng chưa báo đã trả: chỉ webhook mới được ghi nhận tiền
        factory.Gateway.CustomVerifyResult = new PaymentGatewayVerifyResult { Success = true, IsPaid = false };
        try
        {
            var (client, code, orderCode, amount, ticketId) = await AwaitingOnlinePaymentAsync();
            var description = code.Replace("-", "", StringComparison.Ordinal);

            using (var forged = await PostWebhookAsync(factory.Gateway.CreateSignedWebhookPayload(orderCode, amount, description, corruptSignature: true)))
            {
                forged.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            }

            using (var wrongAmount = await PostWebhookAsync(factory.Gateway.CreateSignedWebhookPayload(orderCode, amount - 1000, description)))
            {
                wrongAmount.StatusCode.ShouldBe(HttpStatusCode.OK);
            }

            (await StatusAsync(client, code)).ShouldBe("AwaitingPayment");

            var valid = factory.Gateway.CreateSignedWebhookPayload(orderCode, amount, description);
            (await PostWebhookAsync(valid)).StatusCode.ShouldBe(HttpStatusCode.OK);
            (await PostWebhookAsync(valid)).StatusCode.ShouldBe(HttpStatusCode.OK);

            (await StatusAsync(client, code)).ShouldBe("Completed");
            await using var db = factory.CreateDbContext();
            (await db.MonthlyTicketHistories.CountAsync(h => h.TicketId == ticketId && h.Action == TicketHistoryAction.Renew)).ShouldBe(1);
            var payment = await db.TicketPayments.SingleAsync(p => p.OrderCode == orderCode);
            payment.Method.ShouldBe(PaymentMethod.VietQR);
            payment.Status.ShouldBe(SmartPS.Models.Payment.PaymentStatus.Paid);
            client.Dispose();
        }
        finally
        {
            factory.Gateway.CustomVerifyResult = null;
        }
    }

    [Fact]
    public async Task Polling_reconciles_with_the_gateway_when_the_webhook_is_missed()
    {
        var (client, code, _, _, _) = await AwaitingOnlinePaymentAsync();

        // Cổng giả lập (không giao diện) báo đã thanh toán đúng số tiền khi được hỏi lại
        var status = await (await client.GetAsync($"/api/v1/portal/registrations/{code}/payment")).JsonAsync();

        status.GetProperty("status").GetString().ShouldBe("Paid");
        status.GetProperty("requestStatus").GetString().ShouldBe("Completed");
        client.Dispose();
    }

    [Fact]
    public async Task Public_config_announces_online_payments()
    {
        using var client = factory.CreateSmartPsClient();
        var config = await (await client.GetAsync("/api/v1/public/config")).JsonAsync();
        config.GetProperty("onlinePaymentsEnabled").GetBoolean().ShouldBeTrue();
    }
}

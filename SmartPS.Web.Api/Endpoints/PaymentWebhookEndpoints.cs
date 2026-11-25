using SmartPS.Services.Payment;
using SmartPS.Web.Application.Features.Registrations;

namespace SmartPS.Web.Api.Endpoints;

/// <summary>
/// Webhook PayOS (PLAN 4.7, SEC-50..56) – nằm ngoài nhóm /api/v1 vì cổng thanh toán không có cookie/token XSRF;
/// thay vào đó mọi yêu cầu phải có chữ ký HMAC hợp lệ. Ẩn danh có chủ đích, vẫn chịu rate limit toàn cục theo IP.
/// Đơn hàng vé tháng xử lý ở <see cref="OnlineTicketPayments"/>, còn lại chuyển cho luồng thanh toán lượt gửi của Core.
/// </summary>
internal static class PaymentWebhookEndpoints
{
    private const int MaxPayloadChars = 64 * 1024;

    public static void MapPaymentWebhook(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/payment/webhook", async (HttpContext context, OnlineTicketPayments tickets, IPaymentService sessions,
                IPaymentGateway gateway, CancellationToken ct) =>
            {
                if (context.Request.ContentLength is > MaxPayloadChars)
                {
                    return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
                }

                using var reader = new StreamReader(context.Request.Body);
                var buffer = new char[MaxPayloadChars + 1];
                var read = await reader.ReadBlockAsync(buffer, ct);
                if (read > MaxPayloadChars)
                {
                    return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
                }

                var payload = new string(buffer, 0, read);
                var ticket = await tickets.HandleWebhookAsync(payload, ct);
                if (ticket.Handled)
                {
                    return Results.Json(new { success = ticket.StatusCode == StatusCodes.Status200OK }, statusCode: ticket.StatusCode);
                }

                var session = await sessions.ProcessWebhookAsync(payload, null, gateway.ProviderName, ct);
                return Results.Json(new { success = session.Accepted }, statusCode: session.HttpStatusCode);
            })
            .AllowAnonymous()
            .WithName("PaymentWebhook")
            .ExcludeFromDescription();
    }
}

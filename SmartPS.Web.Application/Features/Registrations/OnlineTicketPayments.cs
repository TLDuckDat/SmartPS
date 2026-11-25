using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using SmartPS.Constants;
using SmartPS.Data;
using SmartPS.Models.Audit;
using SmartPS.Models.Parking;
using SmartPS.Models.Payment;
using SmartPS.Models.Portal;
using SmartPS.Services.Audit;
using SmartPS.Services.Payment;
using SmartPS.Web.Application.Abstractions;
using SmartPS.Web.Application.Common.Results;
using SmartPS.Web.Application.Features.Auth.Customer;

namespace SmartPS.Web.Application.Features.Registrations;

/// <summary>Thông tin để khách quét VietQR / mở trang thanh toán; <see cref="QrImage"/> là SVG dạng data URI.</summary>
public sealed record OnlinePaymentInfo(
    long OrderCode, decimal Amount, PaymentStatus Status, RegistrationStatus RequestStatus, string? QrImage, string? CheckoutUrl,
    DateTime? ExpiresAt);

/// <summary>Kết quả xử lý webhook: <see cref="Handled"/> false nghĩa là không phải thanh toán vé tháng (chuyển cho luồng lượt gửi).</summary>
public sealed record TicketWebhookResult(bool Handled, int StatusCode, string Message);

/// <summary>
/// Thanh toán online vé tháng qua <see cref="IPaymentGateway"/> (PayOS, dev dùng Mock) – PLAN 4.6/4.7, SEC-50..56.
/// Chỉ hoạt động khi bật <c>Payments:OnlineEnabled</c>. Tiền về được xác nhận bằng webhook có chữ ký hoặc đối soát với cổng;
/// xử lý idempotent theo <see cref="TicketPayment.OrderCode"/>, đối chiếu đúng số tiền, cấp vé trong một audited transaction.
/// </summary>
public sealed class OnlineTicketPayments(
    IDbContextFactory<SmartPsDbContext> dbFactory,
    IPaymentGateway gateway,
    IPaymentAvailability availability,
    IQrCodeRenderer qr,
    IAuditService audit,
    IEmailSender email,
    TimeProvider clock)
{
    private static readonly Error Unavailable = Error.NotFound("Payment.OnlineUnavailable", "Online payment is not available.");

    /// <summary>Tạo (hoặc dùng lại) giao dịch đang chờ cho đơn đã duyệt của chính khách.</summary>
    public async Task<Result<OnlinePaymentInfo>> StartAsync(int accountId, string requestCode, CancellationToken ct)
    {
        if (!availability.OnlineEnabled)
        {
            return Unavailable;
        }

        var now = clock.GetUtcNow().UtcDateTime;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var request = await db.RegistrationRequests.AsNoTracking()
            .FirstOrDefaultAsync(r => r.CustomerAccountId == accountId && r.RequestCode == requestCode, ct);
        if (request is null)
        {
            return RegistrationErrors.NotFoundError();
        }

        if (request.Status != RegistrationStatus.AwaitingPayment || request.ExpiresAt <= now || request.QuotedAmount <= 0)
        {
            return RegistrationErrors.Transition();
        }

        var payment = await db.TicketPayments
            .Where(p => p.RequestId == request.RequestId && p.Status == PaymentStatus.Pending)
            .OrderByDescending(p => p.CreatedAt)
            .FirstOrDefaultAsync(ct);
        PaymentGatewayCreateResult? created = null;
        if (payment is null)
        {
            payment = new TicketPayment
            {
                RequestId = request.RequestId,
                OrderCode = NewOrderCode(),
                Amount = request.QuotedAmount,
                Status = PaymentStatus.Pending,
                Method = PaymentMethod.VietQR,
                CreatedAt = now,
                UpdatedAt = now,
            };
            created = await gateway.CreatePaymentAsync(new PaymentGatewayCreateRequest
            {
                TransactionReference = request.RequestCode,
                OrderCode = payment.OrderCode,
                Amount = payment.Amount,
                Description = request.RequestCode.Replace("-", string.Empty, StringComparison.Ordinal),
            }, ct);
            if (!created.Success)
            {
                return new Error("Payment.GatewayFailed", "The payment could not be created. Please try again or pay at the counter.", ErrorType.Unexpected);
            }

            payment.GatewayReference = created.GatewayTransactionId;
            db.TicketPayments.Add(payment);
            await db.SaveChangesAsync(ct);
        }

        // Mã QR không lưu (tạo lại từ cổng khi cần) – chỉ trả cho lần mở đầu; lần sau khách dùng trang thanh toán của cổng
        var payload = created?.QrCodePayload;
        return new OnlinePaymentInfo(payment.OrderCode, payment.Amount, payment.Status, request.Status,
            payload is null ? null : qr.ToSvgDataUri(payload), created?.CheckoutUrl, request.ExpiresAt);
    }

    /// <summary>Khách theo dõi trạng thái; giao dịch còn chờ thì hỏi lại cổng (đối soát chủ động).</summary>
    public async Task<Result<OnlinePaymentInfo>> GetStatusAsync(int accountId, string requestCode, CancellationToken ct)
    {
        if (!availability.OnlineEnabled)
        {
            return Unavailable;
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var payment = await db.TicketPayments.AsNoTracking()
            .Where(p => p.Request!.CustomerAccountId == accountId && p.Request.RequestCode == requestCode && p.Method == PaymentMethod.VietQR)
            .OrderByDescending(p => p.CreatedAt)
            .FirstOrDefaultAsync(ct);
        if (payment is null)
        {
            return RegistrationErrors.NotFoundError();
        }

        if (payment.Status == PaymentStatus.Pending)
        {
            await ReconcileAsync(payment.TicketPaymentId, ct);
        }

        var current = await db.TicketPayments.AsNoTracking().Include(p => p.Request)
            .FirstAsync(p => p.TicketPaymentId == payment.TicketPaymentId, ct);
        return new OnlinePaymentInfo(current.OrderCode, current.Amount, current.Status, current.Request!.Status, null, null, current.Request.ExpiresAt);
    }

    /// <summary>Job nền: đối soát các giao dịch còn chờ (phòng webhook bị lỡ).</summary>
    public async Task<int> ReconcilePendingAsync(CancellationToken ct)
    {
        if (!availability.OnlineEnabled)
        {
            return 0;
        }

        var now = clock.GetUtcNow().UtcDateTime;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var pending = await db.TicketPayments.AsNoTracking()
            .Where(p => p.Status == PaymentStatus.Pending && p.CreatedAt < now.AddMinutes(-1))
            .Select(p => p.TicketPaymentId)
            .ToListAsync(ct);
        var settled = 0;
        foreach (var id in pending)
        {
            settled += await ReconcileAsync(id, ct) ? 1 : 0;
        }

        return settled;
    }

    /// <summary>Webhook PayOS (SEC-50..56): chữ ký hợp lệ, đúng mã đơn hàng vé tháng, đúng số tiền; gửi lại nhiều lần vẫn an toàn.</summary>
    public async Task<TicketWebhookResult> HandleWebhookAsync(string payload, CancellationToken ct)
    {
        var parsed = gateway.ParseWebhook(payload);
        if (!parsed.Success || !long.TryParse(parsed.GatewayOrderCode, NumberStyles.None, CultureInfo.InvariantCulture, out var orderCode))
        {
            return new TicketWebhookResult(false, 400, "Unrecognised payload.");
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var paymentId = await db.TicketPayments.Where(p => p.OrderCode == orderCode).Select(p => (int?)p.TicketPaymentId).FirstOrDefaultAsync(ct);
        if (paymentId is null)
        {
            return new TicketWebhookResult(false, 404, "Not a monthly pass payment.");
        }

        if (!await gateway.VerifyWebhookSignatureAsync(payload, parsed.Signature ?? string.Empty, ct))
        {
            await audit.LogAsync(new AuditEntry(AuditActions.RegistrationPaid, AuditOutcome.Failed, "TicketPayment",
                paymentId.Value.ToString(CultureInfo.InvariantCulture), new { Reason = "InvalidSignature" }, RegistrationAudit.System), ct);
            return new TicketWebhookResult(true, 401, "Invalid signature.");
        }

        if (!parsed.ProviderReportsSuccess)
        {
            return new TicketWebhookResult(true, 200, "Provider reported a non-successful payment.");
        }

        var outcome = await SettleAsync(paymentId.Value, parsed.Amount, parsed.GatewayTransactionId, ct);
        return new TicketWebhookResult(true, 200, outcome);
    }

    private async Task<bool> ReconcileAsync(int paymentId, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var payment = await db.TicketPayments.AsNoTracking().Include(p => p.Request)
            .FirstAsync(p => p.TicketPaymentId == paymentId, ct);
        var verified = await gateway.VerifyPaymentAsync(new PaymentGatewayVerifyRequest
        {
            TransactionReference = payment.Request!.RequestCode,
            ExpectedAmount = payment.Amount,
            GatewayOrderCode = payment.OrderCode.ToString(CultureInfo.InvariantCulture),
            GatewayTransactionId = payment.GatewayReference,
        }, ct);
        return verified is { Success: true, IsPaid: true }
            && await SettleAsync(paymentId, verified.Amount ?? 0m, verified.GatewayTransactionId, ct) == "Settled";
    }

    /// <summary>Ghi nhận tiền về và cấp vé; idempotent – giao dịch đã Paid thì bỏ qua.</summary>
    private async Task<string> SettleAsync(int paymentId, decimal amount, string? gatewayTransactionId, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        RegistrationRequest request;
        await using (var tx = await audit.BeginAuditedTransactionAsync(db, IsolationLevel.ReadCommitted, ct))
        {
            var payment = await db.TicketPayments.Include(p => p.Request).ThenInclude(r => r!.CustomerAccount)
                .FirstAsync(p => p.TicketPaymentId == paymentId, ct);
            request = payment.Request!;
            if (payment.Status == PaymentStatus.Paid)
            {
                return "Duplicate";
            }

            // Số tiền phải khớp tuyệt đối với giá đã chốt (SEC-53)
            if (amount != payment.Amount)
            {
                await audit.AppendAsync(db, RegistrationAudit.Entry(AuditActions.RegistrationPaid, request, RegistrationAudit.System,
                    new { Reason = "AmountMismatch", Expected = payment.Amount, Received = amount }) with { Outcome = AuditOutcome.Failed }, ct);
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                return "AmountMismatch";
            }

            payment.Status = PaymentStatus.Paid;
            payment.PaidAt = now;
            payment.UpdatedAt = now;
            payment.GatewayReference ??= gatewayTransactionId;
            await audit.AppendAsync(db, RegistrationAudit.Entry(AuditActions.RegistrationPaid, request, RegistrationAudit.System,
                new { Method = "VietQR", payment.Amount, payment.OrderCode }), ct);

            if (request.MarkPaidOnline(payment.CreatedAt, now) is null)
            {
                var (_, error) = await RegistrationCompletion.CompleteAsync(db, audit, request, null, PaymentMethod.VietQR, RegistrationAudit.System, now, ct);
                if (error is not null)
                {
                    // Đã nhận tiền nhưng điều kiện cấp vé không còn (vd xe vừa vào danh sách đen): giữ Paid để nhân viên xử lý/hoàn tiền
                    await audit.AppendAsync(db, RegistrationAudit.Entry(AuditActions.RegistrationCompleted, request, RegistrationAudit.System,
                        new { Reason = error, RequiresStaffAction = true }) with { Outcome = AuditOutcome.Failed }, ct);
                }
            }
            else
            {
                await audit.AppendAsync(db, RegistrationAudit.Entry(AuditActions.RegistrationCompleted, request, RegistrationAudit.System,
                    new { Reason = "RequestNotAwaitingPayment", RequiresStaffAction = true }) with { Outcome = AuditOutcome.Failed }, ct);
            }

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        if (request.Status == RegistrationStatus.Completed && request.CustomerAccount is { NotifyByEmail: true } account)
        {
            await email.SendAsync(CustomerEmails.RegistrationUpdate(account.Email, request.RequestCode, "Completed", account.PreferredLanguage), ct);
        }

        return "Settled";
    }

    /// <summary>Mã đơn hàng ngẫu nhiên an toàn (SEC-55), ≤ 15 chữ số, tiền tố 8 để khác mã thu tại quầy và lượt gửi.</summary>
    private static long NewOrderCode() => 800_000_000_000_000 + RandomNumberGenerator.GetInt32(0, int.MaxValue) * 10_000L
        + RandomNumberGenerator.GetInt32(0, 10_000);
}

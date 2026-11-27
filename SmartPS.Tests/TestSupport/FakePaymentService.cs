using SmartPS.DTOs.Payment;
using SmartPS.Models.Payment;
using SmartPS.Services.Payment;

namespace SmartPS.Tests.TestSupport;

/// <summary>Payment service for ViewModel tests: only history, details and manual refund are supported.</summary>
public sealed class FakePaymentService : IPaymentService
{
    public List<PaymentHistoryItem> History { get; } = new();

    public Dictionary<int, PaymentDetailsResult> Details { get; } = new();

    public List<PaymentHistoryFilterRequest?> HistoryRequests { get; } = new();

    public List<(int PaymentId, string? Reason, int ActorUserId)> RefundCalls { get; } = new();

    public PaymentStatusResult RefundResult { get; set; } = new() { Success = true };

    public Task<List<PaymentHistoryItem>> GetPaymentHistoryAsync(PaymentHistoryFilterRequest? filter = null, CancellationToken cancellationToken = default)
    {
        HistoryRequests.Add(filter);
        return Task.FromResult(History.ToList());
    }

    /// <summary>When set, <see cref="GetPaymentDetailsAsync"/> throws it (the details modal must then show an error, not open empty).</summary>
    public Exception? DetailsFailure { get; set; }

    public Task<PaymentDetailsResult?> GetPaymentDetailsAsync(int paymentId, CancellationToken cancellationToken = default)
        => DetailsFailure is not null ? Task.FromException<PaymentDetailsResult?>(DetailsFailure) : Task.FromResult(Details.TryGetValue(paymentId, out var d) ? d : null);

    public Task<PaymentStatusResult> ConfirmManualRefundAsync(int paymentId, string? reason = null, int actorUserId = 0, CancellationToken cancellationToken = default)
    {
        RefundCalls.Add((paymentId, reason, actorUserId));
        return Task.FromResult(RefundResult);
    }

    public Task<PaymentCreationResult> CreatePaymentAsync(CreatePaymentRequest request, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    public Task<PaymentStatusResult> GetPaymentStatusAsync(int paymentId, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    public Task<PaymentStatusResult> RefreshFromGatewayAsync(int paymentId, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    public Task<PaymentStatusResult> CancelPaymentAsync(int paymentId, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    public Task<PaymentStatusResult> ConfirmPaymentReceivedAsync(int paymentId, int actorUserId = 0, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    public Task<WebhookProcessResult> ProcessWebhookAsync(string rawPayload, string? signature, string provider, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();
}

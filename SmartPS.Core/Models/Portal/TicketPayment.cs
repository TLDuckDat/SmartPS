using SmartPS.Models.Auth;
using SmartPS.Models.Parking;
using SmartPS.Models.Payment;

namespace SmartPS.Models.Portal;

/// <summary>
/// Thanh toán của đơn vé tháng online (DATA-MODEL.md §2.7) – tách khỏi bảng Payments của lượt gửi.
/// Thu tại quầy: <see cref="Method"/> = Cash, có người xác nhận và ca trực; online (PayOS) bật sau bằng cờ
/// <c>Payments:OnlineEnabled</c>.
/// </summary>
public class TicketPayment
{
    public int TicketPaymentId { get; set; }

    public int RequestId { get; set; }
    public RegistrationRequest? Request { get; set; }

    /// <summary>Mã đơn hàng ngẫu nhiên an toàn, duy nhất (SEC-55).</summary>
    public long OrderCode { get; set; }

    public decimal Amount { get; set; }
    public PaymentStatus Status { get; set; } = PaymentStatus.Created;
    public PaymentMethod Method { get; set; }

    public string? GatewayReference { get; set; }

    public int? ConfirmedByUserId { get; set; }
    public User? ConfirmedByUser { get; set; }

    /// <summary>Ca trực ghi nhận tiền mặt (giao dịch tài chính của ca).</summary>
    public int? ShiftId { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime? PaidAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public byte[] RowVersion { get; set; } = [];
}

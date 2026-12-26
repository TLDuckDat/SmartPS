using SmartPS.Models.Auth;
using SmartPS.Models.Parking;

namespace SmartPS.Models.Portal;

public enum RegistrationType : byte
{
    /// <summary>Tài khoản chưa liên kết hồ sơ: tạo khách + xe + vé khi hoàn tất.</summary>
    NewCustomer = 0,
    /// <summary>Khách đã liên kết: vé mới cho một xe (xe có sẵn hoặc biển số mới).</summary>
    NewTicket = 1,
    Renew = 2,
    ChangePlate = 3,
}

public enum RegistrationStatus : byte
{
    Submitted = 0,
    UnderReview = 1,
    NeedsMoreInfo = 2,
    AwaitingPayment = 3,
    Paid = 4,
    Completed = 5,
    Rejected = 6,
    Cancelled = 7,
    Expired = 8,
}

public enum PaymentPreference : byte
{
    AtCounter = 0,
    Online = 1,
    Deferred = 2,
}

/// <summary>
/// Đơn đăng ký/gia hạn vé tháng gửi từ cổng khách (DATA-MODEL.md §2.5). Trạng thái chỉ đổi qua các phương thức
/// bên dưới (máy trạng thái DATA-MODEL §3); phương thức trả mã lỗi khi chuyển không hợp lệ, null khi thành công.
/// Giá được chốt lúc gửi đơn (<see cref="QuotedAmount"/>) – đổi bảng giá sau đó không ảnh hưởng đơn đã gửi.
/// </summary>
public class RegistrationRequest
{
    public const string InvalidTransition = "Registration.InvalidTransition";

    public int RequestId { get; set; }

    /// <summary>DK-yyMMdd-0001, cấp trong giao dịch có khoá nhật ký.</summary>
    public string RequestCode { get; set; } = string.Empty;

    public Guid PublicId { get; set; } = Guid.CreateVersion7();

    public int CustomerAccountId { get; set; }
    public CustomerAccount? CustomerAccount { get; set; }

    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }

    public RegistrationType Type { get; set; }
    public RegistrationStatus Status { get; private set; } = RegistrationStatus.Submitted;

    // ---- Thông tin khai báo (khách mới) ----
    public string? ApplicantFullName { get; set; }
    public string? ApplicantPhone { get; set; }
    public byte[]? IdentityCardEncrypted { get; set; }
    public byte[]? IdentityCardHash { get; set; }
    public string? IdentityCardLast4 { get; set; }
    public string? ApartmentCode { get; set; }

    // ---- Xe và vé ----
    public string LicensePlate { get; set; } = string.Empty;
    public int VehicleTypeId { get; set; }
    public VehicleType? VehicleType { get; set; }
    public int? VehicleId { get; set; }
    public int? ExistingTicketId { get; set; }
    public MonthlyTicket? ExistingTicket { get; set; }
    public int DurationMonths { get; set; }

    /// <summary>Phiên bản bảng giá đang áp dụng lúc gửi đơn (null nếu bảng giá chưa từng được lưu phiên bản).</summary>
    public int? PricingPolicyVersionId { get; set; }
    public bool IsWaitlisted { get; set; }
    public string? PriceGroup { get; set; }
    public int AppliedPercent { get; set; } = 100;
    public int? QuotaHouseholdId { get; set; }
    public decimal QuotedAmount { get; set; }
    public PaymentPreference PaymentPreference { get; set; } = PaymentPreference.AtCounter;
    public string? CustomerNote { get; set; }

    // ---- Duyệt ----
    public int? ReviewedByUserId { get; private set; }
    public User? ReviewedByUser { get; set; }
    public DateTime? ReviewedAt { get; private set; }
    public string? ReviewNote { get; private set; }
    public string? RejectReasonCode { get; private set; }
    public bool AutoApproved { get; private set; }

    public int? ResultTicketId { get; private set; }

    public DateTime SubmittedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    /// <summary>Hạn thanh toán (sau khi duyệt); quá hạn thì job nền chuyển sang Expired.</summary>
    public DateTime? ExpiresAt { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    public bool IsOpen => Status is RegistrationStatus.Submitted or RegistrationStatus.UnderReview
        or RegistrationStatus.NeedsMoreInfo or RegistrationStatus.AwaitingPayment or RegistrationStatus.Paid;

    public string? StartReview(int userId, DateTime now)
        => Move(now, RegistrationStatus.UnderReview, [RegistrationStatus.Submitted], () => ReviewedByUserId = userId);

    public string? Approve(int userId, DateTime now, TimeSpan paymentHold, string? note)
        => Move(now, RegistrationStatus.AwaitingPayment, [RegistrationStatus.Submitted, RegistrationStatus.UnderReview], () =>
        {
            ReviewedByUserId = userId;
            ReviewedAt = now;
            ReviewNote = note;
            ExpiresAt = now + paymentHold;
        });

    /// <summary>Tự duyệt chỉ áp dụng cho gia hạn (Q7); điều kiện nghiệp vụ do nơi gọi kiểm tra trước.</summary>
    public string? AutoApprove(DateTime now, TimeSpan paymentHold)
        => Type != RegistrationType.Renew
            ? InvalidTransition
            : Move(now, RegistrationStatus.AwaitingPayment, [RegistrationStatus.Submitted], () =>
            {
                AutoApproved = true;
                ReviewedAt = now;
                ExpiresAt = now + paymentHold;
            });

    public string? RequestMoreInfo(int userId, DateTime now, string note)
        => Move(now, RegistrationStatus.NeedsMoreInfo, [RegistrationStatus.Submitted, RegistrationStatus.UnderReview], () =>
        {
            ReviewedByUserId = userId;
            ReviewedAt = now;
            ReviewNote = note;
        });

    public string? Resubmit(DateTime now, string? note)
        => Move(now, RegistrationStatus.Submitted, [RegistrationStatus.NeedsMoreInfo], () =>
        {
            CustomerNote = note ?? CustomerNote;
            SubmittedAt = now;
        });

    public string? Reject(int userId, DateTime now, string reasonCode, string? note)
        => Move(now, RegistrationStatus.Rejected,
            [RegistrationStatus.Submitted, RegistrationStatus.UnderReview, RegistrationStatus.NeedsMoreInfo], () =>
            {
                ReviewedByUserId = userId;
                ReviewedAt = now;
                RejectReasonCode = reasonCode;
                ReviewNote = note;
            });

    /// <summary>Khách huỷ: được phép tới trước khi đã thanh toán.</summary>
    public string? Cancel(DateTime now)
        => Move(now, RegistrationStatus.Cancelled,
            [RegistrationStatus.Submitted, RegistrationStatus.UnderReview, RegistrationStatus.NeedsMoreInfo, RegistrationStatus.AwaitingPayment]);

    public string? MarkPaid(DateTime now)
        => ExpiresAt is { } expires && now >= expires
            ? InvalidTransition
            : Move(now, RegistrationStatus.Paid, [RegistrationStatus.AwaitingPayment]);

    /// <summary>
    /// Tiền online về (webhook/đối soát): hợp lệ nếu khách đã mở giao dịch trong hạn giữ chỗ, kể cả khi ngân hàng báo về
    /// sau hạn (khách không chịu thiệt vì độ trễ của ngân hàng).
    /// </summary>
    public string? MarkPaidOnline(DateTime initiatedAt, DateTime now)
        => ExpiresAt is { } expires && initiatedAt >= expires
            ? InvalidTransition
            : Move(now, RegistrationStatus.Paid, [RegistrationStatus.AwaitingPayment]);

    public string? Complete(int ticketId, DateTime now)
        => Move(now, RegistrationStatus.Completed, [RegistrationStatus.Paid], () => ResultTicketId = ticketId);

    public string? Expire(DateTime now)
        => ExpiresAt is { } expires && now >= expires
            ? Move(now, RegistrationStatus.Expired, [RegistrationStatus.AwaitingPayment])
            : InvalidTransition;

    private string? Move(DateTime now, RegistrationStatus target, RegistrationStatus[] allowedFrom, Action? apply = null)
    {
        if (Array.IndexOf(allowedFrom, Status) < 0)
        {
            return InvalidTransition;
        }

        apply?.Invoke();
        Status = target;
        UpdatedAt = now;
        return null;
    }
}

namespace SmartPS.Models.Portal;

/// <summary>Loại thông báo trong cổng khách; nội dung hiển thị do giao diện dịch theo loại (vi/en/ja).</summary>
public enum NotificationType : byte
{
    ProfileLinked = 0,
    PasswordChanged = 1,
    EmailChanged = 2,
    SessionsRevoked = 3,
    TicketExpiring = 4,
    RegistrationApproved = 5,
    RegistrationRejected = 6,
    RegistrationNeedsInfo = 7,
    RegistrationCompleted = 8,
    RegistrationExpired = 9,
}

/// <summary>
/// Thông báo trong cổng khách (DATA-MODEL.md §2.4). <see cref="Data"/> là JSON nhỏ chứa tham số hiển thị
/// (vd mã vé, ngày hết hạn) – không bao giờ chứa CCCD, mật khẩu hay mã OTP.
/// </summary>
public class CustomerNotification
{
    public long NotificationId { get; set; }

    public int CustomerAccountId { get; set; }
    public CustomerAccount? CustomerAccount { get; set; }

    public NotificationType Type { get; set; }

    public string? Data { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime? ReadAt { get; set; }
}

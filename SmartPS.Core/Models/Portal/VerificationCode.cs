namespace SmartPS.Models.Portal;

public enum VerificationPurpose : byte
{
    Register = 0,
    ResetPassword = 1,
    ChangeEmail = 2,
}

public enum MessageChannel : byte
{
    Email = 0,
}

/// <summary>
/// Mã OTP một lần (SECURITY.md SEC-19): chỉ lưu HMAC của mã, hết hạn sau 5 phút, tối đa 5 lần nhập sai,
/// dùng đúng một lần và chỉ cho đúng mục đích.
/// </summary>
public class VerificationCode
{
    public long VerificationCodeId { get; set; }

    public VerificationPurpose Purpose { get; set; }

    public MessageChannel Channel { get; set; } = MessageChannel.Email;

    /// <summary>Email đã chuẩn hoá nhận mã.</summary>
    public string Target { get; set; } = string.Empty;

    public byte[] CodeHash { get; set; } = [];

    public DateTime ExpiresAt { get; set; }

    public DateTime? ConsumedAt { get; set; }

    public byte Attempts { get; set; }

    public string? CreatedIp { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public enum OutboundMessageStatus : byte
{
    Sent = 0,
    Failed = 1,
    Skipped = 2,
}

/// <summary>Nhật ký tin đã gửi (không chứa nội dung/mã OTP) – dùng cho hạn mức gửi và tra soát lỗi.</summary>
public class OutboundMessage
{
    public long OutboundMessageId { get; set; }

    public MessageChannel Channel { get; set; } = MessageChannel.Email;

    public string TemplateKey { get; set; } = string.Empty;

    /// <summary>Địa chỉ nhận đã che, vd "n***@gmail.com".</summary>
    public string TargetMasked { get; set; } = string.Empty;

    public OutboundMessageStatus Status { get; set; }

    public string? Error { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

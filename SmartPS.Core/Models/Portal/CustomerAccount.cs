using SmartPS.Models.Parking;

namespace SmartPS.Models.Portal;

public enum CustomerAccountStatus : byte
{
    /// <summary>Đã đăng ký, chưa xác minh email.</summary>
    PendingVerification = 0,
    Active = 1,
    Locked = 2,
    Disabled = 3,
}

/// <summary>
/// Tài khoản đăng nhập cổng khách hàng (DATA-MODEL.md §2.1) – tách khỏi bảng Users của nhân viên.
/// Email là định danh đăng nhập (ADR-015); hồ sơ <see cref="Customer"/> chỉ được liên kết sau khi khách chứng minh
/// chính chủ (số CCCD đầy đủ hoặc biển số xe đã đăng ký).
/// </summary>
public class CustomerAccount
{
    public int CustomerAccountId { get; set; }

    /// <summary>Định danh công khai không đoán được (SEC-25).</summary>
    public Guid PublicId { get; set; } = Guid.CreateVersion7();

    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }

    /// <summary>Email đã chuẩn hoá (chữ thường) – định danh đăng nhập.</summary>
    public string Email { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;

    /// <summary>SĐT liên hệ (chưa xác minh) – chỉ dùng để gợi ý hồ sơ, không đủ để liên kết.</summary>
    public string ContactPhone { get; set; } = string.Empty;

    public string PasswordHash { get; set; } = string.Empty;

    public CustomerAccountStatus Status { get; set; } = CustomerAccountStatus.PendingVerification;

    public DateTime? EmailVerifiedAt { get; set; }

    public int FailedLoginCount { get; set; }
    public DateTime? LockoutEndUtc { get; set; }
    public byte LockoutLevel { get; set; }

    /// <summary>Số lần chứng minh chính chủ sai; đủ 5 lần thì tạm khoá liên kết 24 giờ.</summary>
    public int LinkFailedCount { get; set; }
    public DateTime? LinkLockedUntil { get; set; }

    public string SecurityStamp { get; set; } = Guid.NewGuid().ToString("N");

    public string PreferredLanguage { get; set; } = "vi";

    public bool NotifyByEmail { get; set; } = true;

    /// <summary>Phiên bản chính sách quyền riêng tư khách đã đồng ý (NĐ 13/2023, SEC-80).</summary>
    public string ConsentVersion { get; set; } = string.Empty;
    public DateTime ConsentAt { get; set; }

    public DateTime? LastLoginAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public byte[] RowVersion { get; set; } = [];
}

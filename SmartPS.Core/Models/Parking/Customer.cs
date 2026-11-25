using SmartPS.Services.Security;

namespace SmartPS.Models.Parking;

public class Customer
{
    public int CustomerId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string PhoneNumber { get; set; } = string.Empty;
    public string? Email { get; set; }

    // ---- CCCD/CMND: chỉ lưu dạng mã hoá (ADR-012, ADR-017) ----

    /// <summary>Bản mã CCCD (mã hoá lai AES-GCM + RSA); chỉ máy chủ có khoá bí mật mới giải mã được.</summary>
    public byte[]? IdentityCardEncrypted { get; set; }

    /// <summary>HMAC-SHA256 của số CCCD đã chuẩn hoá – dùng để tìm kiếm khớp đủ số mà không cần giải mã.</summary>
    public byte[]? IdentityCardHash { get; set; }

    /// <summary>4 số cuối để hiển thị dạng che.</summary>
    public string? IdentityCardLast4 { get; set; }

    /// <summary>
    /// Cột cũ lưu CCCD dạng rõ: chỉ còn để <see cref="IdentityCardMigration"/> mã hoá dữ liệu cũ rồi đặt null.
    /// Không bao giờ ghi giá trị mới vào đây.
    /// </summary>
    public string? LegacyIdentityCard { get; set; }

    public bool HasIdentityCard => IdentityCardHash is not null;

    public void SetIdentityCard(ProtectedIdentityCard? value)
    {
        IdentityCardEncrypted = value?.Encrypted;
        IdentityCardHash = value?.Hash;
        IdentityCardLast4 = value?.Last4;
    }
    public CustomerType Type { get; set; } = CustomerType.External;
    
    public int? HouseholdId { get; set; }
    public Household? Household { get; set; }
    
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }

    public ICollection<MonthlyTicket> MonthlyTickets { get; set; } = new List<MonthlyTicket>();
    public ICollection<ParkingSession> ParkingSessions { get; set; } = new List<ParkingSession>();
}

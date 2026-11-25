namespace SmartPS.Models.Auth;

/// <summary>
/// Xác thực hai lớp TOTP của tài khoản nhân viên trên web (SECURITY.md SEC-17): bắt buộc với Admin và Manager.
/// </summary>
public class UserMfa
{
    public int UserId { get; set; }

    public User User { get; set; } = null!;

    /// <summary>Secret TOTP đã mã hoá bằng ASP.NET Data Protection; không bao giờ lưu dạng rõ.</summary>
    public string SecretProtected { get; set; } = string.Empty;

    /// <summary>Thời điểm bật (đã xác minh mã đầu tiên); null = mới tạo secret, chưa kích hoạt.</summary>
    public DateTime? EnabledAt { get; set; }

    /// <summary>Bước thời gian TOTP đã dùng gần nhất, chống dùng lại cùng một mã.</summary>
    public long LastUsedTimeStep { get; set; }

    /// <summary>JSON mảng hash SHA-256 của mã khôi phục chưa dùng.</summary>
    public string RecoveryCodeHashes { get; set; } = "[]";

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

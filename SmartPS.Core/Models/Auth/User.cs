namespace SmartPS.Models.Auth;

public class User
{
    public int UserId { get; set; }

    public string Username { get; set; } = string.Empty;

    public string PasswordHash { get; set; } = string.Empty;

    public string FullName { get; set; } = string.Empty;

    public string? PhoneNumber { get; set; }

    public string? Email { get; set; }

    public bool IsActive { get; set; } = true;

    // ---- Bảo mật đăng nhập web (docs/web/SECURITY.md SEC-04, SEC-13) ----

    /// <summary>Số lần đăng nhập web sai liên tiếp; về 0 khi đăng nhập đúng.</summary>
    public int FailedLoginCount { get; set; }

    /// <summary>Khoá đăng nhập web tới thời điểm này (UTC); null = không khoá.</summary>
    public DateTime? LockoutEndUtc { get; set; }

    /// <summary>Số lần đã bị khoá liên tiếp, dùng để tăng dần thời gian khoá (15 → 30 → 60 phút).</summary>
    public byte LockoutLevel { get; set; }

    /// <summary>Giá trị ngẫu nhiên đổi khi đổi mật khẩu/khoá/đổi quyền: phiên web cũ chứa giá trị khác sẽ bị huỷ.</summary>
    public string SecurityStamp { get; set; } = Guid.NewGuid().ToString("N");

    public DateTime? PasswordChangedAt { get; set; }

    public DateTime? LastWebLoginAt { get; set; }

    public UserMfa? Mfa { get; set; }

    public int RoleId { get; set; }

    public Role Role { get; set; } = null!;
}

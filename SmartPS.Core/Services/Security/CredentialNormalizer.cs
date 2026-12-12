namespace SmartPS.Services.Security;

/// <summary>
/// Chuẩn hoá tài khoản và mật khẩu dùng chung cho cả Desktop và Web:
/// - Tên đăng nhập / email: xoá toàn bộ khoảng trắng thừa và chuyển về chữ thường.
/// - Mật khẩu: cắt khoảng trắng đầu/cuối, gộp nhiều khoảng trắng liên tiếp thành 1 dấu cách và chuyển về chữ thường.
/// </summary>
public static class CredentialNormalizer
{
    public static string NormalizeUsername(string? username)
    {
        if (string.IsNullOrWhiteSpace(username))
        {
            return string.Empty;
        }

        return string.Concat(username.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .ToLowerInvariant();
    }

    public static string NormalizeEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return string.Empty;
        }

        return string.Concat(email.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Normalize()
            .ToLowerInvariant();
    }

    public static string NormalizePassword(string? password)
    {
        if (string.IsNullOrWhiteSpace(password))
        {
            return string.Empty;
        }

        return string.Join(' ', password.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .ToLowerInvariant();
    }

    /// <summary>
    /// Kiểm tra mật khẩu theo dạng đã chuẩn hoá trước; nếu là hash cũ còn phân biệt hoa/thường
    /// thì kiểm tra dự phòng bản gốc và trả <paramref name="needsRehash"/> = true để tự nâng cấp hash.
    /// Khi <paramref name="allowLegacyFallback"/> = false (hash đã chuẩn hoá), chỉ chạy đúng 1 lần BCrypt.Verify
    /// để tránh chậm gấp 2–3 lần khi người dùng nhập sai mật khẩu.
    /// </summary>
    public static bool VerifyPassword(
        string? password,
        string passwordHash,
        out bool needsRehash,
        bool allowLegacyFallback = true)
    {
        needsRehash = false;
        if (string.IsNullOrEmpty(password) || string.IsNullOrEmpty(passwordHash))
        {
            return false;
        }

        var normalized = NormalizePassword(password);
        if (normalized.Length > 0 && BCrypt.Net.BCrypt.Verify(normalized, passwordHash))
        {
            return true;
        }

        if (!allowLegacyFallback)
        {
            return false;
        }

        var trimmed = password.Trim();
        if (!string.Equals(trimmed, normalized, StringComparison.Ordinal)
            && trimmed.Length > 0
            && BCrypt.Net.BCrypt.Verify(trimmed, passwordHash))
        {
            needsRehash = true;
            return true;
        }

        if (!string.Equals(password, trimmed, StringComparison.Ordinal)
            && !string.Equals(password, normalized, StringComparison.Ordinal)
            && BCrypt.Net.BCrypt.Verify(password, passwordHash))
        {
            needsRehash = true;
            return true;
        }

        return false;
    }
}

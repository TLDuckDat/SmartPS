namespace SmartPS.Web.Application.Abstractions;

/// <summary>Mã hoá bí mật lưu trong DB (TOTP secret...) bằng khoá của máy chủ (ASP.NET Data Protection).</summary>
public interface ISecretProtector
{
    string Protect(string plaintext);

    /// <summary>Giải mã; trả null khi dữ liệu bị sửa hoặc khoá không còn khớp.</summary>
    string? Unprotect(string protectedText);
}

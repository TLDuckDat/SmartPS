namespace SmartPS.Web.Infrastructure.Security;

/// <summary>
/// Danh sách dự phòng khi không gọi được Pwned Passwords: mật khẩu phổ biến (quốc tế + tiếng Việt) và mật khẩu mặc định
/// của chính hệ thống. So sánh không phân biệt hoa thường.
/// </summary>
internal static class CommonPasswords
{
    private static readonly HashSet<string> s_passwords = new(StringComparer.OrdinalIgnoreCase)
    {
        "Admin@123", "Admin@1234", "Admin@12345", "Admin123456", "Administrator", "Password@123", "Password123",
        "P@ssw0rd123", "Passw0rd!", "Qwerty@123", "Qwerty123456", "qwertyuiop", "1234567890", "12345678910",
        "123456789012", "0123456789", "11111111111", "123123123123", "abc123456789", "iloveyou123",
        "Welcome@123", "Welcome123!", "Changeme123", "letmein12345", "football123", "baseball123",
        "SmartPS@123", "Smartps123456", "Matkhau@123", "matkhau123456", "Matkhau123", "Anhyeuem123",
        "anhyeuem12345", "Emyeuanh123", "Vietnam@123", "VietNam123456", "Hanoi@123456", "Saigon@123456",
        "Abcd@123456", "Abc@12345678", "Zaq12wsx!@", "1qaz2wsx3edc", "Aa123456789", "Aa@123456789",
    };

    public static bool Contains(string password) => s_passwords.Contains(password.Trim());
}

using System.Windows;
using SmartPS.Services.Security;

namespace SmartPS;

/// <summary>
/// Lệnh chạy một lần khi cài máy trạm (PLAN 6.8b): <c>SmartPS.exe --import-keys &lt;gói khoá&gt;</c> nhập khoá công khai CCCD
/// do máy chủ xuất bằng <c>--export-desktop-keys</c>. Mật khẩu gói đọc từ biến môi trường <c>SMARTPS_KEYS_PASSWORD</c>
/// để không nằm trên dòng lệnh. Kết quả báo bằng hộp thoại rồi thoát ứng dụng.
/// </summary>
internal static class DesktopCommands
{
    public const string PasswordVariable = "SMARTPS_KEYS_PASSWORD";

    /// <returns>true nếu đã xử lý một lệnh (ứng dụng nên thoát).</returns>
    public static bool TryRun(string[] args)
    {
        var index = Array.FindIndex(args, a => string.Equals(a, "--import-keys", StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            return false;
        }

        try
        {
            if (args.Length <= index + 1)
            {
                throw new ArgumentException("Usage: SmartPS.exe --import-keys <package file>");
            }

            var password = Environment.GetEnvironmentVariable(PasswordVariable)
                ?? throw new ArgumentException($"Set the package password in the {PasswordVariable} environment variable.");
            var hasPrivateKey = IdentityCardKeyPackage.Import(args[index + 1], password, FileIdentityCardKeyStore.DefaultPath);
            MessageBox.Show(
                hasPrivateKey
                    ? "Đã nhập khoá CCCD ĐẦY ĐỦ (có khoá giải mã). Máy trạm không nên giữ khoá này – hãy dùng gói --export-desktop-keys."
                    : "Đã nhập khoá CCCD cho máy trạm. Máy này mã hoá và tìm kiếm được CCCD nhưng không giải mã được.",
                "SmartPS", MessageBoxButton.OK, hasPrivateKey ? MessageBoxImage.Warning : MessageBoxImage.Information);
        }
        catch (Exception ex) when (ex is ArgumentException or System.IO.IOException or System.Security.Cryptography.CryptographicException
                                       or UnauthorizedAccessException)
        {
            MessageBox.Show(ex.Message, "SmartPS – import keys", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        return true;
    }
}

using System.IO;
using System.Text;

namespace SmartPS.Services.Logging;

/// <summary>
/// Ghi lỗi hệ thống (ngoại lệ không được xử lý, lỗi tác vụ nền) ra tệp theo ngày: logs/error-yyyyMMdd.log
/// nằm cạnh file chạy hoặc trong LocalAppData nếu thư mục cài đặt không ghi được.
/// Tự cài đặt, không phụ thuộc thư viện ngoài. Không bao giờ ném ngoại lệ ra ngoài
/// để việc ghi log không làm hỏng luồng nghiệp vụ.
/// </summary>
public static class ErrorLog
{
    private static readonly object Sync = new();
    private static readonly Lazy<string> WritableLogDirectory = new(ResolveLogDirectory);

    public static string LogDirectory => WritableLogDirectory.Value;

    public static void Info(string source, string message)
        => Write("INFO", source, null, message);

    public static void Warning(string source, string message, Exception? exception = null)
        => Write("WARN", source, exception, message);

    public static void Error(string source, Exception? exception, string? message = null)
        => Write("ERROR", source, exception, message ?? exception?.Message ?? "Unknown error");

    private static void Write(string level, string source, Exception? exception, string? message)
    {
        try
        {
            Directory.CreateDirectory(LogDirectory);
            var file = Path.Combine(LogDirectory, $"error-{DateTime.Now:yyyyMMdd}.log");
            var detail = exception?.ToString() ?? string.Empty;
            var text = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {level} [{source}] {message ?? "Unknown error"}"
                       + Environment.NewLine + detail + Environment.NewLine + new string('-', 80) + Environment.NewLine;

            lock (Sync)
            {
                File.AppendAllText(file, text, Encoding.UTF8);
            }
        }
        catch
        {
            // Ghi log thất bại (ví dụ đĩa đầy) không được phép làm ứng dụng văng thêm lần nữa.
        }
    }

    private static string ResolveLogDirectory()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "logs"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SmartPS", "logs"),
            Path.Combine(Path.GetTempPath(), "SmartPS", "logs")
        };

        foreach (var candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                Directory.CreateDirectory(candidate);
                var probe = Path.Combine(candidate, $".write-{Guid.NewGuid():N}.tmp");
                using (File.Create(probe)) { }
                File.Delete(probe);
                return candidate;
            }
            catch
            {
                // Thử thư mục ghi được tiếp theo.
            }
        }

        return Path.Combine(Path.GetTempPath(), "SmartPS", "logs");
    }
}

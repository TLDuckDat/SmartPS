using System.IO;
using System.Text;

namespace SmartPS.Services.Logging;

/// <summary>
/// Ghi lỗi hệ thống (ngoại lệ không được xử lý, lỗi tác vụ nền, lỗi khởi tạo DB) ra tệp theo ngày:
/// logs/error-yyyyMMdd.log nằm cạnh file chạy, tự dọn tệp cũ quá 30 ngày.
/// Không bao giờ ném ngoại lệ ra ngoài để việc ghi log không làm hỏng luồng nghiệp vụ.
/// </summary>
public static class ErrorLog
{
    private const int RetentionDays = 30;
    private static readonly object Sync = new();
    private static DateOnly _lastCleanupDate;

    public static string LogDirectory => Path.Combine(AppContext.BaseDirectory, "logs");

    public static void Error(string source, Exception? exception, string? message = null)
    {
        try
        {
            Directory.CreateDirectory(LogDirectory);
            var now = DateTime.Now;
            var file = Path.Combine(LogDirectory, $"error-{now:yyyyMMdd}.log");
            var detail = exception?.ToString() ?? string.Empty;
            var text = $"[{now:yyyy-MM-dd HH:mm:ss}] [{source}] {message ?? exception?.Message ?? "Unknown error"}"
                       + Environment.NewLine + detail + Environment.NewLine + new string('-', 80) + Environment.NewLine;

            lock (Sync)
            {
                File.AppendAllText(file, text, Encoding.UTF8);
                CleanupOldLogsLocked(DateOnly.FromDateTime(now));
            }
        }
        catch
        {
            // Ghi log thất bại (ví dụ đĩa đầy) không được phép làm ứng dụng văng thêm lần nữa.
        }
    }

    private static void CleanupOldLogsLocked(DateOnly today)
    {
        if (_lastCleanupDate == today) return;
        _lastCleanupDate = today;

        try
        {
            var cutoff = DateTime.Now.AddDays(-RetentionDays);
            foreach (var path in Directory.EnumerateFiles(LogDirectory, "error-*.log"))
            {
                if (File.GetLastWriteTime(path) < cutoff)
                {
                    File.Delete(path);
                }
            }
        }
        catch
        {
            // Bỏ qua lỗi dọn log cũ
        }
    }
}

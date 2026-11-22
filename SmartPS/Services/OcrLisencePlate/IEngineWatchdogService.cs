using System.Diagnostics;

namespace SmartPS.Services.OcrLisencePlate;

public interface IEngineWatchdogLogger
{
    void Info(string message);
    void Warning(string message, Exception? exception = null);
    void Error(string message, Exception? exception = null);
}

public interface IEngineWatchdogService : IAsyncDisposable
{
    bool IsRunning { get; }
    EngineWatchdogState State { get; }
    int? ProcessId { get; }
    int RestartCount { get; }
    string? LastError { get; }
    EngineWatchdogSnapshot Snapshot { get; }

    /// <summary>
    /// Khởi động engine thường trực và chỉ trả true sau khi nhận ReadySignal.
    /// </summary>
    Task<bool> StartAsync(EngineStartRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Chạy một request CLI hiện tại dưới sự giám sát của watchdog. Request không bao giờ
    /// được tự phát lại sau crash; lần gọi OCR kế tiếp mới có thể dùng một lần recovery.
    /// </summary>
    Task<EngineExecutionResult> ExecuteRequestAsync(
        ProcessStartInfo startInfo,
        TimeSpan requestTimeout,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Xóa giới hạn restart sau khi người vận hành đã xử lý nguyên nhân. Nếu watchdog đang
    /// giữ một cấu hình engine thường trực, nó sẽ thử khởi động lại cấu hình đó.
    /// </summary>
    Task<bool> RestartManuallyAsync(CancellationToken cancellationToken = default);

    Task StopAsync(CancellationToken cancellationToken = default);
}

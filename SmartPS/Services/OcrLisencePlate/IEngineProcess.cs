using System.Diagnostics;

namespace SmartPS.Services.OcrLisencePlate;

public sealed class EngineOutputLineEventArgs : EventArgs
{
    public EngineOutputLineEventArgs(string line) => Line = line;
    public string Line { get; }
}

/// <summary>
/// Abstraction nhỏ quanh Process để watchdog có thể được kiểm thử mà không cần engine
/// hoặc ba model ONNX thật.
/// </summary>
public interface IEngineProcess : IDisposable
{
    int Id { get; }
    bool HasExited { get; }
    int? ExitCode { get; }
    bool CanWriteStandardInput { get; }

    event EventHandler? Exited;
    event EventHandler<EngineOutputLineEventArgs>? StandardOutputReceived;
    event EventHandler<EngineOutputLineEventArgs>? StandardErrorReceived;

    Task StartAsync(CancellationToken cancellationToken = default);
    Task WaitForExitAsync(CancellationToken cancellationToken = default);
    Task DrainAsync(CancellationToken cancellationToken = default);
    Task<bool> TrySendCommandAsync(string command, CancellationToken cancellationToken = default);
    void Kill(bool entireProcessTree = true);
}

public interface IEngineProcessFactory
{
    IEngineProcess Create(ProcessStartInfo startInfo);
}

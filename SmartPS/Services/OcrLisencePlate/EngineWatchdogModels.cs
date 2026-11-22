using System.Diagnostics;
using System.IO;

namespace SmartPS.Services.OcrLisencePlate;

public enum EngineWatchdogState
{
    Stopped,
    Starting,
    Ready,
    Busy,
    Restarting,
    Crashed,
    RestartLimitExceeded,
    ShuttingDown
}

public sealed record EngineWatchdogSnapshot(
    EngineWatchdogState State,
    int? ProcessId,
    int RestartCount,
    DateTimeOffset? LastFailureAtUtc,
    int? LastExitCode,
    string? LastError);

public sealed class EngineStartRequest
{
    public EngineStartRequest(string executablePath, IEnumerable<string>? arguments = null, string? workingDirectory = null)
    {
        ExecutablePath = string.IsNullOrWhiteSpace(executablePath)
            ? throw new ArgumentException("Engine executable path is required.", nameof(executablePath))
            : executablePath;
        Arguments = (arguments ?? Array.Empty<string>()).ToArray();
        WorkingDirectory = string.IsNullOrWhiteSpace(workingDirectory)
            ? Path.GetDirectoryName(Path.GetFullPath(executablePath)) ?? AppContext.BaseDirectory
            : workingDirectory;
    }

    public string ExecutablePath { get; }
    public IReadOnlyList<string> Arguments { get; }
    public string WorkingDirectory { get; }

    public ProcessStartInfo ToProcessStartInfo(bool redirectStandardInput)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = ExecutablePath,
            WorkingDirectory = WorkingDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = redirectStandardInput,
            CreateNoWindow = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8
        };

        foreach (var argument in Arguments)
            startInfo.ArgumentList.Add(argument);

        return startInfo;
    }
}

public sealed record EngineExecutionResult(
    bool Started,
    bool Succeeded,
    bool Crashed,
    bool TimedOut,
    bool Cancelled,
    int? ProcessId,
    int? ExitCode,
    string StandardOutput,
    string StandardError,
    string? ErrorMessage,
    int RestartCount)
{
    public static EngineExecutionResult NotStarted(string? errorMessage, int restartCount = 0)
        => new(false, false, false, false, false, null, null, string.Empty, string.Empty, errorMessage, restartCount);
}

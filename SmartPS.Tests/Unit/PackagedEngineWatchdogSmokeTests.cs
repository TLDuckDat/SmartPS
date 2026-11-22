using System.Diagnostics;
using SmartPS.Services.OcrLisencePlate;

namespace SmartPS.Tests.Unit;

/// <summary>
/// Chỉ chạy với engine đóng gói khi SMARTPS_WATCHDOG_EXE trỏ đến file hiện có.
/// Test này không gửi ảnh và không kiểm tra OCR; nó xác nhận handshake ready,
/// process ownership và shutdown thực tế, không phụ thuộc SQL Server.
/// </summary>
public sealed class PackagedEngineWatchdogSmokeTests
{
    [Fact]
    public async Task Packaged_engine_emits_ready_and_is_stopped_without_restart()
    {
        var path = Environment.GetEnvironmentVariable("SMARTPS_WATCHDOG_EXE");
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return;

        var options = new EngineWatchdogOptions
        {
            MaxRestarts = 0,
            StartupTimeout = TimeSpan.FromSeconds(30),
            ShutdownTimeout = TimeSpan.FromMilliseconds(300)
        };

        await using var watchdog = new EngineWatchdogService(options);
        Assert.True(await watchdog.StartAsync(new EngineStartRequest(path, new[] { "--input" })));

        var pid = watchdog.ProcessId;
        Assert.NotNull(pid);
        Assert.Equal(EngineWatchdogState.Ready, watchdog.State);
        Assert.True(watchdog.IsRunning);

        await watchdog.StopAsync();
        Assert.False(watchdog.IsRunning);
        Assert.Equal(EngineWatchdogState.Stopped, watchdog.State);
        Assert.Equal(0, watchdog.RestartCount);
        try
        {
            using var process = Process.GetProcessById(pid.Value);
            Assert.True(process.HasExited, "The engine process is still alive after shutdown.");
        }
        catch (ArgumentException)
        {
            // Expected: Windows has already removed the exited PID.
        }
    }

    [Fact]
    public async Task Packaged_engine_is_restarted_after_external_kill_and_becomes_ready_again()
    {
        var path = Environment.GetEnvironmentVariable("SMARTPS_WATCHDOG_EXE");
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return;

        var options = new EngineWatchdogOptions
        {
            MaxRestarts = 1,
            RestartDelays = new[] { TimeSpan.FromMilliseconds(100) },
            StartupTimeout = TimeSpan.FromSeconds(30),
            ShutdownTimeout = TimeSpan.FromMilliseconds(300)
        };

        await using var watchdog = new EngineWatchdogService(options);
        Assert.True(await watchdog.StartAsync(new EngineStartRequest(path, new[] { "--input" })));
        var originalPid = Assert.IsType<int>(watchdog.ProcessId);

        using (var process = Process.GetProcessById(originalPid))
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        while (!timeout.IsCancellationRequested &&
               (watchdog.State != EngineWatchdogState.Ready || watchdog.ProcessId == originalPid))
        {
            await Task.Delay(50, timeout.Token);
        }

        Assert.Equal(EngineWatchdogState.Ready, watchdog.State);
        Assert.NotEqual(originalPid, watchdog.ProcessId);
        Assert.Equal(1, watchdog.RestartCount);

        var restartedPid = watchdog.ProcessId!.Value;
        await watchdog.StopAsync();
        Assert.Equal(EngineWatchdogState.Stopped, watchdog.State);
        try
        {
            using var process = Process.GetProcessById(restartedPid);
            Assert.True(process.HasExited, "The restarted engine was not shut down.");
        }
        catch (ArgumentException)
        {
            // Expected after Windows removes the exited PID.
        }
    }
}

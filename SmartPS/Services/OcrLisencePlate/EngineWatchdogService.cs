using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using SmartPS.Services.Logging;

namespace SmartPS.Services.OcrLisencePlate;

public sealed class ErrorLogEngineWatchdogLogger : IEngineWatchdogLogger
{
    public void Info(string message) => ErrorLog.Info("OCR Watchdog", message);
    public void Warning(string message, Exception? exception = null) => ErrorLog.Warning("OCR Watchdog", message, exception);
    public void Error(string message, Exception? exception = null) => ErrorLog.Error("OCR Watchdog", exception, message);
}

/// <summary>
/// Chủ sở hữu duy nhất của các Process LicensePlateEngine.exe.
///
/// Có hai đường dùng:
/// - StartAsync: engine thường trực, chỉ chuyển sang Ready sau ReadySignal và tự phục hồi có giới hạn.
/// - ExecuteRequestAsync: adapter an toàn cho CLI one-shot hiện tại. Nó giám sát request nhưng không
///   phát lại request khi crash; lần OCR kế tiếp mới được dùng như một lần recovery có backoff.
/// </summary>
public sealed class EngineWatchdogService : IEngineWatchdogService
{
    private readonly EngineWatchdogOptions _options;
    private readonly IEngineProcessFactory _processFactory;
    private readonly IEngineWatchdogLogger _logger;
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private readonly object _stateSync = new();
    private readonly Queue<DateTimeOffset> _restartAttempts = new();
    private readonly CancellationTokenSource _shutdownCts = new();

    private ProcessContext? _currentContext;
    private EngineStartRequest? _persistentRequest;
    private EngineWatchdogSnapshot _snapshot = new(
        EngineWatchdogState.Stopped,
        null,
        0,
        null,
        null,
        null);
    private bool _shutdownRequested;
    private bool _disposed;

    public EngineWatchdogService(EngineWatchdogOptions options)
        : this(options, new SystemEngineProcessFactory(), new ErrorLogEngineWatchdogLogger())
    {
    }

    public EngineWatchdogService(
        EngineWatchdogOptions options,
        IEngineProcessFactory processFactory,
        IEngineWatchdogLogger logger)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _options.Validate();
        _processFactory = processFactory ?? throw new ArgumentNullException(nameof(processFactory));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public bool IsRunning
    {
        get
        {
            lock (_stateSync)
            {
                return _currentContext != null && !HasExitedQuietly(_currentContext.Process);
            }
        }
    }

    public EngineWatchdogState State => Snapshot.State;
    public int? ProcessId => Snapshot.ProcessId;
    public int RestartCount => Snapshot.RestartCount;
    public string? LastError => Snapshot.LastError;

    public EngineWatchdogSnapshot Snapshot
    {
        get
        {
            lock (_stateSync)
            {
                TrimRestartAttemptsUnsafe(DateTimeOffset.UtcNow);
                return _snapshot with { RestartCount = _restartAttempts.Count };
            }
        }
    }

    public async Task<bool> StartAsync(EngineStartRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ThrowIfDisposed();

        if (Volatile.Read(ref _shutdownRequested))
            return false;

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdownCts.Token);
        try
        {
            await _lifecycleGate.WaitAsync(linkedCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_shutdownCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        try
        {
            if (Volatile.Read(ref _shutdownRequested))
                return false;

            if (State == EngineWatchdogState.Ready && _currentContext != null && !HasExitedQuietly(_currentContext.Process))
                return true;

            if (State is EngineWatchdogState.RestartLimitExceeded or EngineWatchdogState.Restarting)
                return false;

            if (_currentContext != null)
                return false;

            _persistentRequest = request;
            return await StartPersistentWithRecoveryAsync(request, linkedCts.Token).ConfigureAwait(false);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task<EngineExecutionResult> ExecuteRequestAsync(
        ProcessStartInfo startInfo,
        TimeSpan requestTimeout,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(startInfo);
        if (requestTimeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(requestTimeout));

        ThrowIfDisposed();
        if (Volatile.Read(ref _shutdownRequested))
            return EngineExecutionResult.NotStarted("OCR engine is shutting down.", RestartCount);

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdownCts.Token);
        try
        {
            await _lifecycleGate.WaitAsync(linkedCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_shutdownCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return EngineExecutionResult.NotStarted("OCR engine is shutting down.", RestartCount);
        }
        try
        {
            if (Volatile.Read(ref _shutdownRequested))
                return EngineExecutionResult.NotStarted("OCR engine is shutting down.", RestartCount);

            if (_currentContext != null)
            {
                return EngineExecutionResult.NotStarted(
                    "OCR engine is already owned by another operation.",
                    RestartCount);
            }

            // CLI one-shot không thể được restart idle: truyền lại --input ở đây sẽ replay OCR.
            // Vì vậy recovery được thực hiện lazy ở request kế tiếp, không phải tự động replay request
            // đã làm crash và không làm thay đổi nghiệp vụ check-in/check-out.
            if (State == EngineWatchdogState.Crashed)
            {
                if (!TryReserveRestart(out var attempt, out var delay))
                {
                    return EngineExecutionResult.NotStarted(
                        "OCR engine restart limit exceeded.",
                        RestartCount);
                }

                _logger.Warning($"Restart attempt {attempt}/{_options.MaxRestarts}");
                SetState(EngineWatchdogState.Restarting, null, null, null);
                try
                {
                    await Task.Delay(delay, linkedCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return new EngineExecutionResult(
                        false, false, false, false, true, null, null,
                        string.Empty, string.Empty, "OCR engine recovery was cancelled.", RestartCount);
                }
            }

            return await ExecuteOneShotCoreAsync(startInfo, requestTimeout, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task<bool> RestartManuallyAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        if (Volatile.Read(ref _shutdownRequested))
            return false;

        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        EngineStartRequest? request;
        try
        {
            if (_currentContext != null && !HasExitedQuietly(_currentContext.Process))
                return false;

            lock (_stateSync)
            {
                _restartAttempts.Clear();
                _snapshot = _snapshot with
                {
                    State = EngineWatchdogState.Stopped,
                    RestartCount = 0,
                    LastFailureAtUtc = null,
                    LastExitCode = null,
                    LastError = null,
                    ProcessId = null
                };
                request = _persistentRequest;
            }
        }
        finally
        {
            _lifecycleGate.Release();
        }

        if (request == null)
            return true;

        return await StartAsync(request, cancellationToken).ConfigureAwait(false);
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed)
            return;

        // Cancel trước khi đợi lifecycle gate để một request đang bận không thể giữ UI shutdown vô hạn.
        Volatile.Write(ref _shutdownRequested, true);
        _shutdownCts.Cancel();

        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            SetState(EngineWatchdogState.ShuttingDown, CurrentProcessId(), null, null);

            var context = _currentContext;
            if (context != null)
            {
                context.ExpectedTermination = true;
                var pid = TryGetProcessId(context.Process);
                var sentCommand = false;
                if (!string.IsNullOrWhiteSpace(_options.ShutdownCommand))
                {
                    using var commandCts = new CancellationTokenSource(_options.ShutdownTimeout);
                    sentCommand = await context.Process.TrySendCommandAsync(
                        _options.ShutdownCommand!,
                        commandCts.Token).ConfigureAwait(false);
                }

                var exited = await WaitForExitWithinAsync(context, _options.ShutdownTimeout).ConfigureAwait(false);
                if (!exited)
                {
                    _logger.Warning(
                        $"Engine shutdown timeout | PID={FormatPid(pid)} | ForceKill=true");
                    context.Process.Kill(entireProcessTree: true);
                    await WaitForExitWithinAsync(context, _options.ShutdownTimeout).ConfigureAwait(false);
                }

                var exitCode = context.Process.ExitCode;
                await CleanupContextAsync(context).ConfigureAwait(false);
                _logger.Info(
                    $"Engine shutdown | PID={FormatPid(pid)} | ExitCode={FormatExitCode(exitCode)}" +
                    (sentCommand ? " | CommandSent=true" : " | CommandSent=false"));
            }

            _persistentRequest = null;
            SetState(EngineWatchdogState.Stopped, null, null, null, clearError: true);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;

        await StopAsync().ConfigureAwait(false);
        _disposed = true;
        _shutdownCts.Dispose();
        _lifecycleGate.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<bool> StartPersistentWithRecoveryAsync(
        EngineStartRequest request,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Volatile.Read(ref _shutdownRequested))
                return false;

            var started = await StartPersistentAttemptAsync(request, cancellationToken).ConfigureAwait(false);
            if (started)
                return true;

            if (Volatile.Read(ref _shutdownRequested))
                return false;

            if (!TryReserveRestart(out var attempt, out var delay))
                return false;

            _logger.Warning($"Restart attempt {attempt}/{_options.MaxRestarts}");
            SetState(EngineWatchdogState.Restarting, null, null, null);
            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<bool> StartPersistentAttemptAsync(
        EngineStartRequest request,
        CancellationToken cancellationToken)
    {
        // Engine thường trực dùng stdin cho command/request của giao thức hiện tại.
        var startInfo = request.ToProcessStartInfo(redirectStandardInput: true);
        ProcessContext? context = null;

        try
        {
            context = AttachContext(startInfo, persistent: true);
            SetState(EngineWatchdogState.Starting, TryGetProcessId(context.Process), null, null);
            await context.Process.StartAsync(cancellationToken).ConfigureAwait(false);
            context.Started = true;

            var pid = TryGetProcessId(context.Process);
            _logger.Info($"Engine started | PID={FormatPid(pid)}");

            var readyTask = context.ReadySignal.Task;
            var exitTask = context.ExitSignal.Task;
            var timeoutTask = Task.Delay(_options.StartupTimeout, cancellationToken);
            var completed = await Task.WhenAny(readyTask, exitTask, timeoutTask).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            if (completed == readyTask && !HasExitedQuietly(context.Process))
            {
                context.ReadyObserved = true;
                SetState(EngineWatchdogState.Ready, pid, null, null, clearError: true);
                _logger.Info($"Engine ready | PID={FormatPid(pid)} | RestartCount={RestartCount}");
                _ = ObservePersistentExitAsync(context, request);
                return true;
            }

            if (completed == timeoutTask)
            {
                context.ExpectedTermination = true;
                context.Process.Kill(entireProcessTree: true);
                await WaitForExitWithinAsync(context, _options.ShutdownTimeout).ConfigureAwait(false);
                await DrainQuietlyAsync(context, _options.ShutdownTimeout).ConfigureAwait(false);
                var diagnostic = GetDiagnostic(context, "ready timeout");
                SetFailureState(EngineWatchdogState.Crashed, pid, context.Process.ExitCode, diagnostic);
                _logger.Error(
                    $"Engine startup failed | PID={FormatPid(pid)} | Reason=ReadyTimeout" +
                    FormatDiagnostic(diagnostic));
                await CleanupContextAsync(context).ConfigureAwait(false);
                return false;
            }

            await WaitForExitAndDrainAsync(context).ConfigureAwait(false);
            var exitCode = context.Process.ExitCode;
            var error = GetDiagnostic(context, "exited before ready");
            SetFailureState(EngineWatchdogState.Crashed, pid, exitCode, error);
            _logger.Error(
                $"Engine exited before ready | PID={FormatPid(pid)} | ExitCode={FormatExitCode(exitCode)}" +
                FormatDiagnostic(error));
            await CleanupContextAsync(context).ConfigureAwait(false);
            return false;
        }
        catch (OperationCanceledException)
        {
            if (context != null)
            {
                context.ExpectedTermination = true;
                context.Process.Kill(entireProcessTree: true);
                await WaitForExitWithinAsync(context, _options.ShutdownTimeout).ConfigureAwait(false);
                await CleanupContextAsync(context).ConfigureAwait(false);
            }

            throw;
        }
        catch (Exception ex)
        {
            var pid = context == null ? null : TryGetProcessId(context.Process);
            if (context != null)
            {
                context.ExpectedTermination = true;
                context.Process.Kill(entireProcessTree: true);
                await WaitForExitWithinAsync(context, _options.ShutdownTimeout).ConfigureAwait(false);
                await CleanupContextAsync(context).ConfigureAwait(false);
            }

            var error = SanitizeDiagnostic(ex.Message);
            SetFailureState(EngineWatchdogState.Crashed, pid, null, error);
            _logger.Error($"Engine startup exception | PID={FormatPid(pid)} | Type={ex.GetType().Name} | Error={error}");
            return false;
        }
    }

    private async Task ObservePersistentExitAsync(ProcessContext context, EngineStartRequest request)
    {
        try
        {
            await WaitForExitAndDrainAsync(context).ConfigureAwait(false);
            await _lifecycleGate.WaitAsync(_shutdownCts.Token).ConfigureAwait(false);
            try
            {
                var pid = TryGetProcessId(context.Process);
                var exitCode = context.Process.ExitCode;
                var diagnostic = GetDiagnostic(context, "engine exited");

                lock (_stateSync)
                {
                    if (!ReferenceEquals(_currentContext, context))
                        return;
                }

                var intentional = context.ExpectedTermination || Volatile.Read(ref _shutdownRequested);
                await CleanupContextAsync(context).ConfigureAwait(false);

                if (intentional)
                {
                    _logger.Info(
                        $"Engine shutdown | PID={FormatPid(pid)} | ExitCode={FormatExitCode(exitCode)}");
                    SetState(EngineWatchdogState.Stopped, null, exitCode, null, clearError: true);
                    return;
                }

                SetFailureState(EngineWatchdogState.Crashed, pid, exitCode, diagnostic);
                _logger.Error(
                    $"Engine crashed | PID={FormatPid(pid)} | ExitCode={FormatExitCode(exitCode)}" +
                    FormatDiagnostic(diagnostic));

                _ = RecoverPersistentAsync(request);
            }
            finally
            {
                _lifecycleGate.Release();
            }
        }
        catch (OperationCanceledException) when (_shutdownCts.IsCancellationRequested)
        {
            // StopAsync đã nhận quyền sở hữu tiến trình.
        }
        catch (Exception ex)
        {
            _logger.Error($"Engine exit monitor failed | Type={ex.GetType().Name} | Error={SanitizeDiagnostic(ex.Message)}");
            if (!Volatile.Read(ref _shutdownRequested))
                SetFailureState(EngineWatchdogState.Crashed, CurrentProcessId(), null, SanitizeDiagnostic(ex.Message));
        }
    }

    private async Task RecoverPersistentAsync(EngineStartRequest request)
    {
        try
        {
            if (Volatile.Read(ref _shutdownRequested))
                return;

            if (!TryReserveRestart(out var attempt, out var delay))
                return;

            _logger.Warning($"Restart attempt {attempt}/{_options.MaxRestarts}");
            SetState(EngineWatchdogState.Restarting, null, null, null);
            await Task.Delay(delay, _shutdownCts.Token).ConfigureAwait(false);

            await _lifecycleGate.WaitAsync(_shutdownCts.Token).ConfigureAwait(false);
            try
            {
                if (Volatile.Read(ref _shutdownRequested) || _currentContext != null)
                    return;

                // The first retry slot was reserved above; subsequent startup failures reserve
                // additional slots inside this loop.
                await StartPersistentWithRecoveryAsync(request, _shutdownCts.Token).ConfigureAwait(false);
            }
            finally
            {
                _lifecycleGate.Release();
            }
        }
        catch (OperationCanceledException)
        {
            // Cancellation is the normal path during SmartPS shutdown.
        }
        catch (Exception ex)
        {
            _logger.Error($"Engine automatic recovery failed | Type={ex.GetType().Name} | Error={SanitizeDiagnostic(ex.Message)}");
        }
    }

    private async Task<EngineExecutionResult> ExecuteOneShotCoreAsync(
        ProcessStartInfo startInfo,
        TimeSpan requestTimeout,
        CancellationToken cancellationToken)
    {
        ProcessContext? context = null;
        try
        {
            context = AttachContext(startInfo, persistent: false);
            SetState(EngineWatchdogState.Busy, TryGetProcessId(context.Process), null, null);
            await context.Process.StartAsync(cancellationToken).ConfigureAwait(false);
            context.Started = true;
            var pid = TryGetProcessId(context.Process);
            _logger.Info($"Engine started | PID={FormatPid(pid)} | Mode=OneShot");

            using var timeoutCts = new CancellationTokenSource(requestTimeout);
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
                timeoutCts.Token,
                cancellationToken,
                _shutdownCts.Token);

            try
            {
                await context.Process.WaitForExitAsync(linkedCts.Token).ConfigureAwait(false);
                await context.Process.DrainAsync(linkedCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                var shutdown = Volatile.Read(ref _shutdownRequested);
                var callerCancelled = cancellationToken.IsCancellationRequested || shutdown;
                context.ExpectedTermination = true;
                context.Process.Kill(entireProcessTree: true);
                await WaitForExitWithinAsync(context, _options.ShutdownTimeout).ConfigureAwait(false);
                await DrainQuietlyAsync(context, _options.ShutdownTimeout).ConfigureAwait(false);
                var stderr = context.StandardError.ToString();
                var stdout = context.StandardOutput.ToString();
                var cancelledExitCode = context.Process.ExitCode;
                await CleanupContextAsync(context).ConfigureAwait(false);
                SetState(EngineWatchdogState.Stopped, null, null, null, clearError: true);

                if (!callerCancelled)
                {
                    var diagnostic = GetDiagnostic(stderr, "request timeout");
                    _logger.Warning(
                        $"Engine request timeout | PID={FormatPid(pid)} | TimeoutSeconds={requestTimeout.TotalSeconds:0.###}" +
                        FormatDiagnostic(diagnostic));
                }
                else
                {
                    _logger.Info($"Engine request cancelled | PID={FormatPid(pid)}");
                }

                return new EngineExecutionResult(
                    true,
                    false,
                    false,
                    !callerCancelled,
                    callerCancelled,
                    pid,
                    cancelledExitCode,
                    stdout,
                    stderr,
                    callerCancelled ? "OCR request was cancelled." : "OCR engine request timed out.",
                    RestartCount);
            }

            var exitCode = context.Process.ExitCode;
            var standardOutput = context.StandardOutput.ToString();
            var standardError = context.StandardError.ToString();
            await CleanupContextAsync(context).ConfigureAwait(false);

            if (exitCode == 0)
            {
                SetState(EngineWatchdogState.Stopped, null, exitCode, null, clearError: true);
                _logger.Info($"Engine request completed | PID={FormatPid(pid)} | ExitCode=0 | RestartCount={RestartCount}");
                return new EngineExecutionResult(
                    true, true, false, false, false, pid, exitCode,
                    standardOutput, standardError, null, RestartCount);
            }

            var error = GetDiagnostic(standardError, $"exit code {exitCode}");
            SetFailureState(EngineWatchdogState.Crashed, pid, exitCode, error);
            _logger.Error(
                $"Engine crashed | PID={FormatPid(pid)} | ExitCode={FormatExitCode(exitCode)} | Mode=OneShot" +
                FormatDiagnostic(error));
            return new EngineExecutionResult(
                true, false, true, false, false, pid, exitCode,
                standardOutput, standardError, error, RestartCount);
        }
        catch (OperationCanceledException)
        {
            if (context != null)
            {
                context.ExpectedTermination = true;
                context.Process.Kill(entireProcessTree: true);
                await WaitForExitWithinAsync(context, _options.ShutdownTimeout).ConfigureAwait(false);
                await CleanupContextAsync(context).ConfigureAwait(false);
            }

            SetState(EngineWatchdogState.Stopped, null, null, null, clearError: true);
            return new EngineExecutionResult(
                false, false, false, false, true,
                context == null ? null : TryGetProcessId(context.Process), null,
                string.Empty, string.Empty, "OCR request was cancelled.", RestartCount);
        }
        catch (Exception ex)
        {
            var pid = context == null ? null : TryGetProcessId(context.Process);
            if (context != null)
            {
                context.ExpectedTermination = true;
                context.Process.Kill(entireProcessTree: true);
                await WaitForExitWithinAsync(context, _options.ShutdownTimeout).ConfigureAwait(false);
                if (context.Started)
                    await DrainQuietlyAsync(context, _options.ShutdownTimeout).ConfigureAwait(false);
                await CleanupContextAsync(context).ConfigureAwait(false);
            }

            var error = SanitizeDiagnostic(ex.Message);
            SetFailureState(EngineWatchdogState.Crashed, pid, null, error);
            _logger.Error($"Engine request start/monitor failed | PID={FormatPid(pid)} | Type={ex.GetType().Name} | Error={error}");
            return new EngineExecutionResult(
                false, false, true, false, false, pid, null,
                string.Empty, string.Empty, error, RestartCount);
        }
    }

    private ProcessContext AttachContext(ProcessStartInfo startInfo, bool persistent)
    {
        var process = _processFactory.Create(startInfo);
        var context = new ProcessContext(process, startInfo, persistent, _options.ReadySignal);
        process.Exited += context.OnExited;
        process.StandardOutputReceived += context.OnStandardOutput;
        process.StandardErrorReceived += context.OnStandardError;

        lock (_stateSync)
        {
            if (_currentContext != null)
            {
                process.Exited -= context.OnExited;
                process.StandardOutputReceived -= context.OnStandardOutput;
                process.StandardErrorReceived -= context.OnStandardError;
                process.Dispose();
                throw new InvalidOperationException("An OCR engine process is already owned by the watchdog.");
            }

            _currentContext = context;
        }

        return context;
    }

    private Task CleanupContextAsync(ProcessContext context)
    {
        context.Process.Exited -= context.OnExited;
        context.Process.StandardOutputReceived -= context.OnStandardOutput;
        context.Process.StandardErrorReceived -= context.OnStandardError;

        lock (_stateSync)
        {
            if (ReferenceEquals(_currentContext, context))
                _currentContext = null;
        }

        context.Process.Dispose();
        return Task.CompletedTask;
    }

    private async Task WaitForExitAndDrainAsync(ProcessContext context)
    {
        var waitTask = context.Process.WaitForExitAsync(CancellationToken.None);
        await Task.WhenAny(context.ExitSignal.Task, waitTask).ConfigureAwait(false);
        await waitTask.ConfigureAwait(false);
        await context.Process.DrainAsync().ConfigureAwait(false);
    }

    private async Task<bool> WaitForExitWithinAsync(ProcessContext context, TimeSpan timeout)
    {
        try
        {
            using var cts = new CancellationTokenSource(timeout);
            await context.Process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            if (context.Started)
                await DrainQuietlyAsync(context, timeout).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            return HasExitedQuietly(context.Process);
        }
        catch
        {
            return HasExitedQuietly(context.Process);
        }
    }

    private static async Task DrainQuietlyAsync(ProcessContext context, TimeSpan timeout)
    {
        try
        {
            using var cts = new CancellationTokenSource(timeout);
            await context.Process.DrainAsync(cts.Token).ConfigureAwait(false);
        }
        catch
        {
            // Process termination is more important than a late pipe-drain failure.
        }
    }

    private bool TryReserveRestart(out int attempt, out TimeSpan delay)
    {
        lock (_stateSync)
        {
            var now = DateTimeOffset.UtcNow;
            TrimRestartAttemptsUnsafe(now);

            if (_options.MaxRestarts == 0 || _restartAttempts.Count >= _options.MaxRestarts)
            {
                attempt = _restartAttempts.Count;
                delay = TimeSpan.Zero;
                _snapshot = _snapshot with
                {
                    State = EngineWatchdogState.RestartLimitExceeded,
                    RestartCount = _restartAttempts.Count,
                    LastError = Truncate($"Automatic restart limit exceeded. Last failure: {_snapshot.LastError}")
                };
                _logger.Error(
                    $"Restart limit exceeded | Attempts={_restartAttempts.Count}/{_options.MaxRestarts} | WindowSeconds={_options.RestartWindow.TotalSeconds:0.###}");
                return false;
            }

            _restartAttempts.Enqueue(now);
            attempt = _restartAttempts.Count;
            var delayIndex = Math.Min(attempt - 1, _options.RestartDelays.Count - 1);
            delay = _options.RestartDelays[delayIndex];
            _snapshot = _snapshot with { RestartCount = _restartAttempts.Count };
            return true;
        }
    }

    private void SetFailureState(EngineWatchdogState state, int? processId, int? exitCode, string? error)
    {
        lock (_stateSync)
        {
            _snapshot = _snapshot with
            {
                State = state,
                ProcessId = processId,
                LastFailureAtUtc = DateTimeOffset.UtcNow,
                LastExitCode = exitCode,
                LastError = Truncate(error)
            };
        }
    }

    private void SetState(
        EngineWatchdogState state,
        int? processId,
        int? exitCode,
        string? error,
        bool clearError = false)
    {
        lock (_stateSync)
        {
            _snapshot = _snapshot with
            {
                State = state,
                ProcessId = processId,
                LastExitCode = exitCode ?? _snapshot.LastExitCode,
                LastError = clearError ? null : error ?? _snapshot.LastError,
                RestartCount = _restartAttempts.Count
            };
        }
    }

    private int? CurrentProcessId()
    {
        lock (_stateSync)
            return _currentContext == null ? null : TryGetProcessId(_currentContext.Process);
    }

    private void TrimRestartAttemptsUnsafe(DateTimeOffset now)
    {
        var cutoff = now - _options.RestartWindow;
        while (_restartAttempts.Count > 0 && _restartAttempts.Peek() < cutoff)
            _restartAttempts.Dequeue();
    }

    private static bool HasExitedQuietly(IEngineProcess process)
    {
        try
        {
            return process.HasExited;
        }
        catch
        {
            return true;
        }
    }

    private static int? TryGetProcessId(IEngineProcess process)
    {
        try
        {
            return process.Id;
        }
        catch
        {
            return null;
        }
    }

    private static string GetDiagnostic(ProcessContext context, string fallback)
        => GetDiagnostic(context.StandardError.ToString(), fallback);

    private static string GetDiagnostic(string standardError, string fallback)
    {
        var line = standardError
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(value => value.Trim())
            .LastOrDefault(value => value.Length > 0);
        // stdout của OCR có thể chứa JSON/biển số, không đưa nó vào log chẩn đoán.
        return SanitizeDiagnostic(string.IsNullOrWhiteSpace(line) ? fallback : line);
    }

    private static string SanitizeDiagnostic(string value)
    {
        var text = value.Replace('\r', ' ').Replace('\n', ' ').Trim();
        text = Regex.Replace(text, @"(?i)(?:[a-z]:\\|/)[^\s]+", "[path]");
        text = Regex.Replace(text, @"(?i)\b\d{2}[a-z][a-z0-9.\-]{4,12}\b", "[plate]");
        return Truncate(text) ?? string.Empty;
    }

    private static string FormatDiagnostic(string? diagnostic)
        => string.IsNullOrWhiteSpace(diagnostic) ? string.Empty : $" | Error={diagnostic}";

    private static string FormatPid(int? pid) => pid?.ToString() ?? "unknown";
    private static string FormatExitCode(int? exitCode) => exitCode?.ToString() ?? "unknown";

    private static string? Truncate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return value;

        var oneLine = value.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return oneLine.Length <= 2000 ? oneLine : oneLine[..2000];
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(EngineWatchdogService));
    }

    private sealed class ProcessContext
    {
        public ProcessContext(IEngineProcess process, ProcessStartInfo startInfo, bool persistent, string readySignal)
        {
            Process = process;
            StartInfo = startInfo;
            Persistent = persistent;
            ReadySignalText = readySignal;
        }

        public IEngineProcess Process { get; }
        public ProcessStartInfo StartInfo { get; }
        public bool Persistent { get; }
        public bool Started { get; set; }
        public string ReadySignalText { get; }
        public bool ExpectedTermination { get; set; }
        public bool ReadyObserved { get; set; }
        public StringBuilder StandardOutput { get; } = new();
        public StringBuilder StandardError { get; } = new();
        public TaskCompletionSource<bool> ExitSignal { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> ReadySignal { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void OnExited(object? sender, EventArgs args) => ExitSignal.TrySetResult(true);

        public void OnStandardOutput(object? sender, EngineOutputLineEventArgs args)
        {
            lock (StandardOutput)
            {
                StandardOutput.AppendLine(args.Line);
                TrimOutput(StandardOutput);
            }

            if (Persistent && IsReadyLine(args.Line, ReadySignalText))
                ReadySignal.TrySetResult(true);
        }

        public void OnStandardError(object? sender, EngineOutputLineEventArgs args)
        {
            lock (StandardError)
            {
                StandardError.AppendLine(args.Line);
                TrimOutput(StandardError);
            }
        }

        private static void TrimOutput(StringBuilder buffer)
        {
            const int maxCharacters = 64 * 1024;
            if (buffer.Length > maxCharacters)
                buffer.Remove(0, buffer.Length - maxCharacters);
        }

        private static bool IsReadyLine(string line, string readySignal)
        {
            var normalizedLine = line.Trim();
            return string.Equals(normalizedLine, readySignal, StringComparison.OrdinalIgnoreCase);
        }
    }
}

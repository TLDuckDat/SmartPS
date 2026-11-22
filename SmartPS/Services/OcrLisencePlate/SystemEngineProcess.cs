using System.Diagnostics;

namespace SmartPS.Services.OcrLisencePlate;

public sealed class SystemEngineProcessFactory : IEngineProcessFactory
{
    public IEngineProcess Create(ProcessStartInfo startInfo)
        => new SystemEngineProcess(startInfo);
}

internal sealed class SystemEngineProcess : IEngineProcess
{
    private readonly Process _process;
    private readonly TaskCompletionSource<bool> _stdoutDrained =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<bool> _stderrDrained =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _started;

    public SystemEngineProcess(ProcessStartInfo startInfo)
    {
        _process = new Process
        {
            StartInfo = startInfo,
            EnableRaisingEvents = true
        };

        if (!startInfo.RedirectStandardOutput)
            _stdoutDrained.TrySetResult(true);
        if (!startInfo.RedirectStandardError)
            _stderrDrained.TrySetResult(true);

        _process.Exited += OnExited;
        _process.OutputDataReceived += OnOutputDataReceived;
        _process.ErrorDataReceived += OnErrorDataReceived;
    }

    public int Id => _process.Id;
    public bool HasExited => _process.HasExited;
    public int? ExitCode
    {
        get
        {
            try
            {
                return _process.HasExited ? _process.ExitCode : null;
            }
            catch
            {
                return null;
            }
        }
    }

    public bool CanWriteStandardInput => _process.StartInfo.RedirectStandardInput;

    public event EventHandler? Exited;
    public event EventHandler<EngineOutputLineEventArgs>? StandardOutputReceived;
    public event EventHandler<EngineOutputLineEventArgs>? StandardErrorReceived;

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_started)
            throw new InvalidOperationException("The engine process has already been started.");

        if (!_process.Start())
            throw new InvalidOperationException("Process.Start returned false.");

        _started = true;
        if (_process.StartInfo.RedirectStandardOutput)
            _process.BeginOutputReadLine();
        if (_process.StartInfo.RedirectStandardError)
            _process.BeginErrorReadLine();

        return Task.CompletedTask;
    }

    public Task WaitForExitAsync(CancellationToken cancellationToken = default)
        => _process.WaitForExitAsync(cancellationToken);

    public async Task DrainAsync(CancellationToken cancellationToken = default)
    {
        await Task.WhenAll(_stdoutDrained.Task, _stderrDrained.Task).WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> TrySendCommandAsync(string command, CancellationToken cancellationToken = default)
    {
        if (!CanWriteStandardInput || !_started || HasExited)
            return false;

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            await _process.StandardInput.WriteLineAsync(command.AsMemory(), cancellationToken).ConfigureAwait(false);
            await _process.StandardInput.FlushAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void Kill(bool entireProcessTree = true)
    {
        try
        {
            if (_started && !_process.HasExited)
                _process.Kill(entireProcessTree);
        }
        catch (InvalidOperationException)
        {
            // Process đã kết thúc giữa lần kiểm tra và Kill.
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Không còn quyền kill hoặc process đã biến mất; caller vẫn ghi nhận timeout.
        }
    }

    public void Dispose()
    {
        _process.OutputDataReceived -= OnOutputDataReceived;
        _process.ErrorDataReceived -= OnErrorDataReceived;
        _process.Exited -= OnExited;
        _process.Dispose();
    }

    private void OnExited(object? sender, EventArgs e) => Exited?.Invoke(this, e);

    private void OnOutputDataReceived(object sender, DataReceivedEventArgs e)
    {
        if (e.Data == null)
        {
            _stdoutDrained.TrySetResult(true);
            return;
        }

        StandardOutputReceived?.Invoke(this, new EngineOutputLineEventArgs(e.Data));
    }

    private void OnErrorDataReceived(object sender, DataReceivedEventArgs e)
    {
        if (e.Data == null)
        {
            _stderrDrained.TrySetResult(true);
            return;
        }

        StandardErrorReceived?.Invoke(this, new EngineOutputLineEventArgs(e.Data));
    }
}

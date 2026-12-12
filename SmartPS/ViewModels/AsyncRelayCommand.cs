using System.Threading;
using System.Windows.Input;
using SmartPS.Services.Logging;

namespace SmartPS.ViewModels;

public class AsyncRelayCommand : ICommand
{
    /// <summary>
    /// Bộ xử lý ngoại lệ toàn cục cho mọi lệnh bất đồng bộ (được App.xaml.cs gắn với IDialogService).
    /// Giúp lỗi nghiệp vụ hiện đúng thông điệp, lỗi bất ngờ được ghi log và thông báo rõ ràng.
    /// </summary>
    public static Action<Exception>? GlobalExceptionHandler { get; set; }

    private readonly Func<object?, Task> _executeAsync;
    private readonly Func<object?, bool>? _canExecute;
    private readonly Action<Exception>? _onException;
    private int _isExecuting;

    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    public AsyncRelayCommand(
        Func<object?, Task> executeAsync,
        Func<object?, bool>? canExecute = null,
        Action<Exception>? onException = null)
    {
        _executeAsync = executeAsync ?? throw new ArgumentNullException(nameof(executeAsync));
        _canExecute = canExecute;
        _onException = onException;
    }

    public AsyncRelayCommand(
        Func<Task> executeAsync,
        Func<bool>? canExecute = null,
        Action<Exception>? onException = null)
        : this(_ => executeAsync(), canExecute != null ? _ => canExecute() : null, onException)
    {
    }

    public bool CanExecute(object? parameter)
    {
        return Volatile.Read(ref _isExecuting) == 0 && (_canExecute?.Invoke(parameter) ?? true);
    }

    public async void Execute(object? parameter)
    {
        if (!(_canExecute?.Invoke(parameter) ?? true)) return;
        if (Interlocked.CompareExchange(ref _isExecuting, 1, 0) != 0) return;

        RaiseCanExecuteChanged();
        try
        {
            await _executeAsync(parameter);
        }
        catch (OperationCanceledException)
        {
            // Bỏ qua khi tác vụ bị hủy chủ động (đổi tab / làm mới / bấm Hủy)
        }
        catch (Exception ex)
        {
            ErrorLog.Error("AsyncRelayCommand", ex);
            if (_onException is not null)
            {
                _onException(ex);
            }
            else if (GlobalExceptionHandler is not null)
            {
                GlobalExceptionHandler(ex);
            }
        }
        finally
        {
            Volatile.Write(ref _isExecuting, 0);
            RaiseCanExecuteChanged();
        }
    }

    public void RaiseCanExecuteChanged()
    {
        CommandManager.InvalidateRequerySuggested();
    }
}

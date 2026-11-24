using SmartPS.ViewModels;

namespace SmartPS.Tests.Unit;

public class RelayCommandTests
{
    [Fact]
    public void Constructor_rejects_null_execute()
    {
        Assert.Throws<ArgumentNullException>(() => new RelayCommand((Action<object?>)null!));
        Assert.Throws<ArgumentNullException>(() => new AsyncRelayCommand((Func<object?, Task>)null!));
        Assert.Throws<ArgumentNullException>(() => new RelayCommand<int>(null!));
    }

    [Fact]
    public void Execute_runs_action_and_passes_parameter()
    {
        object? received = null;
        var cmd = new RelayCommand(p => received = p);
        cmd.Execute("x");
        Assert.Equal("x", received);
    }

    [Fact]
    public void Parameterless_overload_runs_action()
    {
        var count = 0;
        var cmd = new RelayCommand(() => count++);
        cmd.Execute(null);
        cmd.Execute(null);
        Assert.Equal(2, count);
    }

    [Fact]
    public void CanExecute_defaults_to_true_and_follows_predicate()
    {
        Assert.True(new RelayCommand(() => { }).CanExecute(null));

        var allowed = false;
        var cmd = new RelayCommand(() => { }, () => allowed);
        Assert.False(cmd.CanExecute(null));
        allowed = true;
        Assert.True(cmd.CanExecute(null));
    }

    [Fact]
    public void CanExecute_receives_parameter()
    {
        var cmd = new RelayCommand(_ => { }, p => p is int i && i > 0);
        Assert.True(cmd.CanExecute(3));
        Assert.False(cmd.CanExecute(0));
        Assert.False(cmd.CanExecute("a"));
    }

    [Fact]
    public void Generic_command_passes_typed_parameter()
    {
        string? received = null;
        var cmd = new RelayCommand<string>(s => received = s);
        cmd.Execute("abc");
        Assert.Equal("abc", received);
    }

    [Fact]
    public void Generic_command_rejects_wrong_parameter_type_in_CanExecute()
    {
        var cmd = new RelayCommand<int>(_ => { });
        Assert.True(cmd.CanExecute(5));
        Assert.False(cmd.CanExecute("five"));
    }

    [Fact]
    public void Generic_value_type_command_treats_null_as_default()
    {
        var received = -1;
        var cmd = new RelayCommand<int>(i => received = i);
        Assert.True(cmd.CanExecute(null));
        cmd.Execute(null);
        Assert.Equal(0, received);
    }

    [Fact]
    public void Generic_command_predicate_gets_typed_value()
    {
        var cmd = new RelayCommand<int>(_ => { }, i => i % 2 == 0);
        Assert.True(cmd.CanExecute(4));
        Assert.False(cmd.CanExecute(3));
    }

    [Fact]
    public async Task Async_command_blocks_reentry_while_running()
    {
        var gate = new TaskCompletionSource();
        var runs = 0;
        var cmd = new AsyncRelayCommand(async () => { runs++; await gate.Task; });

        Assert.True(cmd.CanExecute(null));
        cmd.Execute(null);
        Assert.False(cmd.CanExecute(null));
        cmd.Execute(null); // ignored
        Assert.Equal(1, runs);

        gate.SetResult();
        await TestWait.UntilAsync(() => cmd.CanExecute(null), "command finished");
        Assert.Equal(1, runs);
    }

    [Fact]
    public async Task Async_command_respects_canExecute_predicate()
    {
        var allowed = false;
        var runs = 0;
        var cmd = new AsyncRelayCommand(() => { runs++; return Task.CompletedTask; }, () => allowed);
        cmd.Execute(null);
        Assert.Equal(0, runs);
        allowed = true;
        cmd.Execute(null);
        await TestWait.UntilAsync(() => runs == 1, "command ran");
    }
}

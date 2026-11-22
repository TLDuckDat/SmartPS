using System.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SmartPS.Services.OcrLisencePlate;

namespace SmartPS.Tests.Unit;

public sealed class EngineWatchdogTests
{
    private static EngineWatchdogOptions Options(int maxRestarts = 3, TimeSpan? delay = null) => new()
    {
        MaxRestarts = maxRestarts,
        RestartWindow = TimeSpan.FromMinutes(5),
        RestartDelays = new[] { delay ?? TimeSpan.Zero },
        StartupTimeout = TimeSpan.FromMilliseconds(120),
        ShutdownTimeout = TimeSpan.FromMilliseconds(120),
        RequestTimeout = TimeSpan.FromMilliseconds(500)
    };

    private static ProcessStartInfo Request() => new()
    {
        FileName = "fake-engine.exe",
        RedirectStandardOutput = true,
        RedirectStandardError = true
    };

    private static EngineStartRequest PersistentRequest() =>
        new("fake-engine.exe");

    private static async Task EventuallyAsync(Func<bool> predicate)
    {
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(3);
        while (!predicate() && DateTime.UtcNow < until)
            await Task.Delay(10);
        Assert.True(predicate());
    }

    [Fact]
    public async Task Dependency_injection_resolves_single_watchdog_for_ocr_service()
    {
        var services = new ServiceCollection();
        services.AddSingleton(Options());
        services.AddSingleton<IEngineWatchdogService, EngineWatchdogService>();
        services.AddSingleton<IOcrLicensePlateService, LicensePlateOcrService>();
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true
        });

        var watchdog = provider.GetRequiredService<IEngineWatchdogService>();
        var ocr = provider.GetRequiredService<IOcrLicensePlateService>();
        Assert.NotNull(ocr);
        Assert.Same(watchdog, provider.GetRequiredService<IEngineWatchdogService>());
        Assert.False(ocr.IsRunning);
    }

    [Fact]
    public void Restart_policy_is_loaded_from_configuration()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Ocr:Watchdog:MaxRestarts"] = "2",
                ["Ocr:Watchdog:RestartWindowSeconds"] = "90",
                ["Ocr:Watchdog:RestartDelaySeconds:0"] = "1",
                ["Ocr:Watchdog:RestartDelaySeconds:1"] = "4",
                ["Ocr:Watchdog:ReadySignal"] = "{\"event\":\"ready\"}"
            })
            .Build();

        var options = EngineWatchdogOptions.FromConfiguration(configuration);
        Assert.Equal(2, options.MaxRestarts);
        Assert.Equal(TimeSpan.FromSeconds(90), options.RestartWindow);
        Assert.Equal(new[] { TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(4) }, options.RestartDelays);
        Assert.Equal("{\"event\":\"ready\"}", options.ReadySignal);
    }

    [Fact]
    public async Task Restart_count_uses_a_sliding_window()
    {
        var options = new EngineWatchdogOptions
        {
            MaxRestarts = 1,
            RestartWindow = TimeSpan.FromMilliseconds(60),
            RestartDelays = new[] { TimeSpan.Zero },
            StartupTimeout = TimeSpan.FromMilliseconds(120),
            ShutdownTimeout = TimeSpan.FromMilliseconds(120)
        };
        var factory = new FakeFactory(Enumerable.Range(0, 3)
            .Select(_ => (Func<FakeProcess>)(() => new FakeProcess
            {
                CompleteOnStart = true,
                StartExitCode = 1
            })).ToArray());
        await using var watchdog = new EngineWatchdogService(options, factory, new FakeLogger());

        Assert.True((await watchdog.ExecuteRequestAsync(Request(), TimeSpan.FromSeconds(1))).Crashed);
        Assert.True((await watchdog.ExecuteRequestAsync(Request(), TimeSpan.FromSeconds(1))).Crashed);
        Assert.Equal(1, watchdog.RestartCount);
        await Task.Delay(100);

        Assert.True((await watchdog.ExecuteRequestAsync(Request(), TimeSpan.FromSeconds(1))).Crashed);
        Assert.Equal(1, watchdog.RestartCount);
        Assert.Equal(3, factory.Created.Count);
    }

    [Fact]
    public async Task Normal_one_shot_finishes_without_restart()
    {
        var factory = new FakeFactory(() => new FakeProcess { CompleteOnStart = true, StartExitCode = 0 });
        var logger = new FakeLogger();
        await using var watchdog = new EngineWatchdogService(Options(), factory, logger);

        var result = await watchdog.ExecuteRequestAsync(Request(), TimeSpan.FromSeconds(1));

        Assert.True(result.Succeeded);
        Assert.Equal(0, watchdog.RestartCount);
        Assert.Equal(EngineWatchdogState.Stopped, watchdog.State);
        Assert.Single(factory.Created);
        Assert.DoesNotContain(logger.Messages, value => value.Contains("Restart attempt"));
    }

    [Fact]
    public async Task One_crash_is_logged_and_next_request_recovers_without_replay()
    {
        var factory = new FakeFactory(
            () => new FakeProcess { CompleteOnStart = true, StartExitCode = 7, StderrOnStart = "model load failed" },
            () => new FakeProcess { CompleteOnStart = true, StartExitCode = 0 });
        var logger = new FakeLogger();
        await using var watchdog = new EngineWatchdogService(Options(), factory, logger);

        var failed = await watchdog.ExecuteRequestAsync(Request(), TimeSpan.FromSeconds(1));
        Assert.True(failed.Crashed);
        Assert.False(failed.Succeeded);
        Assert.Equal(7, failed.ExitCode);
        Assert.Single(factory.Created);

        var recovered = await watchdog.ExecuteRequestAsync(Request(), TimeSpan.FromSeconds(1));
        Assert.True(recovered.Succeeded);
        Assert.Equal(1, watchdog.RestartCount);
        Assert.Equal(2, factory.Created.Count);
        Assert.Contains(logger.Messages, value => value.Contains("Engine crashed") && value.Contains("ExitCode=7"));
        Assert.Contains(logger.Messages, value => value.Contains("Restart attempt 1/3"));
    }

    [Fact]
    public async Task Repeated_crashes_count_restarts_and_stop_at_limit()
    {
        var factory = new FakeFactory(Enumerable.Range(0, 5)
            .Select(_ => (Func<FakeProcess>)(() => new FakeProcess
            {
                CompleteOnStart = true,
                StartExitCode = 1
            })).ToArray());
        await using var watchdog = new EngineWatchdogService(Options(), factory, new FakeLogger());

        for (var i = 0; i < 4; i++)
            Assert.True((await watchdog.ExecuteRequestAsync(Request(), TimeSpan.FromSeconds(1))).Crashed);

        var blocked = await watchdog.ExecuteRequestAsync(Request(), TimeSpan.FromSeconds(1));
        Assert.False(blocked.Started);
        Assert.Equal(EngineWatchdogState.RestartLimitExceeded, watchdog.State);
        Assert.Equal(3, watchdog.RestartCount);
        Assert.Equal(4, factory.Created.Count);
        Assert.Contains("limit exceeded", watchdog.LastError!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Start_failure_uses_same_restart_budget_and_manual_reset()
    {
        var factory = new FakeFactory(
            () => new FakeProcess { StartException = new InvalidOperationException("missing model") },
            () => new FakeProcess { StartException = new InvalidOperationException("missing model") },
            () => new FakeProcess { CompleteOnStart = true, StartExitCode = 0 });
        var logger = new FakeLogger();
        await using var watchdog = new EngineWatchdogService(Options(maxRestarts: 1), factory, logger);

        Assert.False((await watchdog.ExecuteRequestAsync(Request(), TimeSpan.FromSeconds(1))).Started);
        Assert.False((await watchdog.ExecuteRequestAsync(Request(), TimeSpan.FromSeconds(1))).Started);
        Assert.False((await watchdog.ExecuteRequestAsync(Request(), TimeSpan.FromSeconds(1))).Started);
        Assert.Equal(EngineWatchdogState.RestartLimitExceeded, watchdog.State);
        Assert.Equal(2, factory.Created.Count);
        Assert.Contains(logger.Messages, value => value.Contains("missing model"));

        Assert.True(await watchdog.RestartManuallyAsync());
        Assert.True((await watchdog.ExecuteRequestAsync(Request(), TimeSpan.FromSeconds(1))).Succeeded);
    }

    [Fact]
    public async Task Exit_before_ready_is_startup_failure_and_retried()
    {
        var factory = new FakeFactory(
            () => new FakeProcess { CompleteOnStart = true, StartExitCode = 2 },
            () => new FakeProcess { EmitReadyOnStart = true });
        var logger = new FakeLogger();
        await using var watchdog = new EngineWatchdogService(Options(), factory, logger);

        Assert.True(await watchdog.StartAsync(PersistentRequest()));
        Assert.Equal(EngineWatchdogState.Ready, watchdog.State);
        Assert.Equal(1, watchdog.RestartCount);
        Assert.Contains(logger.Messages, value => value.Contains("before ready"));
    }

    [Fact]
    public async Task Persistent_crash_restarts_and_waits_for_ready_signal()
    {
        var first = new FakeProcess { EmitReadyOnStart = true };
        var second = new FakeProcess();
        var factory = new FakeFactory(() => first, () => second);
        var logger = new FakeLogger();
        await using var watchdog = new EngineWatchdogService(Options(), factory, logger);

        Assert.True(await watchdog.StartAsync(PersistentRequest()));
        first.Exit(5);
        await EventuallyAsync(() => factory.Created.Count == 2);
        Assert.NotEqual(EngineWatchdogState.Ready, watchdog.State);
        second.EmitStdout("{\"event\":\"ready\"}");
        await EventuallyAsync(() => watchdog.State == EngineWatchdogState.Ready);
        Assert.Equal(1, watchdog.RestartCount);
        Assert.Contains(logger.Messages, value => value.Contains("Engine crashed") && value.Contains("ExitCode=5"));
    }

    [Fact]
    public async Task Kill_during_ocr_fails_current_request_and_next_request_can_succeed()
    {
        var first = new FakeProcess();
        var factory = new FakeFactory(
            () => first,
            () => new FakeProcess { CompleteOnStart = true, StartExitCode = 0 });
        await using var watchdog = new EngineWatchdogService(Options(), factory, new FakeLogger());

        var pending = watchdog.ExecuteRequestAsync(Request(), TimeSpan.FromSeconds(1));
        await EventuallyAsync(() => first.Started);
        first.EmitStdout("JSON: partial-result.json");
        first.Exit(9);
        var failed = await pending;
        Assert.False(failed.Succeeded);
        Assert.True(failed.Crashed);
        Assert.Equal(9, failed.ExitCode);

        var next = await watchdog.ExecuteRequestAsync(Request(), TimeSpan.FromSeconds(1));
        Assert.True(next.Succeeded);
        Assert.Equal(2, factory.Created.Count);
    }

    [Fact]
    public async Task Busy_engine_does_not_restart_from_missing_ping_or_slow_request()
    {
        var process = new FakeProcess();
        var factory = new FakeFactory(() => process);
        await using var watchdog = new EngineWatchdogService(Options(), factory, new FakeLogger());

        var pending = watchdog.ExecuteRequestAsync(Request(), TimeSpan.FromSeconds(1));
        await EventuallyAsync(() => watchdog.State == EngineWatchdogState.Busy);
        await Task.Delay(180);
        Assert.Equal(EngineWatchdogState.Busy, watchdog.State);
        Assert.Equal(0, watchdog.RestartCount);
        Assert.Single(factory.Created);

        process.Exit(0);
        Assert.True((await pending).Succeeded);
    }

    [Fact]
    public async Task Shutdown_stops_engine_and_cancels_pending_restart()
    {
        var first = new FakeProcess { EmitReadyOnStart = true };
        var factory = new FakeFactory(() => first, () => new FakeProcess { EmitReadyOnStart = true });
        await using var watchdog = new EngineWatchdogService(
            Options(delay: TimeSpan.FromMilliseconds(250)), factory, new FakeLogger());

        Assert.True(await watchdog.StartAsync(PersistentRequest()));
        first.Exit(1);
        await EventuallyAsync(() => watchdog.State == EngineWatchdogState.Restarting);
        await watchdog.StopAsync();
        await Task.Delay(320);
        Assert.Equal(EngineWatchdogState.Stopped, watchdog.State);
        Assert.Single(factory.Created);
        Assert.False(await watchdog.StartAsync(PersistentRequest()));
    }

    [Fact]
    public async Task Concurrent_starts_only_create_one_process()
    {
        var factory = new FakeFactory(() => new FakeProcess { EmitReadyOnStart = true });
        await using var watchdog = new EngineWatchdogService(Options(), factory, new FakeLogger());

        var results = await Task.WhenAll(
            watchdog.StartAsync(PersistentRequest()),
            watchdog.StartAsync(PersistentRequest()));

        Assert.All(results, Assert.True);
        Assert.Single(factory.Created);
        Assert.Equal(EngineWatchdogState.Ready, watchdog.State);
    }

    [Fact]
    public async Task Duplicate_exit_notifications_during_restart_do_not_create_duplicate_engines()
    {
        var first = new FakeProcess { EmitReadyOnStart = true };
        var factory = new FakeFactory(
            () => first,
            () => new FakeProcess { EmitReadyOnStart = true });
        await using var watchdog = new EngineWatchdogService(
            Options(delay: TimeSpan.FromMilliseconds(80)), factory, new FakeLogger());

        Assert.True(await watchdog.StartAsync(PersistentRequest()));
        first.Exit(1);
        first.NotifyExitAgain();
        await EventuallyAsync(() => watchdog.State == EngineWatchdogState.Ready && factory.Created.Count == 2);
        Assert.Equal(1, watchdog.RestartCount);
        Assert.Equal(2, factory.Created.Count);
    }

    [Fact]
    public async Task Persistent_crash_loop_stops_at_three_restarts()
    {
        var factory = new FakeFactory(Enumerable.Range(0, 5)
            .Select(_ => (Func<FakeProcess>)(() => new FakeProcess { EmitReadyOnStart = true })).ToArray());
        await using var watchdog = new EngineWatchdogService(Options(), factory, new FakeLogger());

        Assert.True(await watchdog.StartAsync(PersistentRequest()));
        for (var index = 0; index < 4; index++)
        {
            var current = factory.Created[index];
            current.Exit(1);
            if (index < 3)
                await EventuallyAsync(() => factory.Created.Count == index + 2 && watchdog.State == EngineWatchdogState.Ready);
        }

        await EventuallyAsync(() => watchdog.State == EngineWatchdogState.RestartLimitExceeded);
        Assert.Equal(3, watchdog.RestartCount);
        Assert.Equal(4, factory.Created.Count);
    }

    private sealed class FakeFactory(params Func<FakeProcess>[] plans) : IEngineProcessFactory
    {
        private readonly Queue<Func<FakeProcess>> _plans = new(plans);
        private readonly List<FakeProcess> _created = new();
        public IReadOnlyList<FakeProcess> Created
        {
            get { lock (_created) return _created.ToArray(); }
        }

        public IEngineProcess Create(ProcessStartInfo startInfo)
        {
            lock (_created)
            {
                var process = _plans.Dequeue()();
                _created.Add(process);
                return process;
            }
        }
    }

    private sealed class FakeLogger : IEngineWatchdogLogger
    {
        private readonly List<string> _messages = new();
        public IReadOnlyList<string> Messages
        {
            get { lock (_messages) return _messages.ToArray(); }
        }

        public void Info(string message) => Add(message);
        public void Warning(string message, Exception? exception = null) => Add(message);
        public void Error(string message, Exception? exception = null) => Add(message + exception?.Message);
        private void Add(string message)
        {
            lock (_messages) _messages.Add(message);
        }
    }

    private sealed class FakeProcess : IEngineProcess
    {
        private static int _nextId = 1000;
        private readonly TaskCompletionSource<bool> _exit =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _hasExited;

        public FakeProcess() => Id = Interlocked.Increment(ref _nextId);
        public int Id { get; }
        public bool Started { get; private set; }
        public bool HasExited => Volatile.Read(ref _hasExited) != 0;
        public int? ExitCode { get; private set; }
        public bool CanWriteStandardInput => false;
        public bool CompleteOnStart { get; init; }
        public bool EmitReadyOnStart { get; init; }
        public int StartExitCode { get; init; }
        public string? StderrOnStart { get; init; }
        public Exception? StartException { get; init; }

        public event EventHandler? Exited;
        public event EventHandler<EngineOutputLineEventArgs>? StandardOutputReceived;
        public event EventHandler<EngineOutputLineEventArgs>? StandardErrorReceived;

        public Task StartAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (StartException != null) throw StartException;
            Started = true;
            if (EmitReadyOnStart) EmitStdout("{\"event\":\"ready\"}");
            if (StderrOnStart != null) EmitStderr(StderrOnStart);
            if (CompleteOnStart) Exit(StartExitCode);
            return Task.CompletedTask;
        }

        public Task WaitForExitAsync(CancellationToken cancellationToken = default)
            => Started ? _exit.Task.WaitAsync(cancellationToken) : throw new InvalidOperationException("Not started.");

        public Task DrainAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<bool> TrySendCommandAsync(string command, CancellationToken cancellationToken = default)
            => Task.FromResult(false);
        public void Kill(bool entireProcessTree = true) => Exit(-9);
        public void Dispose() { }

        public void EmitStdout(string line) => StandardOutputReceived?.Invoke(this, new EngineOutputLineEventArgs(line));
        public void EmitStderr(string line) => StandardErrorReceived?.Invoke(this, new EngineOutputLineEventArgs(line));
        public void NotifyExitAgain() => Exited?.Invoke(this, EventArgs.Empty);

        public void Exit(int exitCode)
        {
            if (Interlocked.Exchange(ref _hasExited, 1) != 0) return;
            ExitCode = exitCode;
            _exit.TrySetResult(true);
            Exited?.Invoke(this, EventArgs.Empty);
        }
    }
}

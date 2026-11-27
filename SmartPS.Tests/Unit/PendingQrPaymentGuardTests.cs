using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using SmartPS.DTOs.Payment;
using SmartPS.Models.GateControl;
using SmartPS.Models.Navigation;
using SmartPS.Models.Ocr;
using SmartPS.Models.Payment;
using SmartPS.Services.Audio;
using SmartPS.Services.Auth;
using SmartPS.Services.Dialog;
using SmartPS.Services.GateControl;
using SmartPS.Services.Localization;
using SmartPS.Services.OcrLisencePlate;
using SmartPS.Services.Payment;
using SmartPS.ViewModels;
using SmartPS.ViewModels.Dashboard;
using SmartPS.ViewModels.GateControl;

namespace SmartPS.Tests.Unit;

/// <summary>
/// P1: while a QR/VietQR payment is waiting at the gate, the main window refuses to sign out, exit or close the gate tab,
/// and a disposed gate view model never polls the payment gateway again.
/// </summary>
public class PendingQrPaymentGuardTests
{
    // ---- GateControlViewModel --------------------------------------------------------------------------------------

    private sealed class CountingPayment : IPaymentService
    {
        public int RefreshCalls { get; private set; }

        public Task<PaymentStatusResult> RefreshFromGatewayAsync(int paymentId, CancellationToken cancellationToken = default)
        {
            RefreshCalls++;
            return Task.FromResult(new PaymentStatusResult { Success = true, PaymentId = paymentId, Status = PaymentStatus.Pending });
        }

        public Task<PaymentCreationResult> CreatePaymentAsync(CreatePaymentRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PaymentStatusResult> GetPaymentStatusAsync(int paymentId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public bool CancelThrows { get; set; }

        public Task<PaymentStatusResult> CancelPaymentAsync(int paymentId, CancellationToken cancellationToken = default)
            => CancelThrows ? throw new InvalidOperationException("connection lost") : throw new NotSupportedException();
        public Task<PaymentStatusResult> ConfirmPaymentReceivedAsync(int paymentId, int actorUserId = 0, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PaymentStatusResult> ConfirmManualRefundAsync(int paymentId, string? reason = null, int actorUserId = 0, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<WebhookProcessResult> ProcessWebhookAsync(string rawPayload, string? signature, string provider, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<List<PaymentHistoryItem>> GetPaymentHistoryAsync(PaymentHistoryFilterRequest? filter = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PaymentDetailsResult?> GetPaymentDetailsAsync(int paymentId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class NullOcr : IOcrLicensePlateService
    {
        public bool IsRunning => false;
        public string? EngineExecutablePath => null;
        public Task<bool> EnsureEngineStartedAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<OcrPlateResponse> RecognizePlateAsync(string imagePath, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task StopEngineAsync() => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class NullCamera : ICameraWatcherService
    {
        public bool IsActive => false;
        public string InCameraDirectory => string.Empty;
        public string OutCameraDirectory => string.Empty;
        public event Action<string>? ImageArrivedAtInLane { add { } remove { } }
        public event Action<string>? ImageArrivedAtOutLane { add { } remove { } }
        public void Start() { }
        public void Stop() { }
        public void Dispose() { }
    }

    private sealed class SilentAudio : IAudioAlertService
    {
        public void PlaySuccessAlert() { }
        public void PlayWarningAlert() { }
        public void PlayErrorAlert() { }
    }

    private static (GateControlViewModel Vm, CountingPayment Payment, FakeDialogService Dialog) CreateGateVmWithDialog()
    {
        var context = new CurrentUserContext();
        context.SetUser(TestUsers.Operator());
        var payment = new CountingPayment();
        var dialog = new FakeDialogService();
        var vm = new GateControlViewModel(
            new NullOcr(), new FakeGateControlService(), new NullCamera(), dialog,
            new FakeLocalizationService(), new FakeAuthService(context), new PermissionService(context),
            new SilentAudio(), payment);
        return (vm, payment, dialog);
    }

    private static (GateControlViewModel Vm, CountingPayment Payment) CreateGateVm()
    {
        var context = new CurrentUserContext();
        context.SetUser(TestUsers.Operator());
        var payment = new CountingPayment();
        var vm = new GateControlViewModel(
            new NullOcr(), new FakeGateControlService(), new NullCamera(), new FakeDialogService(),
            new FakeLocalizationService(), new FakeAuthService(context), new PermissionService(context),
            new SilentAudio(), payment);
        return (vm, payment);
    }

    private static Task InvokePollTickAsync(GateControlViewModel vm)
    {
        var tick = typeof(GateControlViewModel).GetMethod("OnVietQrPollTick", BindingFlags.Instance | BindingFlags.NonPublic)!;
        tick.Invoke(vm, new object?[] { null, EventArgs.Empty });
        return Task.Delay(100); // async void: give the continuation time to run
    }

    [Fact]
    public void A_waiting_QR_payment_is_pending_work_until_it_is_paid_or_closed()
    {
        var (vm, _) = CreateGateVm();
        Assert.False(vm.HasPendingQrPayment);

        vm.IsVietQrModalOpen = true;
        Assert.True(vm.HasPendingQrPayment);
        Assert.True(((IPendingWorkGuard)vm).HasPendingWork);

        vm.IsVietQrPaidSuccess = true;
        Assert.False(vm.HasPendingQrPayment);

        vm.IsVietQrPaidSuccess = false;
        vm.IsVietQrModalOpen = false;
        Assert.False(vm.HasPendingQrPayment);
    }

    [Fact]
    public async Task A_poll_tick_asks_the_gateway_while_the_view_model_is_alive()
    {
        var (vm, payment) = CreateGateVm();
        vm.IsVietQrModalOpen = true;
        vm.VietQrPaymentId = 77;

        await InvokePollTickAsync(vm); // first tick only waits for the customer to scan
        await InvokePollTickAsync(vm);

        Assert.True(payment.RefreshCalls >= 1);
    }

    [Fact]
    public async Task A_tick_after_dispose_never_calls_the_payment_gateway()
    {
        var (vm, payment) = CreateGateVm();
        vm.IsVietQrModalOpen = true;
        vm.VietQrPaymentId = 77;

        vm.Dispose();
        await InvokePollTickAsync(vm);
        await InvokePollTickAsync(vm);
        await InvokePollTickAsync(vm);

        Assert.Equal(0, payment.RefreshCalls);
        Assert.False(vm.HasPendingQrPayment);
    }

    [Fact]
    public void Dispose_is_idempotent()
    {
        var (vm, _) = CreateGateVm();

        vm.Dispose();
        var ex = Record.Exception(vm.Dispose);

        Assert.Null(ex);
    }

    // ---- DashboardViewModel ----------------------------------------------------------------------------------------

    private sealed class PendingStub : ViewModelBase, IPendingWorkGuard, IDisposable
    {
        public bool HasPendingWork { get; set; }
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }

    private sealed class PlainStub : ViewModelBase
    {
    }

    private sealed class Harness
    {
        public required CurrentUserContext Context { get; init; }
        public required FakeDialogService Dialog { get; init; }
        public required DashboardViewModel ViewModel { get; init; }
        public PendingStub Gate { get; } = new();
        public int LogoutRaised { get; set; }
        public int ExitRaised { get; set; }

        public void Open(NavigationItemType id) => ViewModel.NavigateCommand.Execute(ViewModel.NavItems.Single(i => i.Id == id));
    }

    private static Harness CreateDashboard()
    {
        var context = new CurrentUserContext();
        var dialog = new FakeDialogService();
        var services = new ServiceCollection();
        services.AddSingleton<ICurrentUserContext>(context);
        services.AddSingleton<IPermissionService, PermissionService>();
        services.AddSingleton<IAuthService, FakeAuthService>();
        services.AddSingleton<IDialogService>(dialog);
        services.AddSingleton<ILocalizationService, FakeLocalizationService>();
        services.AddSingleton<IAuditService>(new FakeAuditService());
        var provider = services.BuildServiceProvider();

        var vm = ActivatorUtilities.CreateInstance<DashboardViewModel>(provider);
        var harness = new Harness { Context = context, Dialog = dialog, ViewModel = vm };
        vm.ViewModelFactory = type => type == NavigationItemType.GateControl ? harness.Gate : new PlainStub();
        vm.LogoutRequested += () => harness.LogoutRaised++;
        vm.ExitRequested += () => harness.ExitRaised++;
        context.SetUser(TestUsers.Operator());
        return harness;
    }

    private static async Task WaitAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition() && DateTime.UtcNow < deadline) await Task.Delay(20);
    }

    [Fact]
    public async Task Logout_is_blocked_with_a_warning_while_a_QR_payment_is_pending()
    {
        var h = CreateDashboard();
        h.Open(NavigationItemType.GateControl);
        h.Gate.HasPendingWork = true;

        h.ViewModel.LogoutCommand.Execute(null);
        await Task.Delay(100);

        Assert.Equal(0, h.LogoutRaised);
        Assert.NotNull(h.Context.User);
        Assert.Contains("Msg_MainMenu_PendingQrBlocks", Assert.Single(h.Dialog.Warnings));
        Assert.False(h.Gate.Disposed);
    }

    [Fact]
    public async Task Logout_proceeds_and_disposes_open_screens_once_nothing_is_pending()
    {
        var h = CreateDashboard();
        h.Open(NavigationItemType.GateControl);

        h.ViewModel.LogoutCommand.Execute(null);
        await WaitAsync(() => h.LogoutRaised > 0);

        Assert.Equal(1, h.LogoutRaised);
        Assert.Null(h.Context.User);
        Assert.True(h.Gate.Disposed);
        Assert.Empty(h.Dialog.Warnings);
    }

    [Fact]
    public async Task Exit_is_blocked_while_a_QR_payment_is_pending()
    {
        var h = CreateDashboard();
        h.Open(NavigationItemType.GateControl);
        h.Gate.HasPendingWork = true;

        h.ViewModel.ExitCommand.Execute(null);
        await Task.Delay(100);

        Assert.Equal(0, h.ExitRaised);
        Assert.NotNull(h.Context.User);
        Assert.Single(h.Dialog.Warnings);
    }

    [Fact]
    public async Task Exit_proceeds_when_nothing_is_pending()
    {
        var h = CreateDashboard();
        h.Open(NavigationItemType.GateControl);

        h.ViewModel.ExitCommand.Execute(null);
        await WaitAsync(() => h.ExitRaised > 0);

        Assert.Equal(1, h.ExitRaised);
        Assert.True(h.Gate.Disposed);
    }

    [Fact]
    public void The_gate_tab_cannot_be_closed_while_a_QR_payment_is_pending_but_other_tabs_can()
    {
        var h = CreateDashboard();
        h.Open(NavigationItemType.GateControl);
        h.Open(NavigationItemType.Shifts);
        h.Gate.HasPendingWork = true;
        var gateTab = h.ViewModel.OpenTabs.Single(t => t.Item.Id == NavigationItemType.GateControl);
        var shiftTab = h.ViewModel.OpenTabs.Single(t => t.Item.Id == NavigationItemType.Shifts);

        h.ViewModel.CloseTabCommand.Execute(gateTab);
        Assert.Contains(gateTab, h.ViewModel.OpenTabs);
        Assert.Single(h.Dialog.Warnings);

        h.ViewModel.CloseTabCommand.Execute(shiftTab);
        Assert.DoesNotContain(shiftTab, h.ViewModel.OpenTabs);
    }

    [Fact]
    public void Close_all_tabs_is_blocked_while_a_QR_payment_is_pending_and_works_afterwards()
    {
        var h = CreateDashboard();
        h.Open(NavigationItemType.GateControl);
        h.Open(NavigationItemType.Shifts);
        h.Gate.HasPendingWork = true;

        h.ViewModel.CloseAllTabsCommand.Execute(null);
        Assert.Equal(2, h.ViewModel.OpenTabs.Count);
        Assert.Single(h.Dialog.Warnings);

        h.Gate.HasPendingWork = false;
        h.ViewModel.CloseAllTabsCommand.Execute(null);
        Assert.Empty(h.ViewModel.OpenTabs);
    }

    [Fact]
    public void Closing_the_main_window_is_blocked_while_a_QR_payment_is_pending()
    {
        var h = CreateDashboard();
        h.Open(NavigationItemType.GateControl);

        Assert.False(h.ViewModel.IsClosingBlockedByPendingWork());

        h.Gate.HasPendingWork = true;
        Assert.True(h.ViewModel.IsClosingBlockedByPendingWork());
        Assert.Single(h.Dialog.Warnings);
    }

    [Fact]
    public async Task Cancelling_a_QR_payment_when_the_connection_is_lost_still_closes_the_modal_and_warns()
    {
        var (vm, payment, dialog) = CreateGateVmWithDialog();
        payment.CancelThrows = true;
        vm.IsVietQrModalOpen = true;
        vm.VietQrPaymentId = 77;

        vm.CancelVietQrPaymentCommand.Execute(null);
        await WaitAsync(() => !vm.IsVietQrModalOpen);

        Assert.False(vm.IsVietQrModalOpen);
        Assert.False(vm.HasPendingQrPayment);
        Assert.Contains("Msg_GateUi_QrCancelFailed", Assert.Single(dialog.Warnings));
    }

    [Fact]
    public void Losing_the_gate_permission_closes_the_gate_tab_and_releases_its_pending_QR_so_the_user_can_sign_out()
    {
        var h = CreateDashboard();
        h.Open(NavigationItemType.GateControl);
        h.Gate.HasPendingWork = true;

        h.Context.SetUser(TestUsers.Build("Operator", "Parking.View", "Report.View"));

        Assert.DoesNotContain(h.ViewModel.OpenTabs, t => t.Item.Id == NavigationItemType.GateControl);
        Assert.True(h.Gate.Disposed);
        Assert.False(h.ViewModel.IsClosingBlockedByPendingWork());
    }
}

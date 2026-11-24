using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SmartPS.Models.Ocr;
using SmartPS.Services.Localization;
using SmartPS.Services.Authorization;
using SmartPS.Services.Common;
using SmartPS.Services.OcrLisencePlate;
using SmartPS.Services.Payment;
using SmartPS.Services.Payment.Mock;
using SmartPS.Services.Payment.Webhook;
using SmartPS.Services.Settings;
using SmartPS.ViewModels.Settings;

namespace SmartPS.Tests.Unit;

/// <summary>Các test đổi AppMode.IsDeveloperMode (biến tĩnh toàn cục) nên không chạy song song với test khác.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class GlobalStateCollection
{
    public const string Name = "GlobalState";
}

/// <summary>
/// Cài đặt hệ thống: nạp tham số vận hành, lưu (chỉ người có Settings.Manage, lỗi theo loại lỗi dịch vụ),
/// chữ tình trạng cho bản khách hàng / bản nhà phát triển và nút thử đọc biển số.
/// </summary>
[Collection(GlobalStateCollection.Name)]
public class SettingsViewModelTests : IDisposable
{
    private sealed class FakeSettingsService : ISystemSettingsService
    {
        public OperationalSettings Current { get; set; } = new(48, 2);
        public DatabaseStatus Status { get; set; } = new(true, "srv", "db", "16.0", 12, 0, "202611_Last", null);
        public OperationResult UpdateResult { get; set; } = OperationResult.Ok();
        public List<OperationalSettings> Updates { get; } = new();
        public int GetCalls { get; private set; }

        public Task<OperationalSettings> GetOperationalSettingsAsync(CancellationToken cancellationToken = default)
        {
            GetCalls++;
            return Task.FromResult(Current);
        }

        public Task<OperationResult> UpdateOperationalSettingsAsync(OperationalSettings settings, CancellationToken cancellationToken = default)
        {
            Updates.Add(settings);
            if (UpdateResult.Success)
            {
                Current = settings;
            }

            return Task.FromResult(UpdateResult);
        }

        public Task<DatabaseStatus> GetDatabaseStatusAsync(CancellationToken cancellationToken = default) => Task.FromResult(Status);
    }

    private sealed class FakeOcr : IOcrLicensePlateService
    {
        public bool Available { get; set; } = true;
        public string? Path { get; set; } = @"C:\ocr\engine.exe";
        public OcrPlateResponse Response { get; set; } = new() { Status = "success" };
        public List<string> Recognized { get; } = new();
        public bool IsRunning => Available;
        public string? EngineExecutablePath => Path;
        public Task<bool> EnsureEngineStartedAsync(CancellationToken cancellationToken = default) => Task.FromResult(Available);

        public Task<OcrPlateResponse> RecognizePlateAsync(string imagePath, CancellationToken cancellationToken = default)
        {
            Recognized.Add(imagePath);
            return Task.FromResult(Response);
        }

        public Task StopEngineAsync() => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class LiveGateway : IPaymentGateway
    {
        public string ProviderName => "Live";
        public Task<PaymentGatewayCreateResult> CreatePaymentAsync(PaymentGatewayCreateRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PaymentGatewayVerifyResult> VerifyPaymentAsync(PaymentGatewayVerifyRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> VerifyWebhookSignatureAsync(string payload, string signature, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public PaymentGatewayWebhookParseResult ParseWebhook(string payload) => throw new NotSupportedException();
    }

    private sealed class PathDialog : SmartPS.Services.Dialog.IDialogService
    {
        public string? Picked { get; set; }
        public List<string> Successes { get; } = new();
        public List<string> Warnings { get; } = new();
        public List<string> Errors { get; } = new();
        public void ShowSuccess(string message, string? title = null) => Successes.Add(message);
        public void ShowInfo(string message, string? title = null) { }
        public void ShowWarning(string message, string? title = null) => Warnings.Add(message);
        public void ShowError(string message, string? title = null) => Errors.Add(message);
        public bool ShowConfirm(string message, string? title = null, string? confirmText = null, string? cancelText = null) => true;
        public bool ShowYesNo(string message, string? title = null, string? yesText = null, string? noText = null) => true;
        public Task<bool> ShowEditUserDialogAsync(SmartPS.Models.Auth.User user, IEnumerable<SmartPS.Models.Auth.Role> availableRoles) => Task.FromResult(false);
        public Task<bool> ShowUserProfileDialogAsync() => Task.FromResult(false);
        public string? ShowOpenFileDialog(string filter = "", string? title = null, string? initialDirectory = null) => Picked;
    }

    private sealed record Harness(SettingsViewModel Vm, FakeSettingsService Settings, FakeOcr Ocr, PathDialog Dialogs);

    private readonly bool _previousMode = AppMode.IsDeveloperMode;

    public void Dispose() => AppMode.IsDeveloperMode = _previousMode;

    private static PaymentWebhookServer NewWebhook(string? prefix = null)
    {
        var data = new Dictionary<string, string?>();
        if (prefix is not null)
        {
            data["PaymentWebhook:Prefix"] = prefix;
        }

        return new PaymentWebhookServer(new ServiceCollection().BuildServiceProvider(),
            new ConfigurationBuilder().AddInMemoryCollection(data).Build());
    }

    private static Harness Create(Models.Auth.User user, bool developerMode = false, IPaymentGateway? gateway = null)
    {
        AppMode.IsDeveloperMode = developerMode;
        var context = new CurrentUserContext();
        context.SetUser(user);
        var settings = new FakeSettingsService();
        var ocr = new FakeOcr();
        var dialogs = new PathDialog();
        var vm = new SettingsViewModel(settings, ocr, gateway ?? new MockPaymentGateway(), NewWebhook(), dialogs, new PermissionService(context));
        return new Harness(vm, settings, ocr, dialogs);
    }

    private static Models.Auth.User Admin() => TestUsers.AdminWithoutGrants();

    private static Models.Auth.User Manager() => TestUsers.Manager();

    // ---- construction & loading ---------------------------------------------------------------------------------

    [Fact]
    public void Constructor_rejects_null_dependencies()
    {
        var ctx = new CurrentUserContext();
        var s = new FakeSettingsService();
        var o = new FakeOcr();
        var g = new MockPaymentGateway();
        var w = NewWebhook();
        var d = new PathDialog();
        var p = new PermissionService(ctx);

        Assert.Throws<ArgumentNullException>(() => new SettingsViewModel(null!, o, g, w, d, p));
        Assert.Throws<ArgumentNullException>(() => new SettingsViewModel(s, null!, g, w, d, p));
        Assert.Throws<ArgumentNullException>(() => new SettingsViewModel(s, o, null!, w, d, p));
        Assert.Throws<ArgumentNullException>(() => new SettingsViewModel(s, o, g, null!, d, p));
        Assert.Throws<ArgumentNullException>(() => new SettingsViewModel(s, o, g, w, null!, p));
        Assert.Throws<ArgumentNullException>(() => new SettingsViewModel(s, o, g, w, d, null!));
    }

    [Fact]
    public void Load_fills_operational_settings_and_health_flags()
    {
        var h = Create(Admin());

        Assert.Equal(48, h.Vm.OverstayThresholdHours);
        Assert.Equal(2, h.Vm.MaxVehiclesPerHousehold);
        Assert.True(h.Vm.IsDatabaseOnline);
        Assert.True(h.Vm.IsOcrAvailable);
        Assert.False(h.Vm.IsWebhookRunning);
        Assert.Equal(AppText.Get("Str_SetUi_OverstayRange", 1, 720), h.Vm.OverstayRangeHint);
        Assert.Equal(AppText.Get("Str_SetUi_VehiclesRange", 1, 20), h.Vm.VehiclesRangeHint);
    }

    [Fact]
    public void Customer_mode_shows_only_ok_or_error_without_technical_detail()
    {
        var h = Create(Admin(), developerMode: false);

        Assert.Equal(AppText.Get("Str_SetUi_StatusOk"), h.Vm.DatabaseSummary);
        Assert.Equal(string.Empty, h.Vm.DatabaseDetail);
        Assert.Equal(AppText.Get("Str_SetUi_StatusOk"), h.Vm.OcrSummary);
        Assert.Equal(string.Empty, h.Vm.OcrDetail);
        Assert.Equal(string.Empty, h.Vm.WebhookSummary);
    }

    [Fact]
    public async Task Customer_mode_reports_database_and_ocr_problems_plainly()
    {
        var h = Create(Admin(), developerMode: false);
        h.Settings.Status = new DatabaseStatus(false, "srv", "db", null, 0, 0, null, "secret connection error");
        h.Ocr.Available = false;

        await h.Vm.LoadDataAsync();

        Assert.False(h.Vm.IsDatabaseOnline);
        Assert.False(h.Vm.IsOcrAvailable);
        Assert.Equal(AppText.Get("Str_SetUi_StatusError"), h.Vm.DatabaseSummary);
        Assert.Equal(AppText.Get("Str_SetUi_StatusError"), h.Vm.OcrSummary);
        Assert.DoesNotContain("secret", h.Vm.DatabaseDetail);
    }

    [Fact]
    public void Developer_mode_shows_database_and_engine_detail()
    {
        var h = Create(Admin(), developerMode: true);

        Assert.Equal(AppText.Get("Str_SetUi_DbOnlineApplied", 12), h.Vm.DatabaseSummary);
        Assert.Equal(AppText.Get("Str_SetUi_DbDetail", "srv", "db", "16.0", "202611_Last"), h.Vm.DatabaseDetail);
        Assert.Equal(AppText.Get("Str_SetUi_OcrReady"), h.Vm.OcrSummary);
        Assert.Equal(@"C:\ocr\engine.exe", h.Vm.OcrDetail);
        Assert.Contains("http://localhost", h.Vm.WebhookSummary);
    }

    [Fact]
    public async Task Developer_mode_flags_pending_migrations()
    {
        var h = Create(Admin(), developerMode: true);
        h.Settings.Status = new DatabaseStatus(true, "srv", "db", "16.0", 10, 3, "x", null);

        await h.Vm.LoadDataAsync();

        Assert.Equal(AppText.Get("Str_SetUi_DbOnlinePending", 3), h.Vm.DatabaseSummary);
    }

    [Fact]
    public async Task Developer_mode_shows_offline_server_and_error()
    {
        var h = Create(Admin(), developerMode: true);
        h.Settings.Status = new DatabaseStatus(false, "srv", "db", null, 0, 0, null, "timeout");
        h.Ocr.Available = false;

        await h.Vm.LoadDataAsync();

        Assert.Equal(AppText.Get("Str_SetUi_DbOffline"), h.Vm.DatabaseSummary);
        Assert.Equal("srv / db · timeout", h.Vm.DatabaseDetail);
        Assert.Equal(AppText.Get("Str_SetUi_OcrMissing"), h.Vm.OcrSummary);
        Assert.Equal(AppText.Get("Str_SetUi_OcrMissingHint"), h.Vm.OcrDetail);
    }

    [Fact]
    public void Payment_mode_text_depends_on_gateway_and_developer_mode()
    {
        var demoCustomer = Create(Admin(), developerMode: false);
        Assert.False(demoCustomer.Vm.IsPaymentLive);
        Assert.Equal(AppText.Get("Str_SetUi_PaymentTrial"), demoCustomer.Vm.PaymentSummary);
        Assert.Equal(AppText.Get("Str_SetUi_PayOsDemoDetail"), demoCustomer.Vm.PaymentDetail);

        var demoDev = Create(Admin(), developerMode: true);
        Assert.Equal(AppText.Get("Str_SetUi_PayOsDemo"), demoDev.Vm.PaymentSummary);

        var liveCustomer = Create(Admin(), developerMode: false, gateway: new LiveGateway());
        Assert.True(liveCustomer.Vm.IsPaymentLive);
        Assert.Equal(AppText.Get("Str_SetUi_StatusOk"), liveCustomer.Vm.PaymentSummary);
        Assert.Equal(AppText.Get("Str_SetUi_PayOsLiveDetail"), liveCustomer.Vm.PaymentDetail);

        var liveDev = Create(Admin(), developerMode: true, gateway: new LiveGateway());
        Assert.Equal(AppText.Get("Str_SetUi_PayOsLive"), liveDev.Vm.PaymentSummary);
    }

    [Fact]
    public void Refresh_command_reloads_from_the_service()
    {
        var h = Create(Admin());
        h.Settings.Current = new OperationalSettings(72, 5);

        h.Vm.RefreshCommand.Execute(null);

        Assert.Equal(72, h.Vm.OverstayThresholdHours);
        Assert.Equal(5, h.Vm.MaxVehiclesPerHousehold);
    }

    // ---- save & permissions -------------------------------------------------------------------------------------

    [Fact]
    public void Admin_can_manage_and_saving_sends_both_values_then_reloads()
    {
        var h = Create(Admin());
        h.Vm.OverstayThresholdHours = 96;
        h.Vm.MaxVehiclesPerHousehold = 4;

        Assert.True(h.Vm.CanManage);
        Assert.True(h.Vm.SaveCommand.CanExecute(null));
        h.Vm.SaveCommand.Execute(null);

        Assert.Equal(new OperationalSettings(96, 4), Assert.Single(h.Settings.Updates));
        Assert.Equal(AppText.Get("Msg_SetUi_Saved"), Assert.Single(h.Dialogs.Successes));
        Assert.Equal(96, h.Vm.OverstayThresholdHours);
    }

    [Fact]
    public void Manager_without_Settings_Manage_cannot_save()
    {
        var h = Create(Manager());
        h.Vm.OverstayThresholdHours = 96;

        Assert.False(h.Vm.CanManage);
        Assert.False(h.Vm.SaveCommand.CanExecute(null));
        h.Vm.SaveCommand.Execute(null);

        Assert.Empty(h.Settings.Updates);
    }

    [Fact]
    public void User_with_only_Settings_Manage_can_save()
    {
        var h = Create(TestUsers.Build("Config", Constants.Permissions.SettingsManage));
        Assert.True(h.Vm.SaveCommand.CanExecute(null));
    }

    [Fact]
    public void Service_permission_denied_shows_warning_and_no_success()
    {
        var h = Create(Admin());
        h.Settings.UpdateResult = OperationResult.Fail(OperationError.PermissionDenied, "x");

        h.Vm.SaveCommand.Execute(null);

        Assert.Equal(AppText.Get("Msg_SetUi_NoPermission"), Assert.Single(h.Dialogs.Warnings));
        Assert.Empty(h.Dialogs.Successes);
    }

    [Fact]
    public void Validation_failure_shows_the_service_message_as_warning()
    {
        var h = Create(Admin());
        h.Settings.UpdateResult = OperationResult.Fail(OperationError.Validation, "Số giờ quá hạn phải từ 1 đến 720.");
        h.Vm.OverstayThresholdHours = 0;

        h.Vm.SaveCommand.Execute(null);

        Assert.Equal("Số giờ quá hạn phải từ 1 đến 720.", Assert.Single(h.Dialogs.Warnings));
        Assert.Equal(0, h.Vm.OverstayThresholdHours);
    }

    [Fact]
    public void Database_failure_shows_error_with_reason()
    {
        var h = Create(Admin());
        h.Settings.UpdateResult = OperationResult.Fail(OperationError.DatabaseError, "deadlock");

        h.Vm.SaveCommand.Execute(null);

        Assert.Equal(AppText.Get("Msg_SetUi_SaveFailed", "deadlock"), Assert.Single(h.Dialogs.Errors));
    }

    // ---- OCR test -----------------------------------------------------------------------------------------------

    [Fact]
    public void Ocr_test_is_disabled_when_the_engine_is_not_available()
    {
        var h = Create(Admin());
        h.Ocr.Available = false;
        h.Vm.RefreshCommand.Execute(null);

        Assert.False(h.Vm.TestOcrCommand.CanExecute(null));
    }

    [Fact]
    public void Ocr_test_without_picking_an_image_does_nothing()
    {
        var h = Create(Admin());
        h.Dialogs.Picked = null;

        h.Vm.TestOcrCommand.Execute(null);

        Assert.Empty(h.Ocr.Recognized);
        Assert.Equal(string.Empty, h.Vm.OcrTestResult);
        Assert.False(h.Vm.IsOcrTesting);
    }

    [Fact]
    public void Ocr_test_shows_the_recognised_plate()
    {
        var h = Create(Admin());
        h.Dialogs.Picked = @"C:\img\xe.jpg";
        h.Ocr.Response = new OcrPlateResponse
        {
            Status = "success",
            Plates = { new OcrPlateItem { PlateText = "51F-123.45", OcrConfidence = 0.93 } },
            Processing = new OcrProcessingInfo { TotalMs = 1500 }
        };

        h.Vm.TestOcrCommand.Execute(null);

        Assert.Equal(@"C:\img\xe.jpg", Assert.Single(h.Ocr.Recognized));
        Assert.Contains("51F-123.45", h.Vm.OcrTestResult);
        Assert.False(h.Vm.IsOcrTesting);
    }

    [Fact]
    public void Ocr_test_reports_failure_when_no_plate_found()
    {
        var h = Create(Admin());
        h.Dialogs.Picked = @"C:\img\xe.jpg";
        h.Ocr.Response = new OcrPlateResponse { Status = "error", Error = new OcrErrorInfo { Message = "no plate" } };

        h.Vm.TestOcrCommand.Execute(null);

        Assert.Equal(AppText.Get("Str_SetUi_OcrFailed", "no plate"), h.Vm.OcrTestResult);
        Assert.False(h.Vm.IsOcrTesting);
    }

    [Fact]
    public void Static_paths_and_version_are_filled()
    {
        var h = Create(Admin());
        Assert.EndsWith(Path.Combine("Storage", "Captures"), h.Vm.CaptureStoragePath);
        Assert.False(string.IsNullOrWhiteSpace(h.Vm.AppVersion));
    }
}

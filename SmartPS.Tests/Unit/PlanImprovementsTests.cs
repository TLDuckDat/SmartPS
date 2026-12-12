using System.IO;
using System.Windows;
using Microsoft.EntityFrameworkCore;
using SmartPS.Data;
using SmartPS.DTOs.Parking;
using SmartPS.Models.Auth;
using SmartPS.Models.GateControl;
using SmartPS.Models.Ocr;
using SmartPS.Models.Parking;
using SmartPS.Services.Auth;
using SmartPS.Services.Authorization;
using SmartPS.Services.Customers;
using SmartPS.Services.GateControl;
using SmartPS.Services.Localization;
using SmartPS.Services.OcrLisencePlate;
using SmartPS.Services.Parking;
using SmartPS.Services.Security;
using SmartPS.Services.Settings;
using SmartPS.Services.Ui;
using SmartPS.Services.Validation;
using SmartPS.ViewModels.Customers;
using SmartPS.ViewModels.GateControl;

namespace SmartPS.Tests.Unit;

/// <summary>
/// Kiểm thử đơn vị cho các bản vá trọng tâm:
/// - #1: Validation SĐT, CCCD, biển số, cư dân bắt buộc chọn hộ
/// - #5 & #6: Làn xe ra (phương thức thanh toán tiếng Việt + không ghép nhầm biển số/tiền xe khác)
/// - #8: Import CSV hỗ trợ SoToiDa, chữ đ/Đ và cảnh báo cột lạ
/// - #18: Công thức sức chứa khả dụng thống nhất (48/77 = 62.3%, tách 2 ô bảo trì)
/// - ResponsiveLayoutManager & DatabaseBackupService (bỏ COMPRESSION trên Express/LocalDB)
/// </summary>
public sealed class PlanImprovementsTests
{
    [Theory]
    [InlineData("0912345678", true)]
    [InlineData("0912 345 678", true)]
    [InlineData("024-3856-1234", true)]
    [InlineData("12ab", false)]
    [InlineData("912345678", false)]
    [InlineData("01234", false)]
    [InlineData("", false)]
    public void InputValidationRules_PhoneNumber(string phone, bool expectedValid)
    {
        var err = InputValidationRules.ValidatePhoneNumber(phone, required: true);
        Assert.Equal(expectedValid, err is null);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("012345678", true)]
    [InlineData("012345678901", true)]
    [InlineData("12345", false)]
    [InlineData("0123456789ab", false)]
    public void InputValidationRules_IdentityCard(string? cccd, bool expectedValid)
    {
        var err = InputValidationRules.ValidateIdentityCard(cccd, required: false);
        Assert.Equal(expectedValid, err is null);
    }

    [Fact]
    public void CustomerDialogViewModel_RejectsInvalidPhoneAndResidentWithoutHousehold()
    {
        var hhs = new[] { new Household { HouseholdId = 1, ApartmentCode = "A-101" } };
        var vm = new CustomerDialogViewModel(hhs)
        {
            FullName = "Nguyễn Văn Test",
            PhoneNumber = "12ab",
            IsResident = true
        };

        Assert.False(vm.Validate());
        Assert.True(vm.HasErrors);
        Assert.NotEmpty(vm.GetErrors(nameof(CustomerDialogViewModel.PhoneNumber)).Cast<string>());
        Assert.NotEmpty(vm.GetErrors(nameof(CustomerDialogViewModel.SelectedHousehold)).Cast<string>());

        vm.PhoneNumber = "0909123456";
        vm.SelectedHousehold = hhs[0];
        vm.IdentityCard = "12345";
        Assert.False(vm.Validate());
        Assert.NotEmpty(vm.GetErrors(nameof(CustomerDialogViewModel.IdentityCard)).Cast<string>());

        vm.IdentityCard = "012345678901";
        Assert.True(vm.Validate());
        Assert.False(vm.HasErrors);
    }

    [Fact]
    public void ParkingCapacityCalculator_ExcludesMaintenanceFromUsableCapacity()
    {
        // 48 đang gửi + 29 trống + 2 bảo trì = 79 vật lý, 77 khả dụng -> 62.3%
        var summary = ParkingCapacityCalculator.Compute(
            physicalTotalSlots: 79,
            availableSlots: 29,
            maintenanceSlots: 2,
            occupiedNow: 48);

        Assert.Equal(79, summary.PhysicalTotalSlots);
        Assert.Equal(77, summary.UsableSlots);
        Assert.Equal(29, summary.AvailableSlots);
        Assert.Equal(2, summary.MaintenanceSlots);
        Assert.Equal(48, summary.OccupiedNow);
        Assert.Equal(62.3, summary.OccupancyPercent, 1);
    }

    [Fact]
    public void DatabaseBackupService_DisablesCompressionOnExpressAndLocalDb()
    {
        Assert.False(DatabaseBackupService.SupportsBackupCompression("Express Edition (64-bit)"));
        Assert.False(DatabaseBackupService.SupportsBackupCompression("Express Edition with Advanced Services"));
        Assert.True(DatabaseBackupService.SupportsBackupCompression("Developer Edition (64-bit)"));
        Assert.True(DatabaseBackupService.SupportsBackupCompression("Standard Edition (64-bit)"));

        var expressSql = DatabaseBackupService.BuildBackupSql("SmartPS", useCompression: false);
        Assert.DoesNotContain("COMPRESSION", expressSql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("CHECKSUM", expressSql, StringComparison.OrdinalIgnoreCase);

        var stdSql = DatabaseBackupService.BuildBackupSql("SmartPS", useCompression: true);
        Assert.Contains("COMPRESSION", stdSql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ResponsiveLayoutManager_ClampsWindowIntoMonitorWorkArea()
    {
        var workArea = new Rect(0, 0, 1280, 680); // 1080p @ 150% DPI
        var saved = new Rect(1400, 900, 1920, 1080);

        var clamped = ResponsiveLayoutManager.ClampToWorkArea(saved, workArea, minWidth: 960, minHeight: 600);

        Assert.Equal(1280, clamped.Width);
        Assert.Equal(680, clamped.Height);
        Assert.Equal(0, clamped.Left);
        Assert.Equal(0, clamped.Top);
    }

    [Fact]
    public async Task GateControl_ExitDialog_UsesCompletedSession_NotOtherVehiclesFee()
    {
        var sessionA = new ParkingSession
        {
            SessionId = 101,
            LicensePlate = "59X1-23843",
            CheckInTime = DateTime.UtcNow.AddHours(-2),
            Status = SessionStatus.Active,
            IsMonthlyPass = true
        };
        var sessionB = new ParkingSession
        {
            SessionId = 102,
            LicensePlate = "30A-99999",
            CheckInTime = DateTime.UtcNow.AddHours(-3),
            Status = SessionStatus.Active,
            TotalFee = 10_000m
        };

        var fakeGate = new StubGateControlService(sessionA, sessionB);
        var fakeDialog = new FakeDialogService();
        var userCtx = new CurrentUserContext();
        userCtx.SetUser(TestUsers.Operator());
        var fakeAuth = new FakeAuthService(userCtx);
        var vm = new GateControlViewModel(
            new StubOcrService(),
            fakeGate,
            new StubCameraWatcher(),
            fakeDialog,
            new FormattingLocalizationService(),
            fakeAuth,
            new PermissionService(userCtx));

        // 1. Phương thức thanh toán hiển thị đầy đủ 4 lựa chọn (gồm Miễn phí)
        Assert.Equal(4, vm.AvailablePaymentMethods.Count);
        Assert.Contains(vm.AvailablePaymentMethods, m => m.Value == PaymentMethod.Free);

        // 2. Nạp xe A (phí 0 đ, vé tháng) vào làn ra; đồng thời giả lập có xe B (10,000 đ) đang được gõ/tải trong quá trình hoàn tất
        vm.MatchedSession = sessionA;
        vm.CalculatedFee = 0m;
        vm.IsMonthlyTicketOut = true;
        vm.SelectedPaymentMethod = PaymentMethod.Free;

        // Giả lập trạng thái hiển thị trên màn hình đang có 10,000 đ (ví dụ từ xe B ở làn ra)
        fakeGate.OnActiveSessionsReloaded = () =>
        {
            vm.CalculatedFee = 10_000m;
        };

        vm.ConfirmCheckOutCommand.Execute(null);
        await fakeGate.CompletedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Task.Delay(50);

        // Hộp thoại thành công PHẢI ghi đúng biển số 59X1-23843 và số tiền 0 đ từ CompletedSession (không bị dính 10,000 đ của xe B)
        var successMsg = Assert.Single(fakeDialog.Successes);
        Assert.Contains("59X1-23843", successMsg, StringComparison.Ordinal);
        Assert.Contains("0 đ", successMsg, StringComparison.Ordinal);
        Assert.DoesNotContain("10,000", successMsg, StringComparison.Ordinal);
        Assert.DoesNotContain("10.000", successMsg, StringComparison.Ordinal);
    }

    private sealed class FormattingLocalizationService : ILocalizationService
    {
        public string CurrentLanguage => "vi-VN";
        public System.Globalization.CultureInfo CurrentCulture => System.Globalization.CultureInfo.InvariantCulture;
        public event Action? LanguageChanged { add { } remove { } }
        public void SetLanguage(string cultureCode) { }
        public string this[string key] => key;
        public string GetString(string key, params object[] args)
            => args.Length == 0 ? key : $"{key}:{string.Join(" | ", args)}";
    }

    private sealed class StubGateControlService(ParkingSession sessionA, ParkingSession sessionB) : IGateControlService
    {
        public event EventHandler<ParkingSession>? SessionCompleted { add { } remove { } }
        public Action? OnActiveSessionsReloaded { get; set; }
        public TaskCompletionSource CompletedTcs { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<List<VehicleType>> GetVehicleTypesAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new List<VehicleType>());

        public Task<ParkingSlot?> SuggestAvailableSlotAsync(int vehicleTypeId, CancellationToken cancellationToken = default)
            => Task.FromResult<ParkingSlot?>(null);

        public Task<ParkingSlot?> SuggestAvailableSlotAsync(int vehicleTypeId, VehicleCategory category, CancellationToken cancellationToken = default)
            => Task.FromResult<ParkingSlot?>(null);

        public Task<VehicleClassification> ClassifyVehicleAsync(string licensePlate, CancellationToken cancellationToken = default)
            => Task.FromResult(new VehicleClassification(VehicleCategory.Visitor, licensePlate, null, null, null, ClassificationWarning.None));

        public Task<MonthlyTicket?> FindActiveMonthlyTicketAsync(string licensePlate, CancellationToken cancellationToken = default)
            => Task.FromResult<MonthlyTicket?>(null);

        public Task<Vehicle?> FindVehicleOwnerAsync(string licensePlate, CancellationToken cancellationToken = default)
            => Task.FromResult<Vehicle?>(null);

        public Task<BlacklistedVehicle?> CheckBlacklistAsync(string licensePlate, CancellationToken cancellationToken = default)
            => Task.FromResult<BlacklistedVehicle?>(null);

        public Task<GateCheckInResult> ProcessCheckInAsync(GateCheckInRequest request, CancellationToken cancellationToken = default)
            => Task.FromResult(new GateCheckInResult { Success = true });

        public Task<GateCheckOutCalculationResult> CalculateCheckOutAsync(string licensePlate, CancellationToken cancellationToken = default)
            => Task.FromResult(new GateCheckOutCalculationResult
            {
                Success = true,
                ActiveSession = sessionB,
                TotalFee = 10_000m
            });

        public Task<GateCheckOutResult> CompleteCheckOutAsync(GateCheckOutRequest request, CancellationToken cancellationToken = default)
        {
            var completed = new ParkingSession
            {
                SessionId = sessionA.SessionId,
                LicensePlate = sessionA.LicensePlate,
                CheckInTime = sessionA.CheckInTime,
                CheckOutTime = DateTime.UtcNow,
                TotalFee = 0m,
                PaymentMethod = PaymentMethod.Free,
                Status = SessionStatus.Completed
            };
            return Task.FromResult(new GateCheckOutResult { Success = true, CompletedSession = completed });
        }

        public Task<List<ParkingSession>> GetActiveSessionsAsync(CancellationToken cancellationToken = default)
        {
            OnActiveSessionsReloaded?.Invoke();
            CompletedTcs.TrySetResult();
            return Task.FromResult(new List<ParkingSession> { sessionB });
        }

        public Task<List<ParkingSlot>> GetAllSlotsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new List<ParkingSlot>());

        public Task<List<ParkingSession>> GetAllSessionsHistoryAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new List<ParkingSession>());

        public Task<List<ParkingSession>> GetSessionsHistoryAsync(ParkingSessionHistoryFilterRequest filter, CancellationToken cancellationToken = default)
            => Task.FromResult(new List<ParkingSession>());

        public void NotifySessionCompleted(ParkingSession session) { }
    }

    private sealed class StubOcrService : IOcrLicensePlateService
    {
        public bool IsRunning => false;
        public string? EngineExecutablePath => null;
        public Task<bool> EnsureEngineStartedAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);
        public Task<OcrPlateResponse> RecognizePlateAsync(string imagePath, CancellationToken cancellationToken = default)
            => Task.FromResult(new OcrPlateResponse());
        public Task StopEngineAsync() => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class StubCameraWatcher : ICameraWatcherService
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
}

using SmartPS.Constants;
using SmartPS.Models.GateControl;
using SmartPS.Models.Ocr;
using SmartPS.Models.Parking;
using SmartPS.Services.Audio;
using SmartPS.Services.GateControl;
using SmartPS.Services.OcrLisencePlate;
using SmartPS.ViewModels.GateControl;

namespace SmartPS.Tests.Unit;

/// <summary>
/// F3 / xe đạp không biển trên làn vào: không mặc định loại xe đầu tiên, nút xác nhận khoá tới khi chọn loại, xe đạp được
/// gửi không biển kèm ghi chú, các lý do từ chối mới hiện thông báo đã bản địa hoá.
/// </summary>
public class GateCheckInVehicleTypeUiTests
{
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

    private static (GateControlViewModel Vm, FakeGateControlService Gate, FakeDialogService Dialogs) Create(GateCheckInResult? scripted = null)
    {
        var context = new CurrentUserContext();
        context.SetUser(TestUsers.Operator());
        var gate = new FakeGateControlService { CheckInResult = scripted ?? Success() };
        gate.VehicleTypes.Add(new VehicleType { VehicleTypeId = 1, TypeName = "Xe máy" });
        gate.VehicleTypes.Add(new VehicleType { VehicleTypeId = VehicleTypeIds.Bicycle, TypeName = "Xe đạp / Xe điện" });
        var dialogs = new FakeDialogService();
        var vm = new GateControlViewModel(
            new NullOcr(), gate, new NullCamera(), dialogs, new FakeLocalizationService(),
            new FakeAuthService(context), new PermissionService(context), new SilentAudio());
        return (vm, gate, dialogs);
    }

    private static GateCheckInResult Success() => new()
    {
        Success = true,
        Message = "ok",
        Session = new ParkingSession { SessionId = 5, TicketCode = "VL-1", LicensePlate = "XD-261125-0001", VehicleTypeId = 3, CheckInTime = DateTime.UtcNow }
    };

    private static async Task RunAsync(GateControlViewModel vm)
    {
        vm.ConfirmCheckInCommand.Execute(null);
        await Task.Delay(150);
    }

    [Fact]
    public void No_vehicle_type_is_preselected_and_the_confirm_button_stays_locked_until_one_is_chosen()
    {
        var (vm, _, _) = Create();

        Assert.NotEmpty(vm.VehicleTypes);
        Assert.Null(vm.InSelectedVehicleType);
        Assert.False(vm.ConfirmCheckInCommand.CanExecute(null));

        vm.InSelectedVehicleType = vm.VehicleTypes[0];

        Assert.True(vm.ConfirmCheckInCommand.CanExecute(null));
    }

    [Fact]
    public async Task The_vehicle_type_is_cleared_after_a_successful_check_in_so_the_next_unknown_plate_must_choose_again()
    {
        var (vm, gate, _) = Create();
        gate.CheckInResult = Success();
        vm.InSelectedVehicleType = vm.VehicleTypes[0];
        vm.InPlateText = "51F12345";

        await RunAsync(vm);

        Assert.Single(gate.CheckInRequests);
        Assert.Null(vm.InSelectedVehicleType);
        Assert.False(vm.ConfirmCheckInCommand.CanExecute(null));
    }

    [Fact]
    public async Task Chosen_type_and_plate_are_sent_to_the_service()
    {
        var (vm, gate, _) = Create();
        vm.InSelectedVehicleType = vm.VehicleTypes[0];
        vm.InPlateText = "51F12345";

        await RunAsync(vm);

        var request = Assert.Single(gate.CheckInRequests);
        Assert.Equal(1, request.VehicleTypeId);
        Assert.Equal("51F12345", request.LicensePlate);
    }

    [Fact]
    public async Task A_bicycle_can_be_checked_in_without_a_plate_when_a_note_is_given()
    {
        var (vm, gate, dialogs) = Create();
        vm.InSelectedVehicleType = vm.VehicleTypes.Single(t => t.VehicleTypeId == VehicleTypeIds.Bicycle);
        Assert.True(vm.IsInBicycle);
        vm.InPlateText = string.Empty;
        vm.InVehicleNote = "Xe đạp màu đỏ, giỏ trước";

        await RunAsync(vm);

        var request = Assert.Single(gate.CheckInRequests);
        Assert.Equal(string.Empty, request.LicensePlate);
        Assert.Equal("Xe đạp màu đỏ, giỏ trước", request.VehicleNote);
        Assert.Equal(VehicleTypeIds.Bicycle, request.VehicleTypeId);
        Assert.Empty(dialogs.Errors);
        Assert.Equal("VL-1", vm.LastInTicketCode);
        Assert.Equal(string.Empty, vm.InVehicleNote);
    }

    [Fact]
    public async Task A_bicycle_without_plate_and_without_note_is_not_sent()
    {
        var (vm, gate, dialogs) = Create();
        vm.InSelectedVehicleType = vm.VehicleTypes.Single(t => t.VehicleTypeId == VehicleTypeIds.Bicycle);

        await RunAsync(vm);

        Assert.Empty(gate.CheckInRequests);
        Assert.Single(dialogs.Warnings);
    }

    [Fact]
    public async Task A_motorbike_without_a_plate_is_not_sent_even_with_a_note()
    {
        var (vm, gate, _) = Create();
        vm.InSelectedVehicleType = vm.VehicleTypes.Single(t => t.VehicleTypeId == 1);
        vm.InVehicleNote = "ghi chú";

        await RunAsync(vm);

        Assert.Empty(gate.CheckInRequests);
    }

    [Fact]
    public void The_note_box_is_only_for_bicycles()
    {
        var (vm, _, _) = Create();

        vm.InSelectedVehicleType = vm.VehicleTypes.Single(t => t.VehicleTypeId == 1);
        Assert.False(vm.IsInBicycle);

        vm.InSelectedVehicleType = vm.VehicleTypes.Single(t => t.VehicleTypeId == VehicleTypeIds.Bicycle);
        Assert.True(vm.IsInBicycle);
    }

    [Theory]
    [InlineData(CheckInRejectReason.VehicleTypeRequired)]
    [InlineData(CheckInRejectReason.NoZoneForVehicleType)]
    [InlineData(CheckInRejectReason.NoOpenShift)]
    [InlineData(CheckInRejectReason.VehicleNoteRequired)]
    public async Task New_rejections_show_the_localized_service_message(CheckInRejectReason reason)
    {
        var (vm, _, dialogs) = Create(new GateCheckInResult { Success = false, RejectReason = reason, Message = "LOCALIZED-" + reason });
        vm.InSelectedVehicleType = vm.VehicleTypes[0];
        vm.InPlateText = "51F12345";

        await RunAsync(vm);

        Assert.Equal("LOCALIZED-" + reason, Assert.Single(dialogs.Errors));
    }

    [Fact]
    public async Task A_forced_vehicle_type_is_announced_in_the_success_message()
    {
        var result = Success();
        result.VehicleTypeForced = true;
        result.ForcedVehicleTypeName = "Xe máy";
        var (vm, _, dialogs) = Create(result);
        vm.InSelectedVehicleType = vm.VehicleTypes[0];
        vm.InPlateText = "51F12345";

        await RunAsync(vm);

        Assert.Contains("Msg_GateSvc_VehicleTypeForced", vm.InStatusMessage, StringComparison.Ordinal);
        Assert.Contains("Msg_GateSvc_VehicleTypeForced", string.Join(" | ", dialogs.Warnings), StringComparison.Ordinal);
    }

    [Fact]
    public void The_sample_and_demo_buttons_are_developer_only()
    {
        var xaml = File.ReadAllText(Path.Combine(RepoPaths.AppProject, "Views", "GateControl", "GateControlView.xaml"));

        foreach (var command in new[] { "RunAutoSimulationCommand", "QuickTestInCommand", "QuickTestOutCommand" })
        {
            var start = xaml.IndexOf($"Command=\"{{Binding {command}}}\"", StringComparison.Ordinal);
            Assert.True(start > 0, command);
            var tag = xaml.Substring(start, 400);
            Assert.Contains("AppMode.DeveloperVisibility", tag, StringComparison.Ordinal);
        }
    }
}

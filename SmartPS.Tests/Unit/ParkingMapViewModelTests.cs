using SmartPS.Models.Auth;
using SmartPS.Models.Parking;
using SmartPS.Services.Authorization;
using SmartPS.Services.Common;
using SmartPS.Services.Dialog;
using SmartPS.Services.ParkingZones;
using SmartPS.ViewModels.Customers;
using SmartPS.ViewModels.ParkingMap;

namespace SmartPS.Tests.Unit;

/// <summary>
/// Sơ đồ bãi: thống kê, gom ô theo khu, tìm kiếm, chọn ô, và quản lý khu / ô (chỉ người có Parking.Configure;
/// ô đang có xe không được bảo trì hay xoá).
/// </summary>
public class ParkingMapViewModelTests
{
    private sealed class RefusingDialog : IDialogService
    {
        public int ConfirmAsked { get; private set; }
        public void ShowSuccess(string message, string? title = null) { }
        public void ShowInfo(string message, string? title = null) { }
        public void ShowWarning(string message, string? title = null) { }
        public void ShowError(string message, string? title = null) { }
        public bool ShowConfirm(string message, string? title = null, string? confirmText = null, string? cancelText = null)
        {
            ConfirmAsked++;
            return false;
        }

        public bool ShowYesNo(string message, string? title = null, string? yesText = null, string? noText = null) => false;
        public Task<bool> ShowEditUserDialogAsync(User user, IEnumerable<Role> availableRoles) => Task.FromResult(false);
        public Task<bool> ShowUserProfileDialogAsync() => Task.FromResult(false);
        public string? ShowOpenFileDialog(string filter = "", string? title = null, string? initialDirectory = null) => null;
    }

    private sealed record Harness(
        ParkingMapViewModel Vm,
        FakeGateControlService Gate,
        FakeParkingZoneService Zones,
        FakeDialogService Dialogs,
        EchoLocalizationService Loc);

    private static readonly VehicleType Moto = new() { VehicleTypeId = 1, TypeName = "Xe máy" };
    private static readonly VehicleType Car = new() { VehicleTypeId = 2, TypeName = "Xe ô tô" };

    private static ParkingSlot Slot(int id, string code, int? zoneId, string zoneName, SlotStatus status = SlotStatus.Available, string? plate = null, VehicleType? type = null)
        => new()
        {
            SlotId = id,
            SlotCode = code,
            ZoneId = zoneId,
            ZoneName = zoneName,
            VehicleTypeId = (type ?? Moto).VehicleTypeId,
            VehicleType = type ?? Moto,
            Status = status,
            CurrentLicensePlate = plate
        };

    private static Harness Create(User user, bool seed = true, IDialogService? dialog = null)
    {
        var context = new CurrentUserContext();
        context.SetUser(user);
        var gate = new FakeGateControlService();
        var zones = new FakeParkingZoneService();
        var dialogs = new FakeDialogService();
        var loc = new EchoLocalizationService();
        if (seed)
        {
            Seed(gate, zones);
        }

        var vm = new ParkingMapViewModel(gate, zones, new PermissionService(context), dialog ?? dialogs, loc);
        return new Harness(vm, gate, zones, dialogs, loc);
    }

    private static void Seed(FakeGateControlService gate, FakeParkingZoneService zones)
    {
        gate.VehicleTypes.Add(Car);
        gate.VehicleTypes.Add(Moto);
        zones.Zones.Add(new ParkingZoneInfo(1, "ZONE_A", "Khu A", ZoneAudience.Mixed, 1, 3));
        zones.Zones.Add(new ParkingZoneInfo(2, "ZONE_B", "Khu B", ZoneAudience.ResidentOnly, null, 1));
        gate.Slots.Add(Slot(1, "A-01", 1, "Khu A"));
        gate.Slots.Add(Slot(2, "A-02", 1, "Khu A", SlotStatus.Maintenance));
        gate.Slots.Add(Slot(3, "A-03", 1, "Khu A", SlotStatus.Occupied, "51F12345"));
        gate.Slots.Add(Slot(4, "B-01", 2, "Khu B", type: Car));
        gate.ActiveSessions.Add(new ParkingSession
        {
            SessionId = 10, SlotId = 3, LicensePlate = "51F12345", TicketCode = "VL-0010", Status = SessionStatus.Active,
            CheckInTime = new DateTime(2026, 11, 10, 1, 0, 0, DateTimeKind.Utc)
        });
    }

    private static Harness Manager() => Create(TestUsers.Manager());

    private static Harness Operator() => Create(TestUsers.Operator());

    private static ParkingSlotItemViewModel SlotVm(Harness h, string code)
        => h.Vm.Zones.SelectMany(z => z.Slots).Single(s => s.SlotCode == code);

    // ---- loading & statistics -----------------------------------------------------------------------------------

    [Fact]
    public void Constructor_rejects_null_dependencies()
    {
        var ctx = new CurrentUserContext();
        var gate = new FakeGateControlService();
        var zones = new FakeParkingZoneService();
        var perms = new PermissionService(ctx);
        var dlg = new FakeDialogService();
        var loc = new EchoLocalizationService();

        Assert.Throws<ArgumentNullException>(() => new ParkingMapViewModel(null!, zones, perms, dlg, loc));
        Assert.Throws<ArgumentNullException>(() => new ParkingMapViewModel(gate, null!, perms, dlg, loc));
        Assert.Throws<ArgumentNullException>(() => new ParkingMapViewModel(gate, zones, null!, dlg, loc));
        Assert.Throws<ArgumentNullException>(() => new ParkingMapViewModel(gate, zones, perms, null!, loc));
        Assert.Throws<ArgumentNullException>(() => new ParkingMapViewModel(gate, zones, perms, dlg, null!));
    }

    [Fact]
    public void Load_computes_slot_statistics_with_maintenance_not_counted_as_free()
    {
        var h = Operator();

        Assert.Equal(4, h.Vm.TotalSlots);
        Assert.Equal(1, h.Vm.OccupiedSlots);
        Assert.Equal(2, h.Vm.AvailableSlots);
        Assert.Equal(1, h.Vm.MaintenanceSlots);
        Assert.Equal(25.0, h.Vm.OccupancyRate);
        Assert.Equal("25.0%", h.Vm.OccupancyRateFormatted);
        Assert.Equal("Str_Map_MaintenanceCount:1", h.Vm.MaintenanceText);
        Assert.Equal("Khu A · Khu B", h.Vm.ZonesSummary);
        Assert.False(h.Vm.IsLoading);
    }

    [Fact]
    public void Empty_lot_has_zero_occupancy_rate_without_dividing_by_zero()
    {
        var h = Create(TestUsers.Operator(), seed: false);

        Assert.Equal(0, h.Vm.TotalSlots);
        Assert.Equal(0.0, h.Vm.OccupancyRate);
        Assert.Empty(h.Vm.Zones);
        Assert.Null(h.Vm.SelectedSlot);
    }

    [Fact]
    public void Slots_are_grouped_by_zone_in_zone_code_order_and_carry_session_details()
    {
        var h = Operator();

        Assert.Equal(new[] { "ZONE_A", "ZONE_B" }, h.Vm.Zones.Select(z => z.ZoneCode).ToArray());
        var occupied = SlotVm(h, "A-03");
        Assert.True(occupied.IsOccupied);
        Assert.Equal("51F12345", occupied.CurrentLicensePlate);
        Assert.Equal("VL-0010", occupied.TicketCode);
        Assert.Equal("Str_Map_Status_Occupied", occupied.StatusText);
        Assert.True(SlotVm(h, "A-02").IsMaintenance);
        Assert.True(SlotVm(h, "A-01").IsAvailable);
        Assert.Equal("Xe ô tô", SlotVm(h, "B-01").VehicleTypeName);
    }

    [Fact]
    public void Slot_with_active_session_is_shown_occupied_even_when_slot_row_says_available()
    {
        var h = Create(TestUsers.Operator(), seed: false);
        h.Zones.Zones.Add(new ParkingZoneInfo(1, "ZONE_A", "Khu A", ZoneAudience.Mixed, 1, 1));
        h.Gate.Slots.Add(Slot(1, "A-01", 1, "Khu A"));
        h.Gate.ActiveSessions.Add(new ParkingSession { SessionId = 1, SlotId = 1, LicensePlate = "30A99999", Status = SessionStatus.Active });

        h.Vm.RefreshCommand.Execute(null);

        Assert.Equal(1, h.Vm.OccupiedSlots);
        Assert.Equal(0, h.Vm.AvailableSlots);
        Assert.Equal("30A99999", SlotVm(h, "A-01").CurrentLicensePlate);
    }

    [Fact]
    public void Slots_without_a_zone_are_shown_under_their_legacy_name()
    {
        var h = Create(TestUsers.Operator(), seed: false);
        h.Gate.Slots.Add(Slot(1, "OLD-1", null, "Khu cũ"));

        h.Vm.RefreshCommand.Execute(null);

        var zone = Assert.Single(h.Vm.Zones);
        Assert.Equal("Khu cũ", zone.ZoneName);
        Assert.Null(zone.ZoneId);
        Assert.False(zone.CanEdit);
    }

    [Fact]
    public async Task Failing_service_is_swallowed_and_loading_flag_reset()
    {
        var h = Operator();
        h.Gate.Failure = new InvalidOperationException("db");

        await h.Vm.LoadDataAsync();

        Assert.False(h.Vm.IsLoading);
        Assert.Equal(4, h.Vm.TotalSlots); // dữ liệu cũ vẫn còn
    }

    // ---- selection ----------------------------------------------------------------------------------------------

    [Fact]
    public void First_occupied_slot_is_selected_by_default()
    {
        var h = Operator();
        Assert.Equal("A-03", h.Vm.SelectedSlot!.SlotCode);
        Assert.True(h.Vm.HasSelectedSlot);
    }

    [Fact]
    public void Without_occupied_slots_the_first_slot_is_selected()
    {
        var h = Create(TestUsers.Operator(), seed: false);
        h.Gate.Slots.Add(Slot(1, "A-01", null, "Khu"));
        h.Gate.Slots.Add(Slot(2, "A-02", null, "Khu"));
        h.Vm.RefreshCommand.Execute(null);
        Assert.Equal("A-01", h.Vm.SelectedSlot!.SlotCode);
    }

    [Fact]
    public void Selection_survives_a_reload_with_a_fresh_reference()
    {
        var h = Operator();
        h.Vm.SelectSlotCommand.Execute(SlotVm(h, "A-01"));
        var before = h.Vm.SelectedSlot;

        h.Vm.RefreshCommand.Execute(null);

        Assert.Equal(1, h.Vm.SelectedSlot!.SlotId);
        Assert.NotSame(before, h.Vm.SelectedSlot);
    }

    [Fact]
    public void Selection_falls_back_when_the_selected_slot_disappears()
    {
        var h = Operator();
        h.Vm.SelectSlotCommand.Execute(SlotVm(h, "B-01"));
        h.Gate.Slots.RemoveAll(s => s.SlotId == 4);

        h.Vm.RefreshCommand.Execute(null);

        Assert.Equal("A-03", h.Vm.SelectedSlot!.SlotCode);
    }

    // ---- search -------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("a-0", 3, 1)]
    [InlineData("  b-01 ", 1, 1)]
    [InlineData("51f123", 1, 1)]
    [InlineData("zzz", 0, 0)]
    public void Search_filters_slots_by_code_or_plate_and_drops_empty_zones(string keyword, int slotCount, int zoneCount)
    {
        var h = Operator();

        h.Vm.SearchKeyword = keyword;

        Assert.Equal(slotCount, h.Vm.Zones.Sum(z => z.Slots.Count));
        Assert.Equal(zoneCount, h.Vm.Zones.Count);
    }

    [Fact]
    public void Clearing_the_search_restores_all_zones()
    {
        var h = Operator();
        h.Vm.SearchKeyword = "b-01";

        h.Vm.SearchKeyword = string.Empty;

        Assert.Equal(2, h.Vm.Zones.Count);
        Assert.Equal(4, h.Vm.Zones.Sum(z => z.Slots.Count));
    }

    [Fact]
    public void Search_does_not_change_the_lot_wide_statistics()
    {
        var h = Operator();
        h.Vm.SearchKeyword = "b-01";
        Assert.Equal(4, h.Vm.TotalSlots);
    }

    // ---- permissions --------------------------------------------------------------------------------------------

    [Fact]
    public void Operator_cannot_configure_and_all_management_commands_are_disabled()
    {
        var h = Operator();
        h.Vm.SlotCountText = "5";
        h.Vm.NewZoneCode = "ZONE_X";
        h.Vm.NewZoneName = "Khu X";
        h.Vm.SelectSlotCommand.Execute(SlotVm(h, "A-01"));

        Assert.False(h.Vm.CanConfigure);
        Assert.False(h.Vm.ToggleManagePanelCommand.CanExecute(null));
        Assert.False(h.Vm.CreateZoneCommand.CanExecute(null));
        Assert.False(h.Vm.AddSlotsCommand.CanExecute(null));
        Assert.False(h.Vm.ToggleSlotMaintenanceCommand.CanExecute(null));
        Assert.False(h.Vm.DeleteSlotCommand.CanExecute(null));
        Assert.False(h.Vm.PrepareAddSlotsCommand.CanExecute(h.Vm.Zones[0]));
        Assert.All(h.Vm.Zones, z => Assert.False(z.CanEdit));
    }

    [Fact]
    public void Operator_commands_do_nothing_when_forced()
    {
        var h = Operator();
        h.Vm.SelectSlotCommand.Execute(SlotVm(h, "A-01"));
        h.Vm.NewZoneCode = "ZONE_X";
        h.Vm.NewZoneName = "Khu X";

        h.Vm.ToggleSlotMaintenanceCommand.Execute(null);
        h.Vm.DeleteSlotCommand.Execute(null);
        h.Vm.CreateZoneCommand.Execute(null);
        h.Vm.AddSlotsCommand.Execute(null);

        Assert.Empty(h.Zones.MaintenanceCalls);
        Assert.Empty(h.Zones.DeleteCalls);
        Assert.Empty(h.Zones.CreateZoneCalls);
        Assert.Empty(h.Zones.AddSlotsCalls);
    }

    [Fact]
    public void Manager_can_configure_and_zone_groups_are_editable()
    {
        var h = Manager();
        Assert.True(h.Vm.CanConfigure);
        Assert.True(h.Vm.ToggleManagePanelCommand.CanExecute(null));
        Assert.All(h.Vm.Zones, z => Assert.True(z.CanEdit));
    }

    [Fact]
    public void Manage_panel_toggles_and_updates_its_caption()
    {
        var h = Manager();
        Assert.Equal("Str_Map_Manage_Toggle", h.Vm.ManageToggleText);

        h.Vm.ToggleManagePanelCommand.Execute(null);

        Assert.True(h.Vm.IsManagePanelOpen);
        Assert.Equal("Str_Map_Manage_Hide", h.Vm.ManageToggleText);
    }

    [Fact]
    public void Occupied_slot_cannot_be_put_into_maintenance_or_deleted_even_by_a_manager()
    {
        var h = Manager();
        h.Vm.SelectSlotCommand.Execute(SlotVm(h, "A-03"));

        Assert.False(h.Vm.ToggleSlotMaintenanceCommand.CanExecute(null));
        Assert.False(h.Vm.DeleteSlotCommand.CanExecute(null));

        h.Vm.ToggleSlotMaintenanceCommand.Execute(null);
        h.Vm.DeleteSlotCommand.Execute(null);
        Assert.Empty(h.Zones.MaintenanceCalls);
        Assert.Empty(h.Zones.DeleteCalls);
    }

    [Fact]
    public void No_selected_slot_disables_slot_commands()
    {
        var h = Create(TestUsers.Manager(), seed: false);
        Assert.False(h.Vm.ToggleSlotMaintenanceCommand.CanExecute(null));
        Assert.False(h.Vm.DeleteSlotCommand.CanExecute(null));
    }

    // ---- maintenance & delete -----------------------------------------------------------------------------------

    [Fact]
    public void Putting_an_available_slot_into_maintenance_calls_service_and_reloads()
    {
        var h = Manager();
        h.Vm.SelectSlotCommand.Execute(SlotVm(h, "A-01"));
        Assert.Equal("Str_Map_SetMaintenance", h.Vm.MaintenanceActionText);
        var loads = h.Gate.SlotLoads;

        h.Vm.ToggleSlotMaintenanceCommand.Execute(null);

        Assert.Equal((1, true), Assert.Single(h.Zones.MaintenanceCalls));
        Assert.Equal("Msg_Map_SlotMaintenanceOn:A-01", Assert.Single(h.Dialogs.Successes));
        Assert.Equal(loads + 1, h.Gate.SlotLoads);
    }

    [Fact]
    public void A_slot_in_maintenance_is_returned_to_service()
    {
        var h = Manager();
        h.Vm.SelectSlotCommand.Execute(SlotVm(h, "A-02"));
        Assert.Equal("Str_Map_SetAvailable", h.Vm.MaintenanceActionText);

        h.Vm.ToggleSlotMaintenanceCommand.Execute(null);

        Assert.Equal((2, false), Assert.Single(h.Zones.MaintenanceCalls));
        Assert.Equal("Msg_Map_SlotMaintenanceOff:A-02", Assert.Single(h.Dialogs.Successes));
    }

    [Fact]
    public void Delete_slot_asks_for_confirmation_and_stops_when_refused()
    {
        var refusing = new RefusingDialog();
        var h = Create(TestUsers.Manager(), dialog: refusing);
        h.Vm.SelectSlotCommand.Execute(SlotVm(h, "A-01"));

        h.Vm.DeleteSlotCommand.Execute(null);

        Assert.Equal(1, refusing.ConfirmAsked);
        Assert.Empty(h.Zones.DeleteCalls);
    }

    [Fact]
    public void Delete_slot_when_confirmed_calls_service_and_reloads()
    {
        var h = Manager();
        h.Vm.SelectSlotCommand.Execute(SlotVm(h, "A-01"));

        h.Vm.DeleteSlotCommand.Execute(null);

        Assert.Equal(1, Assert.Single(h.Zones.DeleteCalls));
        Assert.Equal("Msg_Map_SlotDeleted:A-01", Assert.Single(h.Dialogs.Successes));
    }

    [Fact]
    public void Permission_denied_by_service_shows_warning()
    {
        var h = Manager();
        h.Vm.SelectSlotCommand.Execute(SlotVm(h, "A-01"));
        h.Zones.WriteResult = OperationResult.Fail(OperationError.PermissionDenied, "x");

        h.Vm.ToggleSlotMaintenanceCommand.Execute(null);

        Assert.Equal("Msg_Auth_PermissionDenied", Assert.Single(h.Dialogs.Warnings));
        Assert.Empty(h.Dialogs.Successes);
    }

    [Fact]
    public void Validation_failure_shows_service_message_as_warning()
    {
        var h = Manager();
        h.Vm.SelectSlotCommand.Execute(SlotVm(h, "A-01"));
        h.Zones.WriteResult = OperationResult.Fail(OperationError.Validation, "Ô đang có xe");

        h.Vm.ToggleSlotMaintenanceCommand.Execute(null);

        Assert.Equal("Ô đang có xe", Assert.Single(h.Dialogs.Warnings));
    }

    [Fact]
    public void Not_found_without_message_uses_the_generic_operation_text()
    {
        var h = Manager();
        h.Vm.SelectSlotCommand.Execute(SlotVm(h, "A-01"));
        h.Zones.WriteResult = OperationResult.Fail(OperationError.NotFound, string.Empty);

        h.Vm.DeleteSlotCommand.Execute(null);

        Assert.Equal("Msg_Op_NotFound", Assert.Single(h.Dialogs.Warnings));
    }

    [Fact]
    public void Database_failure_shows_error_dialog()
    {
        var h = Manager();
        h.Vm.SelectSlotCommand.Execute(SlotVm(h, "A-01"));
        h.Zones.WriteResult = OperationResult.Fail(OperationError.DatabaseError, "boom");

        h.Vm.ToggleSlotMaintenanceCommand.Execute(null);

        Assert.Equal("Msg_Map_SaveError:Msg_Op_DatabaseError", Assert.Single(h.Dialogs.Errors));
    }

    // ---- create zone --------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("", "Khu X", false)]
    [InlineData("ZONE_X", "", false)]
    [InlineData("  ", "Khu X", false)]
    [InlineData("ZONE_X", "   ", false)]
    [InlineData("ZONE_X", "Khu X", true)]
    public void Create_zone_needs_both_code_and_name(string code, string name, bool enabled)
    {
        var h = Manager();
        h.Vm.NewZoneCode = code;
        h.Vm.NewZoneName = name;

        Assert.Equal(enabled, h.Vm.CreateZoneCommand.CanExecute(null));
    }

    [Fact]
    public void Create_zone_sends_trimmed_upper_case_code_and_selects_the_new_zone_for_slots()
    {
        var h = Manager();
        h.Vm.NewZoneCode = "  zone_c ";
        h.Vm.NewZoneName = "Khu C";
        h.Vm.NewZoneAudience = ZoneAudience.VisitorOnly;
        h.Vm.NewZoneVehicleTypeId = 2;

        h.Vm.CreateZoneCommand.Execute(null);

        var call = Assert.Single(h.Zones.CreateZoneCalls);
        Assert.Equal(new CreateZoneRequest("ZONE_C", "Khu C", 2, ZoneAudience.VisitorOnly), call);
        Assert.Equal("Msg_Map_ZoneCreated:ZONE_C", Assert.Single(h.Dialogs.Successes));
        Assert.Equal(string.Empty, h.Vm.NewZoneCode);
        Assert.Equal(string.Empty, h.Vm.NewZoneName);
        var created = h.Zones.Zones.Single(z => z.ZoneCode == "ZONE_C");
        Assert.Equal(created.ZoneId, h.Vm.SlotZoneId);
        Assert.True(h.Vm.IsSlotVehicleTypeLocked);
        Assert.Equal(2, h.Vm.SlotVehicleTypeId);
    }

    [Fact]
    public void Create_zone_failure_keeps_the_typed_values()
    {
        var h = Manager();
        h.Vm.NewZoneCode = "ZONE_A";
        h.Vm.NewZoneName = "Trùng";
        h.Zones.WriteResult = OperationResult.Fail(OperationError.Validation, "Mã khu đã tồn tại");

        h.Vm.CreateZoneCommand.Execute(null);

        Assert.Equal("Mã khu đã tồn tại", Assert.Single(h.Dialogs.Warnings));
        Assert.Equal("ZONE_A", h.Vm.NewZoneCode);
        Assert.Equal("Trùng", h.Vm.NewZoneName);
    }

    // ---- add slots ----------------------------------------------------------------------------------------------

    [Fact]
    public void Selecting_a_zone_with_single_vehicle_type_locks_it_and_suggests_the_prefix_and_preview()
    {
        var h = Manager();

        Assert.Equal(1, h.Vm.SlotZoneId);
        Assert.Equal(1, h.Vm.SlotVehicleTypeId);
        Assert.True(h.Vm.IsSlotVehicleTypeLocked);
        Assert.False(h.Vm.CanChooseSlotVehicleType);
        Assert.Equal("A-", h.Vm.SlotPrefix);
        Assert.Equal("Str_Map_Preview:10|A-04|A-13", h.Vm.SlotPreviewText);
        Assert.True(h.Vm.IsSlotInputValid);
        Assert.True(h.Vm.AddSlotsCommand.CanExecute(null));
    }

    [Fact]
    public void Selecting_a_mixed_vehicle_zone_unlocks_the_vehicle_type()
    {
        var h = Manager();

        h.Vm.SlotZoneId = 2;

        Assert.False(h.Vm.IsSlotVehicleTypeLocked);
        Assert.True(h.Vm.CanChooseSlotVehicleType);
        Assert.Equal("B-", h.Vm.SlotPrefix);
    }

    [Fact]
    public void Single_slot_preview_uses_the_single_code_message()
    {
        var h = Manager();
        h.Vm.SlotCountText = "1";
        Assert.Equal("Str_Map_PreviewOne:A-04", h.Vm.SlotPreviewText);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-3")]
    [InlineData("101")]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("1.5")]
    public void Invalid_slot_count_disables_adding_and_explains_why(string count)
    {
        var h = Manager();

        h.Vm.SlotCountText = count;

        Assert.False(h.Vm.IsSlotInputValid);
        Assert.False(h.Vm.AddSlotsCommand.CanExecute(null));
        Assert.Equal("Msg_Map_CountInvalid:100", h.Vm.SlotPreviewText);
    }

    [Theory]
    [InlineData("1", true)]
    [InlineData("100", true)]
    public void Slot_count_boundaries_are_accepted(string count, bool valid)
    {
        var h = Manager();
        h.Vm.SlotCountText = count;
        Assert.Equal(valid, h.Vm.IsSlotInputValid);
    }

    [Theory]
    [InlineData("A1")]
    [InlineData("")]
    [InlineData("A_")]
    [InlineData("TOOLONGPREFIX-")]
    public void Invalid_prefix_disables_adding(string prefix)
    {
        var h = Manager();

        h.Vm.SlotPrefix = prefix;

        Assert.False(h.Vm.IsSlotInputValid);
        Assert.False(h.Vm.AddSlotsCommand.CanExecute(null));
        Assert.Equal("Msg_Slot_PrefixInvalid", h.Vm.SlotPreviewText);
    }

    [Fact]
    public void Lower_case_prefix_with_spaces_is_normalised_in_the_preview()
    {
        var h = Manager();
        h.Vm.SlotCountText = "2";

        h.Vm.SlotPrefix = " c - ";

        Assert.Equal("Str_Map_Preview:2|C-01|C-02", h.Vm.SlotPreviewText);
    }

    [Fact]
    public void Add_slots_sends_the_selected_zone_type_prefix_and_count_then_reloads()
    {
        var h = Manager();
        h.Vm.SlotCountText = "3";
        h.Zones.AddedSlotCodes = new[] { "A-04", "A-05", "A-06" };
        var loads = h.Gate.SlotLoads;

        h.Vm.AddSlotsCommand.Execute(null);

        Assert.Equal(new AddSlotsRequest(1, 1, "A-", 3), Assert.Single(h.Zones.AddSlotsCalls));
        Assert.Equal("Msg_Map_SlotsAdded:3|A-04|A-06", Assert.Single(h.Dialogs.Successes));
        Assert.Equal(loads + 1, h.Gate.SlotLoads);
    }

    [Fact]
    public void Add_slots_failure_is_reported_and_nothing_reloads()
    {
        var h = Manager();
        h.Zones.WriteResult = OperationResult.Fail(OperationError.Validation, "Khu đã đầy");
        var loads = h.Gate.SlotLoads;

        h.Vm.AddSlotsCommand.Execute(null);

        Assert.Equal("Khu đã đầy", Assert.Single(h.Dialogs.Warnings));
        Assert.Equal(loads, h.Gate.SlotLoads);
    }

    [Fact]
    public void Prepare_add_slots_opens_panel_and_selects_that_zone()
    {
        var h = Manager();
        var zoneB = h.Vm.Zones.Single(z => z.ZoneCode == "ZONE_B");

        Assert.True(h.Vm.PrepareAddSlotsCommand.CanExecute(zoneB));
        h.Vm.PrepareAddSlotsCommand.Execute(zoneB);

        Assert.True(h.Vm.IsManagePanelOpen);
        Assert.Equal(2, h.Vm.SlotZoneId);
    }

    [Fact]
    public void Prepare_add_slots_is_disabled_for_unzoned_group_and_missing_zone()
    {
        var h = Manager();
        h.Gate.Slots.Add(Slot(9, "OLD-1", null, "Khu cũ"));
        h.Vm.RefreshCommand.Execute(null);
        var unzoned = h.Vm.Zones.Single(z => z.ZoneId is null);

        Assert.False(h.Vm.PrepareAddSlotsCommand.CanExecute(unzoned));
        Assert.False(h.Vm.PrepareAddSlotsCommand.CanExecute(null));
    }

    // ---- zone audience ------------------------------------------------------------------------------------------

    [Fact]
    public void Saving_zone_audience_is_only_enabled_after_changing_it()
    {
        var h = Manager();
        var zone = h.Vm.Zones.Single(z => z.ZoneCode == "ZONE_A");
        Assert.False(zone.SaveAudienceCommand.CanExecute(null));

        zone.SelectedAudience = ZoneAudience.VisitorOnly;
        Assert.True(zone.SaveAudienceCommand.CanExecute(null));

        zone.SelectedAudience = ZoneAudience.Mixed;
        Assert.False(zone.SaveAudienceCommand.CanExecute(null));
    }

    [Fact]
    public void Saving_zone_audience_calls_service_and_reloads()
    {
        var h = Manager();
        var zone = h.Vm.Zones.Single(z => z.ZoneCode == "ZONE_A");
        zone.SelectedAudience = ZoneAudience.ResidentOnly;

        zone.SaveAudienceCommand.Execute(null);

        Assert.Equal((1, ZoneAudience.ResidentOnly), Assert.Single(h.Zones.AudienceCalls));
        Assert.Equal("Msg_Map_AudienceSaved", Assert.Single(h.Dialogs.Successes));
    }

    [Fact]
    public void Saving_zone_audience_denied_shows_permission_warning()
    {
        var h = Manager();
        var zone = h.Vm.Zones.Single(z => z.ZoneCode == "ZONE_A");
        zone.SelectedAudience = ZoneAudience.ResidentOnly;
        h.Zones.WriteResult = OperationResult.Fail(OperationError.PermissionDenied, "x");

        zone.SaveAudienceCommand.Execute(null);

        Assert.Equal("Msg_Auth_PermissionDenied", Assert.Single(h.Dialogs.Warnings));
    }

    [Fact]
    public void Saving_zone_audience_failure_shows_error_with_reason()
    {
        var h = Manager();
        var zone = h.Vm.Zones.Single(z => z.ZoneCode == "ZONE_A");
        zone.SelectedAudience = ZoneAudience.ResidentOnly;
        h.Zones.WriteResult = OperationResult.Fail(OperationError.DatabaseError, "x");

        zone.SaveAudienceCommand.Execute(null);

        Assert.Equal("Msg_Map_AudienceSaveError:Msg_Op_DatabaseError", Assert.Single(h.Dialogs.Errors));
    }

    [Fact]
    public void Operator_cannot_save_zone_audience()
    {
        var h = Operator();
        var zone = h.Vm.Zones.Single(z => z.ZoneCode == "ZONE_A");
        zone.SelectedAudience = ZoneAudience.ResidentOnly;

        Assert.False(zone.SaveAudienceCommand.CanExecute(null));
        zone.SaveAudienceCommand.Execute(null);
        Assert.Empty(h.Zones.AudienceCalls);
    }

    // ---- zone group & slot item view models ---------------------------------------------------------------------

    [Fact]
    public void Zone_group_shows_summary_audience_and_maintenance_text()
    {
        var h = Operator();
        var a = h.Vm.Zones.Single(z => z.ZoneCode == "ZONE_A");
        var b = h.Vm.Zones.Single(z => z.ZoneCode == "ZONE_B");

        Assert.Equal("Khu A", a.ZoneName);
        Assert.Equal("Str_Map_ZoneSummary:1|3", a.SummaryText);
        Assert.Equal("Str_Map_MaintenanceCount:1", a.MaintenanceText);
        Assert.Equal(string.Empty, b.MaintenanceText);
        Assert.True(b.IsResidentOnly);
        Assert.False(b.IsVisitorOnly);
        Assert.Equal("Str_Map_Audience_ResidentOnly", b.AudienceText);
        Assert.Equal(3, a.AudienceOptions.Count);
    }

    [Fact]
    public void Zone_group_without_name_falls_back_to_unzoned_label()
    {
        var group = new ZoneGroupData(null, string.Empty, "  ", ZoneAudience.Mixed, Array.Empty<SlotMapData>(), 0, 0, 0, 0);
        var vm = new ParkingZoneGroupViewModel(group, Array.Empty<ParkingSlotItemViewModel>(), true, new EchoLocalizationService(), _ => Task.CompletedTask);
        Assert.Equal("Str_Map_Unzoned", vm.ZoneName);
        Assert.False(vm.CanEdit);
    }

    [Fact]
    public void Zone_group_rejects_null_data_and_localization()
    {
        var group = new ZoneGroupData(1, "Z", "Z", ZoneAudience.Mixed, Array.Empty<SlotMapData>(), 0, 0, 0, 0);
        Assert.Throws<ArgumentNullException>(() => new ParkingZoneGroupViewModel(null!, Array.Empty<ParkingSlotItemViewModel>(), true, new EchoLocalizationService(), _ => Task.CompletedTask));
        Assert.Throws<ArgumentNullException>(() => new ParkingZoneGroupViewModel(group, Array.Empty<ParkingSlotItemViewModel>(), true, null!, _ => Task.CompletedTask));
    }

    [Fact]
    public void Slot_item_status_flags_follow_status_and_raise_notifications()
    {
        var slot = new ParkingSlotItemViewModel { SlotId = 1, VehicleTypeId = 1 };
        var raised = new List<string?>();
        slot.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        slot.Status = SlotStatus.Occupied;

        Assert.True(slot.IsOccupied);
        Assert.False(slot.IsAvailable);
        Assert.False(slot.IsMaintenance);
        Assert.Contains(nameof(ParkingSlotItemViewModel.IsOccupied), raised);
        Assert.Contains(nameof(ParkingSlotItemViewModel.IsAvailable), raised);

        slot.StatusText = "Đã đỗ";
        Assert.Equal("Đã đỗ", slot.StatusBadgeText);
        Assert.Contains(nameof(ParkingSlotItemViewModel.StatusBadgeText), raised);
    }

    [Fact]
    public void Slot_item_default_status_is_available_and_icon_follows_vehicle_type()
    {
        Assert.True(new ParkingSlotItemViewModel().IsAvailable);
        Assert.NotEqual(new ParkingSlotItemViewModel { VehicleTypeId = 1 }.VehicleIcon, new ParkingSlotItemViewModel { VehicleTypeId = 2 }.VehicleIcon);
    }

    [Fact]
    public void Option_item_exposes_value_and_label()
    {
        var option = new OptionItem<int>(5, "Năm");
        Assert.Equal(5, option.Value);
        Assert.Equal("Năm", option.DisplayName);
    }

    // ---- language -----------------------------------------------------------------------------------------------

    [Fact]
    public void Language_change_reloads_the_map()
    {
        var h = Operator();
        var loads = h.Gate.SlotLoads;

        h.Loc.RaiseLanguageChanged();

        Assert.Equal(loads + 1, h.Gate.SlotLoads);
        Assert.Equal(3, h.Vm.AudienceOptions.Count);
    }
}

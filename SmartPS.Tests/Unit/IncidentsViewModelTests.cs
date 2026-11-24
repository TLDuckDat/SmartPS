using SmartPS.Models.Incidents;
using SmartPS.Services.Authorization;
using SmartPS.Services.Common;
using SmartPS.Services.Incidents;
using SmartPS.Services.Localization;
using SmartPS.ViewModels.Incidents;

namespace SmartPS.Tests.Unit;

/// <summary>
/// Biên bản sự cố: thống kê, lọc theo trạng thái và từ khoá, lập biên bản (nhân viên cổng hoặc Incident.Manage),
/// giải quyết biên bản (chỉ Incident.Manage), quét xe quá hạn và cách báo lỗi theo loại lỗi của dịch vụ.
/// </summary>
public class IncidentsViewModelTests
{
    private sealed class FakeIncidentService : IIncidentService
    {
        public List<IncidentInfo> Incidents { get; } = new();
        public List<(IncidentType Type, string? Plate, string Description)> Reports { get; } = new();
        public List<(int Id, string Notes)> Resolutions { get; } = new();
        public int ScanCalls { get; private set; }
        public int ListCalls { get; private set; }

        public OperationResult ReportResult { get; set; } = OperationResult.Ok("SC-2026-009");
        public OperationResult ResolveResult { get; set; } = OperationResult.Ok("SC-2026-001");
        public OperationResult ScanResult { get; set; } = OperationResult.Ok("0");

        public Task<IReadOnlyList<IncidentInfo>> GetIncidentsAsync(CancellationToken cancellationToken = default)
        {
            ListCalls++;
            return Task.FromResult<IReadOnlyList<IncidentInfo>>(Incidents.ToList());
        }

        public Task<OperationResult> ReportAsync(IncidentType type, string? licensePlate, string description, CancellationToken cancellationToken = default)
        {
            Reports.Add((type, licensePlate, description));
            return Task.FromResult(ReportResult);
        }

        public Task<OperationResult> ResolveAsync(int incidentId, string resolutionNotes, CancellationToken cancellationToken = default)
        {
            Resolutions.Add((incidentId, resolutionNotes));
            return Task.FromResult(ResolveResult);
        }

        public Task<OperationResult> ScanOverstayAsync(CancellationToken cancellationToken = default)
        {
            ScanCalls++;
            return Task.FromResult(ScanResult);
        }
    }

    private sealed record Harness(IncidentsViewModel Vm, FakeIncidentService Service, FakeDialogService Dialogs);

    private static readonly DateTime Reported = new(2026, 11, 10, 3, 0, 0, DateTimeKind.Utc);

    private static IncidentInfo Info(int id, string code, IncidentType type, IncidentStatus status = IncidentStatus.Open,
        string? plate = "51F12345", string by = "Nguyễn An", string desc = "mô tả") => new(
        id, code, type, plate, desc, status, Reported, by,
        status == IncidentStatus.Resolved ? Reported.AddHours(2) : null,
        status == IncidentStatus.Resolved ? "Quản lý" : null,
        status == IncidentStatus.Resolved ? "đã xử lý xong" : null);

    private static Harness Create(Models.Auth.User user, params IncidentInfo[] incidents)
    {
        var context = new CurrentUserContext();
        context.SetUser(user);
        var service = new FakeIncidentService();
        service.Incidents.AddRange(incidents);
        var dialogs = new FakeDialogService();
        var vm = new IncidentsViewModel(service, new PermissionService(context), dialogs);
        return new Harness(vm, service, dialogs);
    }

    private static IncidentInfo[] Sample() => new[]
    {
        Info(1, "SC-2026-001", IncidentType.LostTicket),
        Info(2, "SC-2026-002", IncidentType.Overstay, IncidentStatus.Resolved, plate: "30A99999", by: "Trần Bình"),
        Info(3, "SC-2026-003", IncidentType.Equipment, plate: null),
    };

    private static Models.Auth.User Manager() => TestUsers.Manager();

    private static Models.Auth.User Operator() => TestUsers.Operator();

    private static Models.Auth.User Viewer() => TestUsers.Build("Viewer", Constants.Permissions.ParkingView, Constants.Permissions.ReportView);

    // ---- loading ------------------------------------------------------------------------------------------------

    [Fact]
    public void Constructor_rejects_null_dependencies()
    {
        var ctx = new CurrentUserContext();
        var svc = new FakeIncidentService();
        var perms = new PermissionService(ctx);
        var dlg = new FakeDialogService();

        Assert.Throws<ArgumentNullException>(() => new IncidentsViewModel(null!, perms, dlg));
        Assert.Throws<ArgumentNullException>(() => new IncidentsViewModel(svc, null!, dlg));
        Assert.Throws<ArgumentNullException>(() => new IncidentsViewModel(svc, perms, null!));
    }

    [Fact]
    public void Load_counts_total_open_and_resolved()
    {
        var h = Create(Manager(), Sample());

        Assert.Equal(3, h.Vm.TotalIncidents);
        Assert.Equal(2, h.Vm.PendingIncidents);
        Assert.Equal(1, h.Vm.ResolvedIncidents);
        Assert.Equal(3, h.Vm.FilteredIncidents.Count);
    }

    [Fact]
    public void Empty_list_has_zero_counts()
    {
        var h = Create(Manager());
        Assert.Equal(0, h.Vm.TotalIncidents);
        Assert.Empty(h.Vm.FilteredIncidents);
    }

    [Fact]
    public void Items_show_vietnam_time_and_placeholder_for_missing_plate()
    {
        var h = Create(Manager(), Sample());

        var withoutPlate = h.Vm.FilteredIncidents.Single(i => i.IncidentId == 3);
        Assert.Equal("—", withoutPlate.LicensePlate);
        Assert.Equal(Reported.AddHours(7), withoutPlate.ReportedTime);
    }

    // ---- filters ------------------------------------------------------------------------------------------------

    [Fact]
    public void Status_filter_options_are_all_open_resolved()
    {
        var h = Create(Manager(), Sample());
        Assert.Equal(new[] { "Tất cả trạng thái", "Đang xử lý", "Đã giải quyết" }, h.Vm.StatusFilterOptions.ToArray());
    }

    [Fact]
    public void Status_filter_open_and_resolved()
    {
        var h = Create(Manager(), Sample());

        h.Vm.SelectedStatusFilterIndex = 1;
        Assert.Equal(new[] { 1, 3 }, h.Vm.FilteredIncidents.Select(i => i.IncidentId).ToArray());

        h.Vm.SelectedStatusFilterIndex = 2;
        Assert.Equal(new[] { 2 }, h.Vm.FilteredIncidents.Select(i => i.IncidentId).ToArray());

        h.Vm.SelectedStatusFilterIndex = 0;
        Assert.Equal(3, h.Vm.FilteredIncidents.Count);
    }

    [Theory]
    [InlineData("sc-2026-002", 1)]
    [InlineData("30a99", 1)]
    [InlineData("trần bình", 1)]
    [InlineData("quá hạn", 1)]
    [InlineData("  51F123 ", 1)]
    [InlineData("SC-2026", 3)]
    [InlineData("không-có", 0)]
    public void Keyword_matches_code_plate_type_or_reporter(string keyword, int expected)
    {
        var h = Create(Manager(), Sample());

        h.Vm.SearchKeyword = keyword;

        Assert.Equal(expected, h.Vm.FilteredIncidents.Count);
    }

    [Fact]
    public void Keyword_and_status_filters_combine()
    {
        var h = Create(Manager(), Sample());
        h.Vm.SearchKeyword = "SC-2026";
        h.Vm.SelectedStatusFilterIndex = 2;
        Assert.Equal(new[] { 2 }, h.Vm.FilteredIncidents.Select(i => i.IncidentId).ToArray());
    }

    [Fact]
    public async Task Selected_incident_is_kept_across_reload_by_id_and_cleared_when_gone()
    {
        var h = Create(Manager(), Sample());
        h.Vm.SelectedIncident = h.Vm.FilteredIncidents.Single(i => i.IncidentId == 2);

        await h.Vm.LoadDataAsync();
        Assert.Equal(2, h.Vm.SelectedIncident!.IncidentId);

        h.Service.Incidents.RemoveAll(i => i.IncidentId == 2);
        await h.Vm.LoadDataAsync();
        Assert.Null(h.Vm.SelectedIncident);
    }

    // ---- permissions --------------------------------------------------------------------------------------------

    [Fact]
    public void Manager_can_report_and_manage()
    {
        var h = Create(Manager(), Sample());
        Assert.True(h.Vm.CanReport);
        Assert.True(h.Vm.CanManage);
    }

    [Fact]
    public void Gate_operator_can_report_but_not_manage()
    {
        var h = Create(Operator(), Sample());

        Assert.True(h.Vm.CanReport);
        Assert.False(h.Vm.CanManage);
        Assert.True(h.Vm.OpenReportFormCommand.CanExecute(null));
        Assert.True(h.Vm.ScanOverstayCommand.CanExecute(null));
        Assert.False(h.Vm.ConfirmResolveCommand.CanExecute(null));
        Assert.False(h.Vm.ResolveCommand.CanExecute(h.Vm.FilteredIncidents[0]));
    }

    [Fact]
    public void User_without_gate_or_incident_permission_can_do_nothing()
    {
        var h = Create(Viewer(), Sample());

        Assert.False(h.Vm.CanReport);
        Assert.False(h.Vm.CanManage);
        Assert.False(h.Vm.OpenReportFormCommand.CanExecute(null));
        Assert.False(h.Vm.SubmitReportCommand.CanExecute(null));
        Assert.False(h.Vm.ScanOverstayCommand.CanExecute(null));
        Assert.False(h.Vm.ConfirmResolveCommand.CanExecute(null));
        Assert.False(h.Vm.ResolveCommand.CanExecute(h.Vm.FilteredIncidents[0]));
    }

    [Fact]
    public void Viewer_forced_commands_do_not_reach_the_service()
    {
        var h = Create(Viewer(), Sample());

        h.Vm.OpenReportFormCommand.Execute(null);
        h.Vm.SubmitReportCommand.Execute(null);
        h.Vm.ScanOverstayCommand.Execute(null);

        Assert.Empty(h.Service.Reports);
        Assert.Equal(0, h.Service.ScanCalls);
    }

    [Fact]
    public void Resolve_is_not_offered_for_incidents_already_resolved()
    {
        var h = Create(Manager(), Sample());
        var resolved = h.Vm.FilteredIncidents.Single(i => i.IsResolved);
        var open = h.Vm.FilteredIncidents.First(i => !i.IsResolved);

        Assert.False(h.Vm.ResolveCommand.CanExecute(resolved));
        Assert.True(h.Vm.ResolveCommand.CanExecute(open));
        Assert.False(h.Vm.ResolveCommand.CanExecute(null));
    }

    // ---- report -------------------------------------------------------------------------------------------------

    [Fact]
    public void Opening_the_report_form_resets_the_fields_and_preselects_the_first_type()
    {
        var h = Create(Manager(), Sample());
        h.Vm.NewLicensePlate = "old";
        h.Vm.NewDescription = "old";

        h.Vm.OpenReportFormCommand.Execute(null);

        Assert.True(h.Vm.IsReportFormOpen);
        Assert.Equal(IncidentType.LostTicket, h.Vm.NewType!.Type);
        Assert.Equal(string.Empty, h.Vm.NewLicensePlate);
        Assert.Equal(string.Empty, h.Vm.NewDescription);
        Assert.Equal(7, h.Vm.TypeOptions.Count);
    }

    [Fact]
    public void Cancel_closes_the_report_form()
    {
        var h = Create(Manager());
        h.Vm.OpenReportFormCommand.Execute(null);
        h.Vm.CancelReportCommand.Execute(null);
        Assert.False(h.Vm.IsReportFormOpen);
    }

    [Fact]
    public void Submitting_without_choosing_a_type_warns_and_does_not_call_the_service()
    {
        var h = Create(Manager());
        h.Vm.NewType = null;

        h.Vm.SubmitReportCommand.Execute(null);

        Assert.Equal(AppText.Get("Msg_Inc_ChooseType"), Assert.Single(h.Dialogs.Warnings));
        Assert.Empty(h.Service.Reports);
        Assert.False(h.Vm.IsBusy);
    }

    [Fact]
    public void Submitting_a_report_sends_the_input_closes_the_form_and_reloads()
    {
        var h = Create(Operator(), Sample());
        h.Vm.OpenReportFormCommand.Execute(null);
        h.Vm.NewType = h.Vm.TypeOptions.Single(o => o.Type == IncidentType.VehicleDamage);
        h.Vm.NewLicensePlate = "51F-123.45";
        h.Vm.NewDescription = "Trầy xước";
        var loads = h.Service.ListCalls;

        h.Vm.SubmitReportCommand.Execute(null);

        Assert.Equal((IncidentType.VehicleDamage, (string?)"51F-123.45", "Trầy xước"), Assert.Single(h.Service.Reports));
        Assert.False(h.Vm.IsReportFormOpen);
        Assert.Equal(AppText.Get("Msg_Inc_Reported", "SC-2026-009"), Assert.Single(h.Dialogs.Successes));
        Assert.Equal(loads + 1, h.Service.ListCalls);
        Assert.False(h.Vm.IsBusy);
    }

    [Fact]
    public void Report_validation_error_keeps_the_form_open_and_shows_a_warning()
    {
        var h = Create(Operator(), Sample());
        h.Vm.OpenReportFormCommand.Execute(null);
        h.Service.ReportResult = OperationResult.Fail(OperationError.Validation, "Vui lòng nhập mô tả");

        h.Vm.SubmitReportCommand.Execute(null);

        Assert.True(h.Vm.IsReportFormOpen);
        Assert.Equal("Vui lòng nhập mô tả", Assert.Single(h.Dialogs.Warnings));
        Assert.Empty(h.Dialogs.Successes);
        Assert.False(h.Vm.IsBusy);
    }

    [Fact]
    public void Report_permission_denied_shows_the_no_permission_warning()
    {
        var h = Create(Operator());
        h.Vm.OpenReportFormCommand.Execute(null);
        h.Service.ReportResult = OperationResult.Fail(OperationError.PermissionDenied, "x");

        h.Vm.SubmitReportCommand.Execute(null);

        Assert.Equal(AppText.Get("Msg_Inc_NoPermission"), Assert.Single(h.Dialogs.Warnings));
        Assert.True(h.Vm.IsReportFormOpen);
    }

    [Fact]
    public void Report_database_error_shows_an_error_dialog()
    {
        var h = Create(Operator());
        h.Vm.OpenReportFormCommand.Execute(null);
        h.Service.ReportResult = OperationResult.Fail(OperationError.DatabaseError, "mất kết nối");

        h.Vm.SubmitReportCommand.Execute(null);

        var error = Assert.Single(h.Dialogs.Errors);
        Assert.Contains("mất kết nối", error);
        Assert.Empty(h.Dialogs.Warnings);
    }

    // ---- resolve ------------------------------------------------------------------------------------------------

    [Fact]
    public void Resolve_command_opens_the_panel_with_empty_text()
    {
        var h = Create(Manager(), Sample());
        h.Vm.ResolutionText = "cũ";
        var open = h.Vm.FilteredIncidents.First(i => !i.IsResolved);

        h.Vm.ResolveCommand.Execute(open);

        Assert.True(h.Vm.IsResolvePanelOpen);
        Assert.Same(open, h.Vm.ResolvingIncident);
        Assert.Equal(string.Empty, h.Vm.ResolutionText);
    }

    [Fact]
    public void Resolve_command_ignores_already_resolved_incident()
    {
        var h = Create(Manager(), Sample());

        h.Vm.ResolveCommand.Execute(h.Vm.FilteredIncidents.Single(i => i.IsResolved));

        Assert.False(h.Vm.IsResolvePanelOpen);
    }

    [Fact]
    public void Cancel_resolve_closes_the_panel()
    {
        var h = Create(Manager(), Sample());
        h.Vm.ResolveCommand.Execute(h.Vm.FilteredIncidents.First(i => !i.IsResolved));

        h.Vm.CancelResolveCommand.Execute(null);

        Assert.False(h.Vm.IsResolvePanelOpen);
    }

    [Fact]
    public void Confirm_resolve_sends_the_incident_id_and_text_then_closes_and_reloads()
    {
        var h = Create(Manager(), Sample());
        h.Vm.ResolveCommand.Execute(h.Vm.FilteredIncidents.Single(i => i.IncidentId == 3));
        h.Vm.ResolutionText = "Đã thay camera";
        var loads = h.Service.ListCalls;

        h.Vm.ConfirmResolveCommand.Execute(null);

        Assert.Equal((3, "Đã thay camera"), Assert.Single(h.Service.Resolutions));
        Assert.False(h.Vm.IsResolvePanelOpen);
        Assert.Equal(AppText.Get("Msg_Inc_Resolved", "SC-2026-001"), Assert.Single(h.Dialogs.Successes));
        Assert.Equal(loads + 1, h.Service.ListCalls);
    }

    [Fact]
    public void Confirm_resolve_without_a_selected_incident_does_nothing()
    {
        var h = Create(Manager(), Sample());

        h.Vm.ConfirmResolveCommand.Execute(null);

        Assert.Empty(h.Service.Resolutions);
        Assert.Empty(h.Dialogs.Successes);
    }

    [Fact]
    public void Confirm_resolve_validation_failure_keeps_the_panel_open()
    {
        var h = Create(Manager(), Sample());
        h.Vm.ResolveCommand.Execute(h.Vm.FilteredIncidents.First(i => !i.IsResolved));
        h.Service.ResolveResult = OperationResult.Fail(OperationError.Validation, "Cần ghi chú xử lý");

        h.Vm.ConfirmResolveCommand.Execute(null);

        Assert.True(h.Vm.IsResolvePanelOpen);
        Assert.Equal("Cần ghi chú xử lý", Assert.Single(h.Dialogs.Warnings));
    }

    [Fact]
    public void Confirm_resolve_not_found_is_a_warning()
    {
        var h = Create(Manager(), Sample());
        h.Vm.ResolveCommand.Execute(h.Vm.FilteredIncidents.First(i => !i.IsResolved));
        h.Service.ResolveResult = OperationResult.Fail(OperationError.NotFound, "Không tìm thấy biên bản");

        h.Vm.ConfirmResolveCommand.Execute(null);

        Assert.Equal("Không tìm thấy biên bản", Assert.Single(h.Dialogs.Warnings));
    }

    // ---- overstay scan ------------------------------------------------------------------------------------------

    [Fact]
    public void Scan_with_no_new_overstays_shows_the_none_message()
    {
        var h = Create(Operator(), Sample());
        h.Service.ScanResult = OperationResult.Ok("0");

        h.Vm.ScanOverstayCommand.Execute(null);

        Assert.Equal(AppText.Get("Msg_Inc_ScanNone"), Assert.Single(h.Dialogs.Infos));
        Assert.Equal(1, h.Service.ScanCalls);
    }

    [Fact]
    public void Scan_reports_the_number_of_incidents_created_and_reloads()
    {
        var h = Create(Manager(), Sample());
        h.Service.ScanResult = OperationResult.Ok("4");
        var loads = h.Service.ListCalls;

        h.Vm.ScanOverstayCommand.Execute(null);

        Assert.Equal(AppText.Get("Msg_Inc_ScanCreated", 4), Assert.Single(h.Dialogs.Infos));
        Assert.Equal(loads + 1, h.Service.ListCalls);
    }

    [Fact]
    public void Scan_with_non_numeric_message_is_treated_as_none_created()
    {
        var h = Create(Manager(), Sample());
        h.Service.ScanResult = OperationResult.Ok("abc");

        h.Vm.ScanOverstayCommand.Execute(null);

        Assert.Equal(AppText.Get("Msg_Inc_ScanNone"), Assert.Single(h.Dialogs.Infos));
    }

    [Fact]
    public void Scan_failure_is_reported_and_busy_flag_cleared()
    {
        var h = Create(Manager(), Sample());
        h.Service.ScanResult = OperationResult.Fail(OperationError.DatabaseError, "lỗi");

        h.Vm.ScanOverstayCommand.Execute(null);

        Assert.Single(h.Dialogs.Errors);
        Assert.Empty(h.Dialogs.Infos);
        Assert.False(h.Vm.IsBusy);
    }

    // ---- IncidentItemViewModel ----------------------------------------------------------------------------------

    [Fact]
    public void Item_maps_resolved_incident_fields_and_summary()
    {
        var item = IncidentItemViewModel.FromInfo(Info(2, "SC-2026-002", IncidentType.Overstay, IncidentStatus.Resolved));

        Assert.True(item.IsResolved);
        Assert.Equal(AppText.Get("Str_Inc_StatusResolved"), item.Status);
        Assert.Equal(AppText.Get("Str_Inc_TypeOverstay"), item.IncidentType);
        Assert.Equal(Reported.AddHours(2).AddHours(7), item.ResolvedTime);
        Assert.Equal("Quản lý", item.ResolvedBy);
        Assert.Equal("đã xử lý xong", item.ResolutionNotes);
        Assert.Equal("Quản lý · 10/11/2026 12:00", item.ResolutionSummary);
    }

    [Fact]
    public void Item_open_incident_has_no_resolution_data()
    {
        var item = IncidentItemViewModel.FromInfo(Info(1, "SC-2026-001", IncidentType.LostTicket));

        Assert.False(item.IsResolved);
        Assert.Equal(AppText.Get("Str_Inc_StatusOpen"), item.Status);
        Assert.Null(item.ResolvedTime);
        Assert.Equal(AppText.Get("Str_Inc_NotHandled"), item.ResolutionSummary);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Item_blank_plate_is_shown_as_dash(string? plate)
    {
        var item = IncidentItemViewModel.FromInfo(Info(1, "SC", IncidentType.Other, plate: plate));
        Assert.Equal("—", item.LicensePlate);
    }

    [Fact]
    public void Every_incident_type_has_a_translated_name_and_the_catalog_lists_all_seven()
    {
        var types = IncidentItemViewModel.Types.ToList();
        Assert.Equal(Enum.GetValues<IncidentType>().Length, types.Count);
        Assert.All(types, t =>
        {
            var name = IncidentItemViewModel.GetTypeName(t);
            Assert.False(string.IsNullOrWhiteSpace(name));
            Assert.DoesNotContain("Str_Inc_Type", name);
        });
    }

    [Fact]
    public void Unknown_incident_type_falls_back_to_its_enum_name()
    {
        Assert.Equal("99", IncidentItemViewModel.GetTypeName((IncidentType)99));
    }

    [Fact]
    public void RefreshTexts_raises_the_localised_properties()
    {
        var item = IncidentItemViewModel.FromInfo(Info(1, "SC", IncidentType.Other));
        var raised = new List<string?>();
        item.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        item.RefreshTexts();

        Assert.Equal(new[] { "IncidentType", "Status", "ResolutionSummary" }, raised);
    }
}

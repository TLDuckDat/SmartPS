using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using SmartPS.Models.Auth;
using System.Windows.Controls.Primitives;
using SmartPS.Models.Payment;
using SmartPS.Services.Payment;
using SmartPS.UiTests.Support;

namespace SmartPS.UiTests;

/// <summary>
/// Nút thao tác của từng màn hình bị khoá/ẩn đúng khi thiếu quyền, với vai trò seed thật:
/// kiểm tra ở ViewModel (CanExecute / CanXxx) và ở view thật (IsEnabled / Visibility của nút).
/// </summary>
public class ScreenPermissionTests
{
    public static TheoryData<string> Roles => ["Admin", "Manager", "Operator", "NoPermissions"];

    private static User UserFor(string role) => role switch
    {
        "Admin" => SeedRoles.Admin(),
        "Manager" => SeedRoles.Manager(),
        "Operator" => SeedRoles.Operator(),
        _ => SeedRoles.NoPermissions()
    };

    /// <summary>Quyền mà vai trò seed có (Admin: tất cả).</summary>
    private static bool Has(string role, string permission) => role switch
    {
        "Admin" => true,
        "Manager" => SeedRoles.ManagerPermissions.Contains(permission),
        "Operator" => SeedRoles.OperatorPermissions.Contains(permission),
        _ => false
    };

    private static ICommand Command(object vm, string name) =>
        (ICommand)(vm.GetType().GetProperty(name)?.GetValue(vm) ?? throw new MissingMemberException(vm.GetType().Name, name));

    private static void AssertCommands(object vm, bool expected, string role, params string[] names)
    {
        foreach (var name in names)
        {
            Assert.True(expected == Command(vm, name).CanExecute(null),
                $"[{role}] {vm.GetType().Name}.{name}.CanExecute phải là {expected}.");
        }
    }

    // ---- ViewModel ----

    [Theory, MemberData(nameof(Roles))]
    public void Customers_buttons_are_locked_without_Parking_Configure(string role) => UiHost.Run(() =>
    {
        var vm = new ScreenFactory(UserFor(role)).Customers();
        var expected = Has(role, Permissions.ParkingConfigure);
        Assert.Equal(expected, vm.CanManage);
        AssertCommands(vm, expected, role,
            "RefreshCommand", "AddHouseholdCommand", "AddCustomerCommand", "AddVehicleCommand", "ImportCustomersCommand", "AddTicketCommand",
            "AddBlacklistCommand", "DeleteHouseholdCommand", "DeleteCustomerCommand", "DeleteTicketCommand", "CancelTicketCommand",
            "ToggleTicketCommand", "RenewTicketCommand", "ChangePlateCommand", "DeleteRowVehicleCommand", "ToggleBlacklistCommand", "DeleteBlacklistCommand");
    });

    [Theory, MemberData(nameof(Roles))]
    public void Pricing_Save_is_locked_without_Pricing_Manage(string role) => UiHost.Run(() =>
    {
        var vm = new ScreenFactory(UserFor(role)).Pricing();
        var expected = Has(role, Permissions.PricingManage);
        Assert.Equal(expected, vm.CanEdit);
        AssertCommands(vm, expected, role, "SaveCommand");
    });

    [Theory, MemberData(nameof(Roles))]
    public void Incidents_report_and_resolve_follow_their_own_permissions(string role) => UiHost.Run(() =>
    {
        var vm = new ScreenFactory(UserFor(role)).Incidents();
        var canReport = Has(role, Permissions.IncidentManage) || Has(role, Permissions.ParkingCheckIn) || Has(role, Permissions.ParkingCheckOut);
        var canManage = Has(role, Permissions.IncidentManage);
        Assert.Equal(canReport, vm.CanReport);
        Assert.Equal(canManage, vm.CanManage);
        AssertCommands(vm, canReport, role, "OpenReportFormCommand", "SubmitReportCommand", "ScanOverstayCommand");
        AssertCommands(vm, canManage, role, "ConfirmResolveCommand");
    });

    [Fact]
    public void Operator_can_report_an_incident_but_cannot_resolve_it_and_Manager_can_do_both() => UiHost.Run(() =>
    {
        var op = new ScreenFactory(SeedRoles.Operator()).Incidents();
        Assert.True(op.CanReport);
        Assert.False(op.CanManage);
        var mgr = new ScreenFactory(SeedRoles.Manager()).Incidents();
        Assert.True(mgr.CanReport && mgr.CanManage);
    });

    [Theory, MemberData(nameof(Roles))]
    public void Settings_Save_is_locked_without_Settings_Manage(string role) => UiHost.Run(() =>
    {
        var vm = new ScreenFactory(UserFor(role)).Settings();
        var expected = Has(role, Permissions.SettingsManage);
        Assert.Equal(expected, vm.CanManage);
        AssertCommands(vm, expected, role, "SaveCommand");
    });

    [Theory, MemberData(nameof(Roles))]
    public void Audit_integrity_check_is_locked_without_Audit_Verify(string role) => UiHost.Run(() =>
    {
        var vm = new ScreenFactory(UserFor(role)).Audit();
        var expected = Has(role, Permissions.AuditVerify);
        Assert.Equal(expected, vm.CanVerify);
        AssertCommands(vm, expected, role, "VerifyCommand");
    });

    [Theory, MemberData(nameof(Roles))]
    public void Users_create_edit_delete_follow_User_Create_Edit_Delete(string role) => UiHost.Run(() =>
    {
        var vm = new ScreenFactory(UserFor(role)).Users();
        AssertCommands(vm, Has(role, Permissions.UserCreate), role, "CreateUserCommand");
        AssertCommands(vm, Has(role, Permissions.UserEdit), role, "EditUserCommand");
        AssertCommands(vm, Has(role, Permissions.UserDelete), role, "DeleteUserCommand");
    });

    [Theory, MemberData(nameof(Roles))]
    public void Shifts_open_close_and_review_scope_follow_Shift_permissions(string role) => UiHost.Run(() =>
    {
        var vm = new ScreenFactory(UserFor(role)).Shifts();
        AssertCommands(vm, Has(role, Permissions.ShiftOpen), role, "OpenShiftCommand");
        AssertCommands(vm, Has(role, Permissions.ShiftClose), role, "CloseShiftCommand");
        Assert.Equal(Has(role, Permissions.ShiftReview), vm.CanViewAllShifts);
        // Chưa chọn ca nào: các nút duyệt/điều chỉnh/tạo giao dịch tay luôn khoá với mọi vai trò
        Assert.False(vm.CanReviewSelectedShift || vm.CanAdjustSelectedShift || vm.CanCreateManualTransaction);
        AssertCommands(vm, false, role, "ReviewShiftCommand", "AddAdjustmentCommand", "CreateManualTransactionCommand");
    });

    [Theory, MemberData(nameof(Roles))]
    public void Refund_is_locked_without_Payment_Refund_and_only_for_paid_payments(string role) => UiHost.Run(() =>
    {
        var vm = new ScreenFactory(UserFor(role)).Transactions();
        var paid = new PaymentHistoryItem { Status = PaymentStatus.Paid };
        var pending = new PaymentHistoryItem { Status = PaymentStatus.Pending };
        Assert.Equal(Has(role, Permissions.PaymentRefund), vm.RefundPaymentCommand.CanExecute(paid));
        Assert.False(vm.RefundPaymentCommand.CanExecute(pending));
        Assert.False(vm.RefundPaymentCommand.CanExecute(null));
    });

    [Theory, MemberData(nameof(Roles))]
    public void ParkingMap_layout_editing_needs_Parking_Configure(string role) => UiHost.Run(() =>
    {
        var vm = new ScreenFactory(UserFor(role)).ParkingMap();
        var expected = Has(role, Permissions.ParkingConfigure);
        Assert.Equal(expected, vm.CanConfigure);
        AssertCommands(vm, expected, role, "ToggleManagePanelCommand");
        if (!expected) AssertCommands(vm, false, role, "AddSlotsCommand"); // khi có quyền, nút còn phụ thuộc dữ liệu nhập
    });

    [Theory, MemberData(nameof(Roles))]
    public void Reports_export_needs_Report_Export_and_explains_why_when_locked(string role) => UiHost.Run(() =>
    {
        var vm = new ScreenFactory(UserFor(role)).Reports();
        var expected = Has(role, Permissions.ReportExport);
        Assert.Equal(expected, vm.HasExportPermission);
        if (expected) Assert.Null(vm.ExportToolTip);
        else Assert.False(string.IsNullOrWhiteSpace(vm.ExportToolTip));
        Assert.False(vm.CanExport); // chưa có báo cáo nào được tải
    });

    [Theory, MemberData(nameof(Roles))]
    public void Gate_check_in_and_check_out_buttons_follow_their_permissions(string role) => UiHost.Run(() =>
    {
        var vm = new ScreenFactory(UserFor(role)).Gate();
        // Nút xác nhận vào chỉ mở khi có quyền VÀ đã chọn loại xe (không còn loại xe mặc định)
        Assert.False(vm.ConfirmCheckInCommand.CanExecute(null), $"[{role}] chưa chọn loại xe thì nút xác nhận vào phải khoá.");
        vm.InSelectedVehicleType = new SmartPS.Models.Parking.VehicleType { VehicleTypeId = 1, TypeName = "Xe máy" };
        AssertCommands(vm, Has(role, Permissions.ParkingCheckIn), role, "ConfirmCheckInCommand");
        AssertCommands(vm, Has(role, Permissions.ParkingCheckOut), role, "ConfirmCheckOutCommand");
    });

    [Theory, MemberData(nameof(Roles))]
    public void Role_matrix_can_only_be_edited_by_the_system_admin(string role) => UiHost.Run(() =>
    {
        var vm = new ScreenFactory(UserFor(role)).Roles();
        Assert.Equal(role == "Admin", vm.CanEdit);
        Assert.False(vm.SaveCommand.CanExecute(null)); // chưa có thay đổi nào
    });

    [Fact(Skip = "BUG-ROLE-1 (cần xác nhận thiết kế): quyền Role.Manage (Permissions.cs:15) được RolePermissionService.SaveAsync kiểm tra (RolePermissionService.cs:81) nhưng RolePermissionsViewModel.CanEdit (RolePermissionsViewModel.cs:58) dùng IsAdmin() nên vai trò tuỳ chỉnh được cấp Role.Manage vẫn bị khoá nút Lưu trên màn Vai trò & quyền; quyền Role.Manage chỉ có tác dụng với Admin.")]
    public void A_custom_role_with_Role_Manage_can_edit_the_role_matrix() => UiHost.Run(() =>
    {
        var vm = new ScreenFactory(SeedRoles.Custom(Permissions.RoleView, Permissions.RoleManage)).Roles();
        Assert.True(vm.CanEdit);
    });

    // ---- View thật ----

    private static IEnumerable<FrameworkElement> LogicalElements(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is FrameworkElement fe) yield return fe;
            foreach (var nested in LogicalElements(child)) yield return nested;
        }
    }

    private static List<ButtonBase> Buttons(DependencyObject view, string commandName) =>
        LogicalElements(view).OfType<ButtonBase>()
            .Where(b => BindingOperations.GetBinding(b, ButtonBase.CommandProperty)?.Path.Path == commandName).ToList();

    private static List<FrameworkElement> BoundTo(DependencyObject view, DependencyProperty property, string path) =>
        LogicalElements(view).Where(e => BindingOperations.GetBinding(e, property)?.Path.Path == path).ToList();

    private static void AssertButtons(DependencyObject view, string role, bool expected, params string[] commandNames)
    {
        foreach (var name in commandNames)
        {
            var buttons = Buttons(view, name);
            Assert.True(buttons.Count > 0, $"Không tìm thấy nút gắn {name} trong view.");
            Assert.All(buttons, b => Assert.True(expected == b.IsEnabled, $"[{role}] nút {name} phải {(expected ? "bật" : "khoá")}."));
        }
    }

    [Theory, MemberData(nameof(Roles))]
    public void Customers_view_disables_its_action_buttons_without_Parking_Configure(string role) => UiHost.Run(() =>
    {
        var vm = new ScreenFactory(UserFor(role)).Customers();
        var view = new SmartPS.Views.Customers.CustomersView { DataContext = vm };
        UiHost.Layout(view);
        AssertButtons(view, role, Has(role, Permissions.ParkingConfigure),
            "AddHouseholdCommand", "AddCustomerCommand", "AddVehicleCommand", "AddTicketCommand", "AddBlacklistCommand",
            "ImportCustomersCommand", "RenewTicketCommand", "DeleteHouseholdCommand", "DeleteCustomerCommand");
    });

    [Theory, MemberData(nameof(Roles))]
    public void Pricing_view_disables_Save_without_Pricing_Manage(string role) => UiHost.Run(() =>
    {
        var vm = new ScreenFactory(UserFor(role)).Pricing();
        var view = new SmartPS.Views.Pricing.PricingView { DataContext = vm };
        UiHost.Layout(view);
        AssertButtons(view, role, Has(role, Permissions.PricingManage), "SaveCommand");
    });

    [Theory, MemberData(nameof(Roles))]
    public void Settings_view_disables_Save_and_the_inputs_without_Settings_Manage(string role) => UiHost.Run(() =>
    {
        var vm = new ScreenFactory(UserFor(role)).Settings();
        var view = new SmartPS.Views.Settings.SettingsView { DataContext = vm };
        UiHost.Layout(view);
        var expected = Has(role, Permissions.SettingsManage);
        AssertButtons(view, role, expected, "SaveCommand");
        var gated = BoundTo(view, UIElement.IsEnabledProperty, "CanManage");
        Assert.NotEmpty(gated);
        Assert.All(gated, e => Assert.Equal(expected, e.IsEnabled));
    });

    [Theory, MemberData(nameof(Roles))]
    public void Audit_view_disables_the_verify_button_without_Audit_Verify(string role) => UiHost.Run(() =>
    {
        var vm = new ScreenFactory(UserFor(role)).Audit();
        var view = new SmartPS.Views.Audit.AuditLogView { DataContext = vm };
        UiHost.Layout(view);
        AssertButtons(view, role, Has(role, Permissions.AuditVerify), "VerifyCommand");
    });

    [Theory, MemberData(nameof(Roles))]
    public void Incidents_view_locks_the_report_and_resolve_buttons(string role) => UiHost.Run(() =>
    {
        var vm = new ScreenFactory(UserFor(role)).Incidents();
        var view = new SmartPS.Views.Incidents.IncidentsView { DataContext = vm };
        UiHost.Layout(view);
        var canReport = Has(role, Permissions.IncidentManage) || Has(role, Permissions.ParkingCheckIn) || Has(role, Permissions.ParkingCheckOut);
        AssertButtons(view, role, canReport, "OpenReportFormCommand", "ScanOverstayCommand");
        AssertButtons(view, role, Has(role, Permissions.IncidentManage), "ConfirmResolveCommand");
    });

    [Theory, MemberData(nameof(Roles))]
    public void ParkingMap_view_hides_the_layout_editing_controls_without_Parking_Configure(string role) => UiHost.Run(() =>
    {
        var vm = new ScreenFactory(UserFor(role)).ParkingMap();
        var view = new SmartPS.Views.ParkingMap.ParkingMapView { DataContext = vm };
        UiHost.Layout(view);
        var expected = Has(role, Permissions.ParkingConfigure);
        var gated = BoundTo(view, UIElement.VisibilityProperty, "CanConfigure");
        Assert.NotEmpty(gated);
        Assert.All(gated, e => Assert.Equal(expected ? Visibility.Visible : Visibility.Collapsed, e.Visibility));
        AssertButtons(view, role, expected, "ToggleManagePanelCommand");
    });

    [Theory, MemberData(nameof(Roles))]
    public void Shifts_view_open_and_close_buttons_follow_Shift_Open_and_Close(string role) => UiHost.Run(() =>
    {
        var vm = new ScreenFactory(UserFor(role)).Shifts();
        var view = new SmartPS.Views.Shifts.ShiftsView { DataContext = vm };
        UiHost.Layout(view);
        AssertButtons(view, role, Has(role, Permissions.ShiftOpen), "OpenShiftCommand");
        AssertButtons(view, role, Has(role, Permissions.ShiftClose), "CloseShiftCommand");
    });

    [Theory, MemberData(nameof(Roles))]
    public void Gate_view_confirm_buttons_follow_check_in_and_check_out_permissions(string role) => UiHost.Run(() =>
    {
        var vm = new ScreenFactory(UserFor(role)).Gate();
        vm.InSelectedVehicleType = new SmartPS.Models.Parking.VehicleType { VehicleTypeId = 1, TypeName = "Xe máy" };
        var view = new SmartPS.Views.GateControl.GateControlView { DataContext = vm };
        UiHost.Layout(view);
        AssertButtons(view, role, Has(role, Permissions.ParkingCheckIn), "ConfirmCheckInCommand");
        AssertButtons(view, role, Has(role, Permissions.ParkingCheckOut), "ConfirmCheckOutCommand");
    });

    [Theory, MemberData(nameof(Roles))]
    public void Users_view_create_button_follows_User_Create(string role) => UiHost.Run(() =>
    {
        var vm = new ScreenFactory(UserFor(role)).Users();
        var view = new SmartPS.Views.UserManagement.UserManagementView { DataContext = vm };
        UiHost.Layout(view);
        AssertButtons(view, role, Has(role, Permissions.UserCreate), "CreateUserCommand");
    });

    [Theory, MemberData(nameof(Roles))]
    public void RolePermissions_view_disables_Save_unless_system_admin_has_changes(string role) => UiHost.Run(() =>
    {
        var vm = new ScreenFactory(UserFor(role)).Roles();
        var view = new SmartPS.Views.RolePermissions.RolePermissionsView { DataContext = vm };
        UiHost.Layout(view);
        AssertButtons(view, role, false, "SaveCommand");
    });
}

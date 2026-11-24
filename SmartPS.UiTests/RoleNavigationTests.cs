using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using SmartPS.Models.Auth;
using SmartPS.Models.Navigation;
using SmartPS.UiTests.Support;
using SmartPS.ViewModels.Dashboard;

namespace SmartPS.UiTests;

/// <summary>
/// Menu và thẻ điều hướng của DashboardViewModel/DashboardView theo từng vai trò seed thật (seed_data.sql):
/// Admin (đủ quyền), Manager, Operator, vai trò tuỳ chỉnh và người không có quyền nào.
/// </summary>
public class RoleNavigationTests
{
    private static readonly NavigationItemType[] AllItems = Enum.GetValues<NavigationItemType>();

    // Bảng kỳ vọng viết độc lập với NavigationAccessPolicy (theo yêu cầu nghiệp vụ), để bắt thay đổi chính sách vô tình.
    private static readonly NavigationItemType[] OperatorItems =
    [
        NavigationItemType.Overview, NavigationItemType.ParkingMap, NavigationItemType.Incidents, NavigationItemType.GateControl,
        NavigationItemType.Shifts, NavigationItemType.Reports, NavigationItemType.Transactions
    ];

    private static readonly NavigationItemType[] ManagerItems = AllItems.Where(i => i != NavigationItemType.Settings).ToArray();

    private static string[] Visible(DashboardViewModel vm) =>
        vm.NavItems.Where(i => i.IsVisible).Select(i => i.Id.ToString()).OrderBy(n => n, StringComparer.Ordinal).ToArray();

    private static string[] Names(IEnumerable<NavigationItemType> items) =>
        items.Select(i => i.ToString()).OrderBy(n => n, StringComparer.Ordinal).ToArray();

    [Fact]
    public void Seed_roles_are_read_from_seed_data_sql_and_match_the_documented_grants()
    {
        Assert.Equal(Permissions.GetAll().OrderBy(p => p), SeedRoles.AllPermissions.OrderBy(p => p));
        Assert.Equal(
            new[] { "Parking.CheckIn", "Parking.CheckOut", "Parking.View", "Report.View", "Shift.Close", "Shift.Open", "Shift.View" },
            SeedRoles.OperatorPermissions.OrderBy(p => p, StringComparer.Ordinal));
        Assert.Contains("Payment.Refund", SeedRoles.ManagerPermissions);
        Assert.Contains("Audit.View", SeedRoles.ManagerPermissions);
        Assert.DoesNotContain("Settings.Manage", SeedRoles.ManagerPermissions);
        Assert.DoesNotContain("Audit.Verify", SeedRoles.ManagerPermissions);
        Assert.DoesNotContain("User.Create", SeedRoles.ManagerPermissions);
        Assert.Equal(5, SeedRoles.ManagerPermissions.Count(p => p.StartsWith("Shift.", StringComparison.Ordinal)));
    }

    [Fact]
    public void Admin_sees_every_module()
    {
        UiHost.Run(() => Assert.Equal(Names(AllItems), Visible(new DashboardHarness(SeedRoles.Admin()).Vm)));
    }

    [Fact]
    public void Manager_sees_every_module_except_Settings()
    {
        UiHost.Run(() => Assert.Equal(Names(ManagerItems), Visible(new DashboardHarness(SeedRoles.Manager()).Vm)));
    }

    [Fact]
    public void Operator_sees_only_the_seven_operations_and_reporting_modules()
    {
        UiHost.Run(() => Assert.Equal(Names(OperatorItems), Visible(new DashboardHarness(SeedRoles.Operator()).Vm)));
    }

    [Fact]
    public void A_user_without_any_permission_sees_no_module_and_no_tab_is_opened()
    {
        UiHost.Run(() =>
        {
            var vm = new DashboardHarness(SeedRoles.NoPermissions()).Vm;
            Assert.Empty(Visible(vm));
            Assert.Empty(vm.OpenTabs);
            Assert.Null(vm.SelectedTab);
            Assert.All(vm.ToolbarItems, i => Assert.False(i.IsVisible));
        });
    }

    [Fact]
    public void Nobody_logged_in_sees_nothing()
    {
        UiHost.Run(() => Assert.Empty(Visible(new DashboardHarness(null).Vm)));
    }

    [Fact]
    public void Access_follows_permissions_not_the_role_name()
    {
        UiHost.Run(() =>
        {
            // Vai trò đặt tên "Manager" nhưng không có quyền nào: không thấy gì.
            Assert.Empty(Visible(new DashboardHarness(TestUsers.Build("Manager")).Vm));
            // Vai trò đặt tên "Operator" nhưng có thêm Settings.Manage: thấy Cài đặt.
            var vm = new DashboardHarness(TestUsers.Build("Operator", [.. SeedRoles.OperatorPermissions, Permissions.SettingsManage])).Vm;
            Assert.Contains(NavigationItemType.Settings.ToString(), Visible(vm));
            // Vai trò tuỳ chỉnh chỉ có Audit.View: chỉ thấy Nhật ký và mở thẳng thẻ đó.
            var audit = new DashboardHarness(SeedRoles.Custom(Permissions.AuditView)).Vm;
            Assert.Equal([NavigationItemType.AuditLog.ToString()], Visible(audit));
            Assert.Equal(NavigationItemType.AuditLog, audit.SelectedTab!.Item.Id);
        });
    }

    [Fact]
    public void GateControl_needs_either_CheckIn_or_CheckOut()
    {
        UiHost.Run(() =>
        {
            Assert.Contains("GateControl", Visible(new DashboardHarness(SeedRoles.Custom(Permissions.ParkingCheckIn)).Vm));
            Assert.Contains("GateControl", Visible(new DashboardHarness(SeedRoles.Custom(Permissions.ParkingCheckOut)).Vm));
            Assert.DoesNotContain("GateControl", Visible(new DashboardHarness(SeedRoles.Custom(Permissions.ParkingView)).Vm));
        });
    }

    [Fact]
    public void The_home_screen_is_Overview_when_allowed_otherwise_the_first_permitted_module()
    {
        UiHost.Run(() =>
        {
            foreach (var user in new[] { SeedRoles.Admin(), SeedRoles.Manager(), SeedRoles.Operator() })
            {
                var vm = new DashboardHarness(user).Vm;
                Assert.Equal(NavigationItemType.Overview, vm.SelectedTab!.Item.Id);
                Assert.Single(vm.OpenTabs);
            }

            var shiftsOnly = new DashboardHarness(SeedRoles.Custom(Permissions.ShiftView)).Vm;
            Assert.Equal(NavigationItemType.Shifts, shiftsOnly.SelectedTab!.Item.Id);
        });
    }

    [Fact]
    public void Menu_groups_are_hidden_when_none_of_their_items_is_permitted()
    {
        UiHost.Run(() =>
        {
            var op = new DashboardHarness(SeedRoles.Operator()).Vm;
            Assert.True(op.OperationsMenu.IsVisible);
            Assert.False(op.CatalogMenu.IsVisible);
            Assert.True(op.ReportsMenu.IsVisible);
            Assert.False(op.AdminMenu.IsVisible);

            var mgr = new DashboardHarness(SeedRoles.Manager()).Vm;
            Assert.True(mgr.OperationsMenu.IsVisible && mgr.CatalogMenu.IsVisible && mgr.ReportsMenu.IsVisible && mgr.AdminMenu.IsVisible);

            var none = new DashboardHarness(SeedRoles.NoPermissions()).Vm;
            Assert.False(none.OperationsMenu.IsVisible || none.CatalogMenu.IsVisible || none.ReportsMenu.IsVisible || none.AdminMenu.IsVisible);
        });
    }

    private static void WithShownDashboard(User user, Action<DashboardHarness, Window> body)
    {
        UiHost.Run(() =>
        {
            var harness = new DashboardHarness(user);
            var window = new SmartPS.Views.Dashboard.DashboardView(harness.Vm)
            {
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -3000,
                Top = 0
            };
            window.Show();
            try
            {
                window.UpdateLayout();
                body(harness, window);
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static List<MenuItem> NavigationTopMenus(Window window) =>
        UiHost.Descendants<Menu>(window).First().Items.OfType<MenuItem>()
            .Where(m => System.Windows.Data.BindingOperations.IsDataBound(m, ItemsControl.ItemsSourceProperty)).ToList();

    [Fact]
    public void The_menu_bar_hides_the_top_level_menus_the_role_cannot_use()
    {
        WithShownDashboard(SeedRoles.Operator(), (_, window) =>
        {
            var tops = NavigationTopMenus(window);
            Assert.Equal(4, tops.Count);
            Assert.Equal([Visibility.Visible, Visibility.Collapsed, Visibility.Visible, Visibility.Collapsed], tops.Select(m => m.Visibility));
        });

        WithShownDashboard(SeedRoles.Admin(), (_, window) =>
            Assert.All(NavigationTopMenus(window), m => Assert.Equal(Visibility.Visible, m.Visibility)));

        WithShownDashboard(SeedRoles.NoPermissions(), (_, window) =>
            Assert.All(NavigationTopMenus(window), m => Assert.Equal(Visibility.Collapsed, m.Visibility)));
    }

    [Fact]
    public void Each_nav_menu_item_container_is_visible_only_for_permitted_modules()
    {
        WithShownDashboard(SeedRoles.Operator(), (harness, window) =>
        {
            foreach (var top in NavigationTopMenus(window).Where(m => m.Visibility == Visibility.Visible))
            {
                top.IsSubmenuOpen = true;
                window.UpdateLayout();
                for (var i = 0; i < top.Items.Count; i++)
                {
                    var model = (NavigationMenuItem)top.Items[i];
                    var container = (MenuItem)top.ItemContainerGenerator.ContainerFromIndex(i);
                    Assert.Equal(model.IsVisible, container.Visibility == Visibility.Visible);
                }

                top.IsSubmenuOpen = false;
            }
        });
    }

    [Fact]
    public void Menu_items_that_need_no_permission_are_still_usable_without_any_permission()
    {
        WithShownDashboard(SeedRoles.NoPermissions(), (harness, _) =>
        {
            Assert.True(harness.Vm.LogoutCommand.CanExecute(null));
            Assert.True(harness.Vm.ShowProfileCommand.CanExecute(null));
            Assert.True(harness.Vm.ExitCommand.CanExecute(null));
        });
    }

    [Fact]
    public void Opening_a_forbidden_tab_directly_is_refused_warned_and_audited()
    {
        UiHost.Run(() =>
        {
            var h = new DashboardHarness(SeedRoles.Operator());
            var forbidden = h.Vm.NavItems.Where(i => !i.IsVisible).ToList();
            Assert.Equal(AllItems.Length - OperatorItems.Length, forbidden.Count);
            var openBefore = h.Vm.OpenTabs.Count;

            foreach (var item in forbidden)
            {
                h.Vm.NavigateCommand.Execute(item);
                item.OpenCommand!.Execute(null);
            }

            Assert.Equal(openBefore, h.Vm.OpenTabs.Count);
            Assert.DoesNotContain(h.Vm.OpenTabs, t => forbidden.Contains(t.Item));
            Assert.Equal(forbidden.Count * 2, h.Dialogs.Warnings.Count);
            Assert.All(h.Dialogs.Warnings, w => Assert.Equal("Msg_Nav_AccessDenied", w));
            var denied = h.Audit.Entries.Where(e => e.Action == AuditActions.AccessDenied).ToList();
            Assert.Equal(forbidden.Count * 2, denied.Count);
            Assert.All(denied, e => Assert.Equal(AuditOutcome.Denied, e.Outcome));
        });
    }

    [Fact]
    public void Keyboard_shortcuts_ignore_modules_the_role_cannot_open()
    {
        UiHost.Run(() =>
        {
            var h = new DashboardHarness(SeedRoles.Operator());
            h.Vm.CloseAllTabsCommand.Execute(null);
            foreach (var item in h.Vm.NavItems.Where(i => i.ShortcutDigit != null))
            {
                h.Vm.CloseAllTabsCommand.Execute(null);
                h.Vm.OpenByShortcutCommand.Execute(item.ShortcutDigit!.Value.ToString());
                Assert.Equal(item.IsVisible ? 1 : 0, h.Vm.OpenTabs.Count);
            }

            Assert.Empty(h.Audit.Entries.Where(e => e.Action == AuditActions.AccessDenied));
        });
    }

    [Fact]
    public void Switching_to_a_user_with_fewer_rights_closes_the_tabs_they_lost()
    {
        UiHost.Run(() =>
        {
            var h = new DashboardHarness(SeedRoles.Admin());
            foreach (var item in h.Vm.NavItems) h.Vm.NavigateCommand.Execute(item);
            Assert.Equal(AllItems.Length, h.Vm.OpenTabs.Count);

            h.Context.SetUser(SeedRoles.Operator());
            Assert.Equal(Names(OperatorItems), Names(h.Vm.OpenTabs.Select(t => t.Item.Id)));
            Assert.Contains(h.Vm.SelectedTab!.Item.Id, OperatorItems);

            h.Context.SetUser(SeedRoles.NoPermissions());
            Assert.Empty(h.Vm.OpenTabs);
            Assert.Null(h.Vm.SelectedTab);
        });
    }

    [Fact]
    public void Granting_rights_later_makes_the_new_modules_appear()
    {
        UiHost.Run(() =>
        {
            var h = new DashboardHarness(SeedRoles.Operator());
            Assert.DoesNotContain("Settings", Visible(h.Vm));
            h.Context.SetUser(SeedRoles.Admin());
            Assert.Contains("Settings", Visible(h.Vm));
        });
    }

    [Fact]
    public void Views_and_converters_do_not_decide_access_from_a_role_name()
    {
        var files = Directory.EnumerateFiles(Path.Combine(RepoPaths.AppProject, "Views"), "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".xaml.cs", StringComparison.OrdinalIgnoreCase))
            .ToList();
        files.Add(Path.Combine(RepoPaths.AppProject, "Converters", "CurrencyConverter.cs"));

        var pattern = new Regex(@"RoleName\s*(==|!=|\.Equals)|IsAdminRole|\""(Admin|Manager|Operator)\""|Role\.RoleName\s*,\s*Converter=\{StaticResource\s+(?!RoleLocalized)",
            RegexOptions.IgnoreCase);
        var hits = new List<string>();
        foreach (var file in files)
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                // Nút lọc danh sách người dùng theo vai trò chỉ là bộ lọc hiển thị, không quyết định quyền truy cập
                if (lines[i].Contains("FilterRoleCommand", StringComparison.Ordinal)) continue;
                if (pattern.IsMatch(lines[i])) hits.Add($"{XamlScan.RelativeName(file)}:{i + 1} {lines[i].Trim()}");
            }
        }

        Assert.True(hits.Count == 0, "Có chỗ so sánh tên vai trò trong view: " + string.Join(" | ", hits));
    }
}

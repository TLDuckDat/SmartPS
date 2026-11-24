using System.Windows;
using System.Windows.Controls;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using SmartPS.UiTests.Support;

namespace SmartPS.UiTests;

/// <summary>Lỗi hiển thị: nạp view theo từng ngôn ngữ, tham chiếu tài nguyên, chuỗi cứng, biểu tượng menu.</summary>
public class ViewDisplayTests
{
    private static List<(string Name, UserControl Control)> ModuleViews() =>
    [
        ("OverviewView", new SmartPS.Views.Overview.OverviewView()),
        ("GateControlView", new SmartPS.Views.GateControl.GateControlView()),
        ("ParkingMapView", new SmartPS.Views.ParkingMap.ParkingMapView()),
        ("CustomersView", new SmartPS.Views.Customers.CustomersView()),
        ("IncidentsView", new SmartPS.Views.Incidents.IncidentsView()),
        ("ReportsView", new SmartPS.Views.Reports.ReportsView()),
        ("TransactionsView", new SmartPS.Views.Transactions.TransactionsView()),
        ("ShiftsView", new SmartPS.Views.Shifts.ShiftsView()),
        ("UserManagementView", new SmartPS.Views.UserManagement.UserManagementView()),
        ("PricingView", new SmartPS.Views.Pricing.PricingView()),
        ("SettingsView", new SmartPS.Views.Settings.SettingsView()),
        ("RolePermissionsView", new SmartPS.Views.RolePermissions.RolePermissionsView()),
        ("AuditLogView", new SmartPS.Views.Audit.AuditLogView())
    ];

    [Theory]
    [InlineData("vi-VN")]
    [InlineData("en-US")]
    [InlineData("ja-JP")]
    public void All_module_views_load_and_render_in_each_language(string culture)
    {
        UiHost.Run(() =>
        {
            using var _ = UiHost.UseLanguage(culture);
            Assert.False(string.IsNullOrWhiteSpace(Application.Current.FindResource("Str_MainMenu_System") as string),
                $"Từ điển {culture} thiếu Str_MainMenu_System.");

            foreach (var (name, control) in ModuleViews())
            {
                UiHost.Layout(control);
                Assert.True(control.ActualWidth > 0 && control.ActualHeight > 0, $"{name} ({culture}) không có kích thước sau layout.");
            }

            // Cửa sổ/hộp thoại tạo được không cần tham số
            foreach (var type in typeof(SmartPS.Views.Customers.HouseholdDialog).Assembly.GetTypes()
                         .Where(t => t.Namespace?.StartsWith("SmartPS.Views", StringComparison.Ordinal) == true
                                     && typeof(Window).IsAssignableFrom(t) && !t.IsAbstract
                                     && t.GetConstructor(Type.EmptyTypes) != null))
            {
                var window = (Window)Activator.CreateInstance(type)!;
                Assert.NotNull(window.Content);
            }
        });
    }


    private static List<string> UnresolvedReferences()
    {
        var problems = new List<string>();
        var files = UiHost.ViewXamlFiles();
        Assert.True(files.Count >= 25, $"Chỉ thấy {files.Count} tệp XAML của view.");

        foreach (var culture in UiHost.Languages)
        {
            using var _ = UiHost.UseLanguage(culture);
            foreach (var file in files)
            {
                var doc = XamlScan.Load(file);
                var local = XamlScan.DefinedKeys(doc);
                foreach (var (kind, key, line) in XamlScan.ResourceReferences(doc))
                {
                    if (local.Contains(key)) continue;
                    if (Application.Current.TryFindResource(key) != null) continue;
                    problems.Add($"[{culture}] {XamlScan.RelativeName(file)}:{line} {kind} '{key}' không phân giải được");
                }
            }
        }

        return problems.Distinct().ToList();
    }

    // Khoá đã biết là thiếu ở cả ba ngôn ngữ (BUG-RES-1).
    private static readonly string[] KnownMissingKeys = ["Str_Customers_DlgAptCode", "Str_Customers_DlgAptMaxVehicles"];

    [Fact]
    public void No_new_unresolved_Static_or_Dynamic_resource_references_in_any_language()
    {
        List<string> problems = [];
        UiHost.Run(() => problems = UnresolvedReferences());
        var unexpected = problems.Where(p => !KnownMissingKeys.Any(k => p.Contains($"'{k}'", StringComparison.Ordinal))).ToList();
        Assert.True(unexpected.Count == 0, string.Join(Environment.NewLine, unexpected));
    }

    [Fact(Skip = "BUG-RES-1: SmartPS/Views/Customers/HouseholdDialog.xaml:14 và :17 dùng DynamicResource 'Str_Customers_DlgAptCode' và 'Str_Customers_DlgAptMaxVehicles' nhưng khoá không có trong Strings.vi-VN/en-US/ja-JP.xaml nên hai nhãn 'Mã căn hộ' và 'Số xe tối đa' hiển thị trống.")]
    public void Every_Static_and_Dynamic_resource_reference_in_views_resolves_in_every_language()
    {
        List<string> problems = [];
        UiHost.Run(() => problems = UnresolvedReferences());
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    // Chuỗi chữ hợp lệ không cần dịch: mã ngôn ngữ, tên thương hiệu, đơn vị tiền, nhãn kỹ thuật, nội dung mẫu lúc thiết kế.
    private static bool IsAllowedLiteral(string file, string value) => (Path.GetFileName(file), value.Trim()) switch
    {
        ("LoginView.xaml", "VI" or "EN" or "JA") => true,                   // mã ngôn ngữ trên nút chọn ngôn ngữ
        ("DashboardView.xaml", "SmartPS" or "SmartPS v") => true,            // tên thương hiệu và tiền tố phiên bản
        ("PricingView.xaml", "VNĐ") => true,                                 // đơn vị tiền tệ của ứng dụng
        ("TransactionsView.xaml", "|  TxID:" or "| TxID:") => true,          // nhãn mã giao dịch kỹ thuật
        ("NotificationDialog.xaml", "Tiêu đề thông báo" or "Nội dung thông báo hiển thị tại đây.") => true, // nội dung mẫu, được thay khi chạy
        _ => false
    };

    private static readonly HashSet<string> TextAttributes =
        ["Content", "Header", "Text", "ToolTip", "Title", "Watermark", "PlaceholderText", "Label", "Placeholder", "Description", "Hint"];

    private static readonly HashSet<string> TextElements =
        ["TextBlock", "Button", "Label", "Run", "RadioButton", "CheckBox", "MenuItem", "ToggleButton"];

    private static List<string> HardcodedTexts()
    {
        var hits = new List<string>();
        foreach (var file in UiHost.ViewXamlFiles())
        {
            var doc = XamlScan.Load(file);
            foreach (var element in doc.Descendants())
            {
                foreach (var attribute in element.Attributes().Where(a => a.Name.Namespace == XNamespace.None && TextAttributes.Contains(a.Name.LocalName)))
                {
                    var value = attribute.Value;
                    if (value.StartsWith('{') || !Regex.IsMatch(value, @"\p{L}{2}") || IsAllowedLiteral(file, value)) continue;
                    hits.Add($"{XamlScan.RelativeName(file)}:{XamlScan.Line(attribute)} {element.Name.LocalName}.{attribute.Name.LocalName}=\"{value}\"");
                }

                if (TextElements.Contains(element.Name.LocalName) && !element.HasElements)
                {
                    var text = element.Value.Trim();
                    if (text.Length > 0 && !text.StartsWith('{') && Regex.IsMatch(text, @"\p{L}{2}") && !IsAllowedLiteral(file, text))
                    {
                        hits.Add($"{XamlScan.RelativeName(file)}:{XamlScan.Line(element)} {element.Name.LocalName} nội dung=\"{text}\"");
                    }
                }
            }
        }

        return hits;
    }

    // Các chuỗi cứng đã biết (BUG-I18N-1); test dưới đây không cho phép phát sinh thêm chuỗi cứng mới.
    private static readonly string[] KnownHardcodedFiles =
    [
        "Views/Customers/ChangePlateDialog.xaml",
        "Views/Customers/CustomersView.xaml",
        "Views/Customers/HouseholdDialog.xaml",
        "Views/GateControl/GateControlView.xaml",
        "Views/Reports/ReportPreviewWindow.xaml"
    ];

    [Fact]
    public void No_new_hardcoded_display_text_appears_outside_the_known_files()
    {
        var unexpected = HardcodedTexts()
            .Where(h => !KnownHardcodedFiles.Any(f => h.StartsWith(f + ":", StringComparison.Ordinal)))
            .ToList();
        Assert.True(unexpected.Count == 0, "Chuỗi cứng mới trong view:" + Environment.NewLine + string.Join(Environment.NewLine, unexpected));
    }

    [Fact(Skip = "BUG-I18N-1: 5 tệp XAML còn chuỗi tiếng Việt viết cứng trong Content/Header/Text/ToolTip (không đổi theo ngôn ngữ en-US/ja-JP): ChangePlateDialog.xaml (Title, 'Biển số hiện tại:', 'Phương tiện mới:', 'Lý do đổi:', 'Đổi Biển Số'), CustomersView.xaml:410,440,504,567,571,589-603, HouseholdDialog.xaml:20, GateControlView.xaml:931,1080,1084,1088, ReportPreviewWindow.xaml:7,25,27,43,51,60,66. Chạy lại với nhóm Fact này để xem danh sách đầy đủ.")]
    public void Views_contain_no_hardcoded_display_text()
    {
        var hits = HardcodedTexts();
        Assert.True(hits.Count == 0, $"{hits.Count} chuỗi cứng:" + Environment.NewLine + string.Join(Environment.NewLine, hits));
    }

    [Fact]
    public void Known_hardcoded_file_list_is_not_stale()
    {
        var hits = HardcodedTexts();
        foreach (var file in KnownHardcodedFiles)
        {
            Assert.Contains(hits, h => h.StartsWith(file + ":", StringComparison.Ordinal));
        }
    }

    private static bool IsBound(MenuItem m) => System.Windows.Data.BindingOperations.IsDataBound(m, ItemsControl.ItemsSourceProperty);

    private static IEnumerable<MenuItem> LeafMenuItems(ItemsControl root)
    {
        foreach (var item in root.Items.OfType<MenuItem>())
        {
            if (item.Items.Count == 0 && !IsBound(item)) yield return item;
            else if (!IsBound(item))
            {
                foreach (var leaf in LeafMenuItems(item)) yield return leaf;
            }
        }
    }

    private static bool BoundMenuHasIconInContainerStyle(MenuItem menu) =>
        menu.ItemContainerStyle?.Setters.OfType<Setter>().Any(s => s.Property == MenuItem.IconProperty) == true;

    [Fact]
    public void Navigation_menus_Operations_Catalog_Reports_Admin_give_every_item_an_icon()
    {
        UiHost.Run(() =>
        {
            var window = new SmartPS.Views.Dashboard.DashboardView(new DashboardHarness(SeedRoles.Admin()).Vm);
            var menu = UiHost.Descendants<Menu>(window.Content as DependencyObject ?? window).First();
            var bound = menu.Items.OfType<MenuItem>().Where(m => IsBound(m)).ToList();
            Assert.Equal(4, bound.Count);
            Assert.All(bound, m => Assert.True(BoundMenuHasIconInContainerStyle(m), $"Menu '{m.Header}' thiếu Icon trong ItemContainerStyle."));
        });
    }

    [Fact(Skip = "BUG-MENU-1: các mục lá của menu 'Hệ thống' và 'Trợ giúp' trong DashboardView.xaml (dòng 304-345: Ngôn ngữ, Thông tin cá nhân, Làm mới, Đóng thẻ, Đóng tất cả, Đăng xuất, Thoát, Hướng dẫn, Phím tắt, Giới thiệu) không đặt Icon, trong khi mọi mục của Nghiệp vụ/Danh mục/Báo cáo/Quản trị đều có Icon (NavMenuItemStyle) nên cột biểu tượng của menu bị lệch/trống.")]
    public void System_and_Help_menu_leaf_items_have_an_icon_like_the_other_menus()
    {
        UiHost.Run(() =>
        {
            var window = new SmartPS.Views.Dashboard.DashboardView(new DashboardHarness(SeedRoles.Admin()).Vm);
            var menu = UiHost.Descendants<Menu>(window.Content as DependencyObject ?? window).First();
            var missing = new List<string>();
            foreach (var top in menu.Items.OfType<MenuItem>().Where(m => !IsBound(m)))
            {
                foreach (var leaf in LeafMenuItems(top).Where(l => l.Icon == null))
                {
                    missing.Add($"{top.Header} > {leaf.Header}");
                }
            }

            Assert.True(missing.Count == 0, $"{missing.Count} mục lá không có Icon: " + string.Join("; ", missing));
        });
    }
}

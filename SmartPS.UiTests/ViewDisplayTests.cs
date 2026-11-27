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

    [Fact]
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

    [Fact]
    public void Views_contain_no_hardcoded_display_text()
    {
        var hits = HardcodedTexts();
        Assert.True(hits.Count == 0, $"{hits.Count} chuỗi cứng:" + Environment.NewLine + string.Join(Environment.NewLine, hits));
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

    [Fact]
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

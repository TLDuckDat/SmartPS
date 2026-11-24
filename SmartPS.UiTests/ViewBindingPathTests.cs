using System.Collections;
using System.Reflection;
using System.Xml.Linq;
using SmartPS.UiTests.Support;

namespace SmartPS.UiTests;

/// <summary>
/// Bắt Binding sai tên: mọi {Binding Path} ngoài template và mọi cột DataGridTextColumn của view phải trỏ tới
/// thuộc tính có thật trên ViewModel khai báo cho view (theo DataTemplate trong DashboardView.xaml).
/// </summary>
public class ViewBindingPathTests
{
    private static readonly Assembly AppAssembly = typeof(SmartPS.ViewModels.ViewModelBase).Assembly;

    private static Type? ResolveClr(XElement context, string prefixedName)
    {
        var parts = prefixedName.Split(':');
        var ns = parts.Length == 2 ? context.GetNamespaceOfPrefix(parts[0]) : context.GetDefaultNamespace();
        var name = parts[^1];
        var clr = ns?.NamespaceName;
        if (clr == null || !clr.StartsWith("clr-namespace:", StringComparison.Ordinal)) return null;
        var clrNamespace = clr["clr-namespace:".Length..].Split(';')[0];
        return AppAssembly.GetType($"{clrNamespace}.{name}");
    }

    /// <summary>Tên lớp view -> kiểu ViewModel, lấy từ các DataTemplate trong DashboardView.xaml.</summary>
    private static Dictionary<string, Type> ViewModelByViewClass()
    {
        var map = new Dictionary<string, Type>(StringComparer.Ordinal);
        var doc = XamlScan.Load(Path.Combine(RepoPaths.AppProject, "Views", "Dashboard", "DashboardView.xaml"));
        foreach (var template in doc.Descendants().Where(e => e.Name.LocalName == "DataTemplate" && e.Attribute("DataType") != null))
        {
            var dataType = template.Attribute("DataType")!.Value.Trim('{', '}').Replace("x:Type", string.Empty).Trim();
            var vmType = ResolveClr(template, dataType);
            var viewElement = template.Elements().FirstOrDefault();
            if (vmType == null || viewElement == null) continue;
            map[viewElement.Name.LocalName] = vmType;
        }

        return map;
    }

    private static Type? ElementType(Type collection)
    {
        if (collection == typeof(string)) return null;
        var enumerable = collection.GetInterfaces().Append(collection)
            .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>));
        return enumerable?.GetGenericArguments()[0];
    }

    /// <summary>Đi theo đường dẫn; trả về thông báo lỗi nếu một đoạn không tồn tại, null nếu hợp lệ hoặc không kiểm tra được.</summary>
    private static string? CheckPath(Type start, string path, out Type? endType)
    {
        endType = null;
        var current = start;
        foreach (var raw in path.Split('.'))
        {
            var segment = raw.Trim();
            if (segment.Length == 0 || segment.StartsWith('(') || segment.Contains('/')) return null;
            var bracket = segment.IndexOf('[');
            var hasIndexer = bracket >= 0;
            var name = hasIndexer ? segment[..bracket] : segment;
            if (name.Length > 0)
            {
                var prop = current.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.FlattenHierarchy);
                if (prop == null)
                {
                    // Binding WPF còn đọc được field công khai và thuộc tính của interface
                    var field = current.GetField(name, BindingFlags.Public | BindingFlags.Instance);
                    var viaInterface = current.GetInterfaces().Select(i => i.GetProperty(name)).FirstOrDefault(p => p != null);
                    if (field == null && viaInterface == null)
                        return $"'{name}' không có trên {current.Name}";
                    current = field?.FieldType ?? viaInterface!.PropertyType;
                }
                else
                {
                    current = prop.PropertyType;
                }
            }

            if (hasIndexer) return null; // sau chỉ mục không suy được kiểu
            if (Nullable.GetUnderlyingType(current) is { } inner) current = inner;
        }

        endType = current;
        return null;
    }

    private static List<string> FindProblems(out int checkedBindings)
    {
        var problems = new List<string>();
        var count = 0;
        var map = ViewModelByViewClass();
        Assert.True(map.Count >= 13, $"Chỉ ánh xạ được {map.Count} view -> ViewModel từ DashboardView.xaml.");

        foreach (var file in UiHost.ViewXamlFiles())
        {
            var doc = XamlScan.Load(file);
            var cls = doc.Root?.Attribute(XamlScan.X + "Class")?.Value.Split('.').Last();
            if (cls == null || !map.TryGetValue(cls, out var vmType)) continue;

            foreach (var element in doc.Descendants())
            {
                if (element.Name.LocalName.StartsWith("DataGrid", StringComparison.Ordinal) && element.Name.LocalName.EndsWith("Column", StringComparison.Ordinal))
                    continue; // cột xử lý riêng theo DataGrid
                if (XamlScan.InNestedContext(element)) continue;

                foreach (var attribute in element.Attributes().Where(a => a.Value.TrimStart().StartsWith("{Binding", StringComparison.Ordinal)))
                {
                    var path = XamlScan.SimpleBindingPath(attribute.Value);
                    if (string.IsNullOrEmpty(path) || path == ".") continue;
                    count++;
                    var error = CheckPath(vmType, path, out _);
                    if (error != null)
                        problems.Add($"{XamlScan.RelativeName(file)}:{XamlScan.Line(attribute)} {element.Name.LocalName}.{attribute.Name.LocalName} Binding '{path}': {error} ({vmType.Name})");
                }

                if (element.Name.LocalName != "DataGrid") continue;
                var itemsPath = element.Attribute("ItemsSource") is { } items ? XamlScan.SimpleBindingPath(items.Value) : null;
                if (string.IsNullOrEmpty(itemsPath) || CheckPath(vmType, itemsPath, out var collectionType) != null || collectionType == null) continue;
                var itemType = ElementType(collectionType);
                if (itemType == null) continue;

                var columns = element.Descendants().Where(c => c.Name.LocalName.StartsWith("DataGrid", StringComparison.Ordinal)
                                                                && c.Name.LocalName.EndsWith("Column", StringComparison.Ordinal)
                                                                && !c.Name.LocalName.Contains('.')).ToList();
                foreach (var column in columns)
                {
                    foreach (var attrName in new[] { "Binding", "SortMemberPath" })
                    {
                        var attr = column.Attribute(attrName);
                        if (attr == null) continue;
                        var colPath = attrName == "Binding" ? XamlScan.SimpleBindingPath(attr.Value) : attr.Value;
                        if (string.IsNullOrEmpty(colPath) || colPath == ".") continue;
                        count++;
                        var error = CheckPath(itemType, colPath, out _);
                        if (error != null)
                            problems.Add($"{XamlScan.RelativeName(file)}:{XamlScan.Line(attr)} cột DataGrid {attrName} '{colPath}': {error} (dòng dữ liệu {itemType.Name})");
                    }
                }
            }
        }

        checkedBindings = count;
        return problems;
    }

    [Fact]
    public void Bindings_and_datagrid_columns_point_to_existing_viewmodel_properties()
    {
        var problems = FindProblems(out var checkedCount);
        Assert.True(checkedCount >= 150, $"Chỉ kiểm tra được {checkedCount} binding; bộ quét có thể đã hỏng.");
        Assert.True(problems.Count == 0, $"{problems.Count} binding sai tên:" + Environment.NewLine + string.Join(Environment.NewLine, problems));
    }

    [Fact]
    public void Path_checker_detects_a_misspelled_property_and_accepts_a_valid_nested_path()
    {
        var vmType = typeof(SmartPS.ViewModels.Dashboard.DashboardViewModel);
        Assert.Null(CheckPath(vmType, "OperationsMenu.IsVisible", out _));
        Assert.NotNull(CheckPath(vmType, "OperationsMenu.IsVisibel", out _));
        Assert.NotNull(CheckPath(vmType, "OpenTabss", out _));
    }

    [Fact]
    public void Every_navigation_view_has_a_viewmodel_in_the_dashboard_templates()
    {
        var map = ViewModelByViewClass();
        foreach (var name in new[]
                 {
                     "OverviewView", "GateControlView", "ParkingMapView", "CustomersView", "IncidentsView", "ReportsView",
                     "TransactionsView", "ShiftsView", "UserManagementView", "PricingView", "SettingsView",
                     "RolePermissionsView", "AuditLogView"
                 })
        {
            Assert.True(map.ContainsKey(name), $"DashboardView.xaml thiếu DataTemplate cho {name}.");
        }
    }
}

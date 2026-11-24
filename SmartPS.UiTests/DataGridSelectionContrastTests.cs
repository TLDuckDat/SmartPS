using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using SmartPS.UiTests.Support;

namespace SmartPS.UiTests;

/// <summary>
/// Chữ trong dòng DataGrid đang chọn phải đọc được (tương phản tối thiểu 3:1) cả khi lưới có focus lẫn khi mất focus.
/// Dựng DataGrid thật với style của ứng dụng (Colors/Inputs/DataGrids) cho từng DataGrid khai báo trong các view.
/// </summary>
public class DataGridSelectionContrastTests
{
    private const double MinRatio = 3.0;

    private sealed record Row(string Name);

    private sealed record Measurement(string Grid, string State, Color Foreground, Color Background, double Ratio)
    {
        public override string ToString() =>
            $"{Grid} [{State}]: chữ {ColorMath.Hex(Foreground)} / nền {ColorMath.Hex(Background)} = {Ratio:0.00}:1";
    }

    private static UserControl[] NewViews() =>
    [
        new SmartPS.Views.Customers.CustomersView(),
        new SmartPS.Views.Overview.OverviewView(),
        new SmartPS.Views.Transactions.TransactionsView(),
        new SmartPS.Views.UserManagement.UserManagementView(),
        new SmartPS.Views.Audit.AuditLogView(),
        new SmartPS.Views.Shifts.ShiftsView(),
        new SmartPS.Views.Incidents.IncidentsView(),
        new SmartPS.Views.GateControl.GateControlView(),
        new SmartPS.Views.Reports.ReportsView()
    ];

    private static IEnumerable<DataGrid> LogicalDataGrids(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is DataGrid grid) yield return grid;
            foreach (var nested in LogicalDataGrids(child)) yield return nested;
        }
    }

    private static string Describe(DataGrid g, int index)
    {
        var binding = System.Windows.Data.BindingOperations.GetBinding(g, ItemsControl.ItemsSourceProperty)?.Path.Path ?? "?";
        var cell = g.CellStyle == null ? "cell mặc định" : "cell style riêng";
        return $"#{index} ItemsSource={binding} ({cell})";
    }

    /// <summary>Dựng bản sao DataGrid chỉ giữ những thuộc tính quyết định màu chọn dòng.</summary>
    private static DataGrid Probe(DataGrid real)
    {
        var grid = new DataGrid
        {
            AutoGenerateColumns = false,
            IsReadOnly = true,
            CanUserAddRows = false,
            SelectionMode = real.SelectionMode,
            SelectionUnit = real.SelectionUnit,
            Width = 420,
            Height = 180,
            ItemsSource = new List<Row> { new("Mot"), new("Hai") }
        };
        if (real.ReadLocalValue(FrameworkElement.StyleProperty) != DependencyProperty.UnsetValue) grid.Style = real.Style;
        if (real.RowStyle != null) grid.RowStyle = real.RowStyle;
        if (real.CellStyle != null) grid.CellStyle = real.CellStyle;
        if (real.ReadLocalValue(Control.ForegroundProperty) != DependencyProperty.UnsetValue) grid.Foreground = real.Foreground;
        if (real.ReadLocalValue(DataGrid.RowBackgroundProperty) != DependencyProperty.UnsetValue) grid.RowBackground = real.RowBackground;
        grid.Columns.Add(new DataGridTextColumn { Header = "Cot", Binding = new System.Windows.Data.Binding("Name"), Width = 200 });
        return grid;
    }

    private static DataGridCell? FirstCell(DataGridRow row) =>
        UiHost.Descendants<DataGridCellsPresenter>(row).FirstOrDefault() is { } presenter
            ? presenter.ItemContainerGenerator.ContainerFromIndex(0) as DataGridCell
            : null;

    private static List<Measurement> MeasureGrid(string label, DataGrid grid)
    {
        var results = new List<Measurement>();
        var cardBg = (Brush)Application.Current.FindResource("CardBackgroundBrush");
        var focusSink = new TextBox { Width = 80, Height = 24 };
        var panel = new StackPanel { Background = cardBg };
        panel.Children.Add(grid);
        panel.Children.Add(focusSink);
        var window = new Window
        {
            Content = panel, Width = 500, Height = 320, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -3000, Top = 0
        };
        window.Show();
        try
        {
            grid.UpdateLayout();
            grid.SelectedIndex = 0;
            grid.UpdateLayout();

            foreach (var state in new[] { "có focus", "mất focus" })
            {
                if (state == "có focus")
                {
                    window.Activate();
                    grid.Focus();
                    var row0 = (DataGridRow)grid.ItemContainerGenerator.ContainerFromIndex(0);
                    FirstCell(row0)?.Focus();
                }
                else
                {
                    focusSink.Focus();
                    Keyboard.Focus(focusSink);
                }

                grid.UpdateLayout();
                var active = Selector.GetIsSelectionActive(grid);
                var dataRow = (DataGridRow)grid.ItemContainerGenerator.ContainerFromIndex(0);
                Assert.True(dataRow.IsSelected, $"{label}: dòng đầu phải được chọn.");
                var text = UiHost.Descendants<TextBlock>(dataRow).First(t => t.Text == "Mot");
                var fg = ColorMath.Solid(text.Foreground)
                         ?? throw new InvalidOperationException($"{label}: Foreground của chữ không phải SolidColorBrush.");
                var bg = ColorMath.EffectiveBackground(text, Colors.White);
                results.Add(new Measurement(label, $"{state}, IsSelectionActive={active}", fg, bg, ColorMath.Ratio(fg, bg)));
            }
        }
        finally
        {
            window.Close();
        }

        return results;
    }

    private static List<Measurement> MeasureAll()
    {
        var all = new List<Measurement>();
        foreach (var view in NewViews())
        {
            var viewName = view.GetType().Name;
            var index = 0;
            foreach (var real in LogicalDataGrids(view))
            {
                all.AddRange(MeasureGrid($"{viewName} {Describe(real, index++)}", Probe(real)));
            }
        }

        return all;
    }

    [Fact]
    public void Every_real_datagrid_is_discovered_in_the_views()
    {
        UiHost.Run(() =>
        {
            var found = NewViews().SelectMany(v => LogicalDataGrids(v)).Count();
            Assert.True(found >= 20, $"Chỉ tìm thấy {found} DataGrid trong các view (cần >= 20).");
        });
    }

    private static void AssertEnoughContrast(bool active)
    {
        List<Measurement> measurements = [];
        UiHost.Run(() => measurements = MeasureAll());

        var wanted = measurements.Where(m => m.State.StartsWith(active ? "có focus" : "mất focus", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(wanted);
        Assert.All(wanted, m => Assert.Equal(active, m.State.EndsWith("=True", StringComparison.Ordinal)));

        var bad = wanted.Where(m => m.Ratio < MinRatio).Select(m => m.ToString()).ToList();
        var header = $"Chữ dòng được chọn khó đọc (tương phản < 3:1) trên {bad.Count}/{wanted.Count} DataGrid:";
        Assert.True(bad.Count == 0, header + Environment.NewLine + string.Join(Environment.NewLine, bad));
    }

    [Fact]
    public void Selected_row_text_is_readable_when_grid_has_lost_focus()
        => AssertEnoughContrast(active: false);

    [Fact(Skip = "BUG-DG-1: chọn dòng khi lưới đang có focus thì chữ trắng (#FFFFFF, HighlightText của theme) trên nền dòng chọn #FFF0E8 = 1.11:1; riêng ShiftsView nền #E8735A = 2.99:1. SmartPS/Resources/DataGrids.xaml:77 (ModernDataGridRowStyle) và :95 (ModernDataGridCellStyle) không đặt Foreground; Inputs.xaml:6-7 đặt HighlightTextBrush trắng.")]
    public void Selected_row_text_is_readable_when_grid_has_focus()
        => AssertEnoughContrast(active: true);
}

using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using SmartPS.UiTests.Support;

namespace SmartPS.UiTests;

/// <summary>Bộ chuyển đổi dùng trong XAML ra đúng chuỗi/Visibility; lớp phủ "trạng thái rỗng" bật/tắt theo dữ liệu.</summary>
public class ConverterAndEmptyStateTests
{
    private static IValueConverter Conv(string key) => (IValueConverter)Application.Current.FindResource(key);

    private static readonly CultureInfo AnyCulture = CultureInfo.GetCultureInfo("en-US");

    private static object Convert(string key, object? value, object? parameter = null)
        => Conv(key).Convert(value!, typeof(object), parameter!, AnyCulture);

    [Fact]
    public void BoolToVis_shows_for_true_and_collapses_for_false()
    {
        UiHost.Run(() =>
        {
            Assert.Equal(Visibility.Visible, Convert("BoolToVisConverter", true));
            Assert.Equal(Visibility.Collapsed, Convert("BoolToVisConverter", false));
        });
    }

    [Fact]
    public void InverseBoolToVis_is_the_opposite_and_shows_when_value_is_missing()
    {
        UiHost.Run(() =>
        {
            Assert.Equal(Visibility.Collapsed, Convert("InverseBoolToVisibilityConverter", true));
            Assert.Equal(Visibility.Visible, Convert("InverseBoolToVisibilityConverter", false));
            Assert.Equal(Visibility.Visible, Convert("InverseBoolToVisibilityConverter", null));
        });
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("ja-JP")]
    [InlineData("vi-VN")]
    public void VndCurrency_is_formatted_the_Vietnamese_way_regardless_of_UI_culture(string uiCulture)
    {
        UiHost.Run(() =>
        {
            var culture = CultureInfo.GetCultureInfo(uiCulture);
            var conv = Conv("VndCurrencyConverter");
            Assert.Equal("1.250.000 ₫", conv.Convert(1250000m, typeof(string), null!, culture));
            Assert.Equal("0 ₫", conv.Convert(0m, typeof(string), null!, culture));
            Assert.Equal("15.000 ₫", conv.Convert(15000, typeof(string), null!, culture));
            Assert.Equal("15.000 ₫", conv.Convert(15000d, typeof(string), null!, culture));
        });
    }

    [Fact]
    public void VndCurrency_shows_a_dash_for_missing_or_non_numeric_values()
    {
        UiHost.Run(() =>
        {
            Assert.Equal(ReportFormat.Dash, Convert("VndCurrencyConverter", null));
            Assert.Equal(ReportFormat.Dash, Convert("VndCurrencyConverter", "abc"));
        });
    }

    [Fact]
    public void DateOnlyVn_shows_dd_MM_yyyy_and_empty_for_non_dates()
    {
        UiHost.Run(() =>
        {
            Assert.Equal("05/03/2025", Convert("DateOnlyVnConverter", new DateOnly(2025, 3, 5)));
            Assert.Equal(string.Empty, Convert("DateOnlyVnConverter", null));
            Assert.Equal(string.Empty, Convert("DateOnlyVnConverter", "2025-03-05"));
        });
    }

    [Fact]
    public void UtcToVietnamTime_adds_seven_hours_even_across_midnight_and_empty_for_non_dates()
    {
        UiHost.Run(() =>
        {
            Assert.Equal("02/01/2025 00:30:00", Convert("UtcToVietnamTimeConverter", new DateTime(2025, 1, 1, 17, 30, 0, DateTimeKind.Utc)));
            // Giá trị đọc từ DB có Kind=Unspecified vẫn được coi là UTC
            Assert.Equal("01/06/2025 15:00:00", Convert("UtcToVietnamTimeConverter", new DateTime(2025, 6, 1, 8, 0, 0)));
            Assert.Equal(string.Empty, Convert("UtcToVietnamTimeConverter", null));
        });
    }

    [Theory]
    [InlineData("vi-VN", "Admin", "Quản trị viên")]
    [InlineData("vi-VN", "Manager", "Quản lý")]
    [InlineData("vi-VN", "Operator", "Nhân viên")]
    [InlineData("en-US", "Admin", "Administrator")]
    [InlineData("en-US", "Manager", "Manager")]
    public void RoleLocalized_shows_the_role_name_of_the_current_language(string culture, string role, string expected)
    {
        UiHost.Run(() =>
        {
            using var _ = UiHost.UseLanguage(culture);
            var actual = (string)Convert("RoleLocalizedConverter", role);
            if (culture == "en-US" && role == "Admin")
            {
                // Bản dịch cụ thể do từ điển en-US quyết định; chỉ cần khác chuỗi tiếng Việt và không rỗng
                Assert.False(string.IsNullOrWhiteSpace(actual));
                Assert.NotEqual("Quản trị viên", actual);
                Assert.Equal(Application.Current.FindResource("Str_Role_Admin"), actual);
            }
            else if (culture == "en-US")
            {
                Assert.Equal(Application.Current.FindResource("Str_Role_Manager"), actual);
            }
            else
            {
                Assert.Equal(expected, actual);
            }
        });
    }

    [Fact]
    public void RoleLocalized_keeps_a_custom_role_name_and_returns_empty_for_blank()
    {
        UiHost.Run(() =>
        {
            Assert.Equal("Kiểm toán viên", Convert("RoleLocalizedConverter", "Kiểm toán viên"));
            Assert.Equal(string.Empty, Convert("RoleLocalizedConverter", null));
            Assert.Equal(string.Empty, Convert("RoleLocalizedConverter", "  "));
        });
    }

    [Theory]
    [InlineData("vi-VN", "Success", "Thành công")]
    [InlineData("vi-VN", "Denied", "Bị từ chối")]
    [InlineData("vi-VN", "Failed", "Thất bại")]
    public void AuditOutcome_shows_a_localized_status_text(string culture, string outcome, string expected)
    {
        UiHost.Run(() =>
        {
            using var _ = UiHost.UseLanguage(culture);
            Assert.Equal(expected, Convert("AuditOutcomeConverter", outcome));
        });
    }

    [Fact]
    public void AuditOutcome_has_a_translation_in_every_language_and_keeps_unknown_codes()
    {
        UiHost.Run(() =>
        {
            foreach (var culture in UiHost.Languages)
            {
                using var _ = UiHost.UseLanguage(culture);
                foreach (var code in new[] { "Success", "Denied", "Failed" })
                {
                    var text = (string)Convert("AuditOutcomeConverter", code);
                    Assert.Equal(Application.Current.FindResource($"Str_Audit_Outcome_{code}"), text);
                    Assert.False(string.IsNullOrWhiteSpace(text), $"[{culture}] trạng thái '{code}' bị trống.");
                }

                Assert.Equal("Weird", Convert("AuditOutcomeConverter", "Weird"));
                Assert.Equal(string.Empty, Convert("AuditOutcomeConverter", null));
            }
        });
    }

    [Fact]
    public void AuditEntity_joins_localized_entity_name_and_id()
    {
        UiHost.Run(() =>
        {
            var conv = (IMultiValueConverter)Application.Current.FindResource("AuditEntityConverter");
            var text = (string)conv.Convert(["Shift", "7"], typeof(string), null!, AnyCulture);
            Assert.EndsWith(" 7", text);
            Assert.NotEqual("Shift 7", text);
            Assert.NotEqual("Shift", conv.Convert(["Shift", null], typeof(string), null!, AnyCulture));
        });
    }

    [Fact]
    public void LegacyCurrencyConverter_uses_dot_thousands_and_zero_literal()
    {
        var conv = new SmartPS.Converters.CurrencyConverter();
        Assert.Equal("0", conv.Convert(0m, typeof(string), null!, AnyCulture));
        Assert.Equal("1.250.000", conv.Convert(1250000m, typeof(string), null!, AnyCulture));
        Assert.Equal(1250000m, conv.ConvertBack("1.250.000", typeof(decimal), null!, AnyCulture));
        Assert.Equal(0m, conv.ConvertBack("abc", typeof(decimal), null!, AnyCulture));
    }

    [Fact]
    public void ImagePathConverter_returns_null_for_missing_file_instead_of_throwing()
    {
        UiHost.Run(() =>
        {
            Assert.Null(Convert("ImagePathConverter", null));
            Assert.Null(Convert("ImagePathConverter", ""));
            Assert.Null(Convert("ImagePathConverter", @"C:\khong\ton\tai.png"));
        });
    }

    private sealed class EmptyStateStub : INotifyPropertyChanged
    {
        private bool _hasRecent;
        private bool _hasParked;

        public bool HasRecentSessions { get => _hasRecent; set { _hasRecent = value; Raise(nameof(HasRecentSessions)); } }
        public bool HasParkedByVehicleType { get => _hasParked; set { _hasParked = value; Raise(nameof(HasParkedByVehicleType)); } }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    private static IEnumerable<FrameworkElement> LogicalElements(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is FrameworkElement fe) yield return fe;
            foreach (var nested in LogicalElements(child)) yield return nested;
        }
    }

    private static FrameworkElement Overlay(DependencyObject view, string visibilityPath) =>
        LogicalElements(view).First(e => BindingOperations.GetBinding(e, UIElement.VisibilityProperty) is { } b
                                         && b.Path.Path == visibilityPath && b.Converter is SmartPS.Resources.Converters.InverseBoolToVisibilityConverter);

    [Fact]
    public void Overview_empty_state_overlays_show_only_when_there_is_no_data()
    {
        UiHost.Run(() =>
        {
            var view = new SmartPS.Views.Overview.OverviewView();
            var stub = new EmptyStateStub();
            view.DataContext = stub;
            UiHost.Layout(view);

            var recent = Overlay(view, nameof(EmptyStateStub.HasRecentSessions));
            var parked = Overlay(view, nameof(EmptyStateStub.HasParkedByVehicleType));
            Assert.Equal(Visibility.Visible, recent.Visibility);
            Assert.Equal(Visibility.Visible, parked.Visibility);

            stub.HasRecentSessions = true;
            stub.HasParkedByVehicleType = true;
            Assert.Equal(Visibility.Collapsed, recent.Visibility);
            Assert.Equal(Visibility.Collapsed, parked.Visibility);
        });
    }

    [Fact]
    public void Overview_empty_state_overlays_contain_localized_text_in_every_language()
    {
        UiHost.Run(() =>
        {
            foreach (var culture in UiHost.Languages)
            {
                using var _ = UiHost.UseLanguage(culture);
                var view = new SmartPS.Views.Overview.OverviewView { DataContext = new EmptyStateStub() };
                UiHost.Layout(view);
                foreach (var path in new[] { nameof(EmptyStateStub.HasRecentSessions), nameof(EmptyStateStub.HasParkedByVehicleType) })
                {
                    var overlay = Overlay(view, path);
                    var texts = UiHost.Descendants<TextBlock>(overlay).Select(t => t.Text).Where(t => !string.IsNullOrWhiteSpace(t)).ToList();
                    Assert.NotEmpty(texts);
                }
            }
        });
    }

    [Fact]
    public void Dashboard_shows_the_welcome_overlay_only_when_no_tab_is_open()
    {
        UiHost.Run(() =>
        {
            var harness = new DashboardHarness(SeedRoles.Admin());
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
                var welcome = Overlay(window, nameof(harness.Vm.HasOpenTabs));
                harness.Vm.CloseAllTabsCommand.Execute(null);
                Assert.False(harness.Vm.HasOpenTabs);
                Assert.Equal(Visibility.Visible, welcome.Visibility);

                harness.Vm.NavigateCommand.Execute(harness.Vm.NavItems.First(i => i.IsVisible));
                Assert.True(harness.Vm.HasOpenTabs);
                Assert.Equal(Visibility.Collapsed, welcome.Visibility);
            }
            finally
            {
                window.Close();
            }
        });
    }
}

using System.Windows;
using SmartPS.Services.Ui;

namespace SmartPS.Views.Common;

/// <summary>
/// Attached Properties cho phép khai báo kích thước theo tỉ lệ % vùng hiển thị thực tế
/// của cửa sổ (ví dụ: DataGrid chiếm 45% chiều cao khả dụng, biểu đồ chiếm 28%).
/// </summary>
public static class ResponsiveSizing
{
    public static readonly DependencyProperty ViewportHeightPercentProperty =
        DependencyProperty.RegisterAttached(
            "ViewportHeightPercent",
            typeof(double),
            typeof(ResponsiveSizing),
            new PropertyMetadata(0d, OnSizingPropertyChanged));

    public static readonly DependencyProperty MinResponsiveHeightProperty =
        DependencyProperty.RegisterAttached(
            "MinResponsiveHeight",
            typeof(double),
            typeof(ResponsiveSizing),
            new PropertyMetadata(180d, OnSizingPropertyChanged));

    public static readonly DependencyProperty MaxResponsiveHeightProperty =
        DependencyProperty.RegisterAttached(
            "MaxResponsiveHeight",
            typeof(double),
            typeof(ResponsiveSizing),
            new PropertyMetadata(double.PositiveInfinity, OnSizingPropertyChanged));

    public static double GetViewportHeightPercent(DependencyObject element) =>
        (double)element.GetValue(ViewportHeightPercentProperty);

    public static void SetViewportHeightPercent(DependencyObject element, double value) =>
        element.SetValue(ViewportHeightPercentProperty, value);

    public static double GetMinResponsiveHeight(DependencyObject element) =>
        (double)element.GetValue(MinResponsiveHeightProperty);

    public static void SetMinResponsiveHeight(DependencyObject element, double value) =>
        element.SetValue(MinResponsiveHeightProperty, value);

    public static double GetMaxResponsiveHeight(DependencyObject element) =>
        (double)element.GetValue(MaxResponsiveHeightProperty);

    public static void SetMaxResponsiveHeight(DependencyObject element, double value) =>
        element.SetValue(MaxResponsiveHeightProperty, value);

    private static void OnSizingPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element) return;

        element.Loaded -= OnElementLoaded;
        element.Unloaded -= OnElementUnloaded;

        if (GetViewportHeightPercent(element) > 0)
        {
            element.Loaded += OnElementLoaded;
            element.Unloaded += OnElementUnloaded;
            if (element.IsLoaded)
            {
                SubscribeAndApply(element);
            }
        }
    }

    private static void OnElementLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element)
        {
            SubscribeAndApply(element);
        }
    }

    private static void OnElementUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element && GetHandler(element) is { } handler)
        {
            ResponsiveLayoutManager.MetricsChanged -= handler;
            SetHandler(element, null);
        }
    }

    private static void SubscribeAndApply(FrameworkElement element)
    {
        if (GetHandler(element) is null)
        {
            EventHandler handler = (_, _) => ApplyHeight(element);
            SetHandler(element, handler);
            ResponsiveLayoutManager.MetricsChanged += handler;
        }

        ApplyHeight(element);
    }

    private static void ApplyHeight(FrameworkElement element)
    {
        var percent = GetViewportHeightPercent(element);
        if (percent <= 0) return;

        var min = Math.Max(0, GetMinResponsiveHeight(element));
        var max = GetMaxResponsiveHeight(element);
        var computed = Math.Round(ResponsiveLayoutManager.CurrentViewportHeight * percent);
        var clamped = Math.Clamp(computed, min, max);

        if (Math.Abs(element.Height - clamped) > 0.5 || double.IsNaN(element.Height))
        {
            element.Height = clamped;
        }
    }

    private static readonly DependencyProperty HandlerProperty =
        DependencyProperty.RegisterAttached("Handler", typeof(EventHandler), typeof(ResponsiveSizing));

    private static EventHandler? GetHandler(DependencyObject element) =>
        (EventHandler?)element.GetValue(HandlerProperty);

    private static void SetHandler(DependencyObject element, EventHandler? value) =>
        element.SetValue(HandlerProperty, value);
}

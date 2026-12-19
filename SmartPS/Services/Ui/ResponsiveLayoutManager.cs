using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace SmartPS.Services.Ui;

/// <summary>
/// Đo kích thước màn hình làm việc (WorkArea + DPI PerMonitorV2) và kích thước vùng nội dung
/// của cửa sổ chính để tính toán các thông số hiển thị (DataGrid, cỡ chữ, chiều cao biểu đồ,
/// khoảng đệm) theo tỉ lệ % thích ứng với mọi độ phân giải (từ 960×600 đến 2K/4K).
/// </summary>
public sealed class ResponsiveLayoutManager
{
    private const double ReferenceViewportWidth = 1440.0;
    private const double ReferenceViewportHeight = 820.0;
    private const double EstimatedShellChromeHeight = 138.0;

    private readonly Window _window;
    private readonly DispatcherTimer _debounceTimer;

    public static double CurrentViewportWidth { get; private set; } = 1280.0;
    public static double CurrentViewportHeight { get; private set; } = 660.0;
    public static double CurrentScale { get; private set; } = 1.0;

    public static event EventHandler? MetricsChanged;

    private ResponsiveLayoutManager(Window window)
    {
        _window = window;
        _debounceTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(60)
        };
        _debounceTimer.Tick += (_, _) =>
        {
            _debounceTimer.Stop();
            ApplyMetrics();
        };

        _window.Loaded += OnWindowLoaded;
        _window.SizeChanged += OnWindowSizeChanged;
        _window.DpiChanged += OnWindowDpiChanged;
        _window.StateChanged += OnWindowStateChanged;
        _window.Closed += OnWindowClosed;
    }

    public static ResponsiveLayoutManager Attach(Window window) => new(window);

    /// <summary>
    /// Lấy vùng làm việc (WorkArea) theo đơn vị DIP của đúng màn hình đang chứa cửa sổ.
    /// </summary>
    public static Rect GetMonitorWorkAreaDip(Window window)
    {
        var fallback = SystemParameters.WorkArea;
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return fallback;

            var hMonitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
            if (hMonitor == IntPtr.Zero) return fallback;

            var info = new MonitorInfo { cbSize = Marshal.SizeOf<MonitorInfo>() };
            if (!GetMonitorInfo(hMonitor, ref info)) return fallback;

            var dpi = VisualTreeHelper.GetDpi(window);
            var scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
            var scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

            return new Rect(
                info.rcWork.Left / scaleX,
                info.rcWork.Top / scaleY,
                (info.rcWork.Right - info.rcWork.Left) / scaleX,
                (info.rcWork.Bottom - info.rcWork.Top) / scaleY);
        }
        catch
        {
            return fallback;
        }
    }

    /// <summary>
    /// Kẹp kích thước và vị trí cửa sổ vào trong vùng làm việc khả dụng của màn hình.
    /// </summary>
    public static Rect ClampToWorkArea(Rect bounds, Rect workArea, double minWidth, double minHeight)
    {
        var maxW = Math.Max(minWidth, workArea.Width);
        var maxH = Math.Max(minHeight, workArea.Height);

        var width = Math.Clamp(bounds.Width, minWidth, maxW);
        var height = Math.Clamp(bounds.Height, minHeight, maxH);

        var left = Math.Clamp(bounds.Left, workArea.Left, Math.Max(workArea.Left, workArea.Right - width));
        var top = Math.Clamp(bounds.Top, workArea.Top, Math.Max(workArea.Top, workArea.Bottom - height));

        return new Rect(left, top, width, height);
    }

    private void OnWindowLoaded(object sender, RoutedEventArgs e) => ApplyMetrics();

    private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e)
    {
        _debounceTimer.Stop();
        _debounceTimer.Start();
    }

    private void OnWindowDpiChanged(object sender, DpiChangedEventArgs e) => ApplyMetrics();

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        _debounceTimer.Stop();
        _debounceTimer.Start();
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _debounceTimer.Stop();
        _window.Loaded -= OnWindowLoaded;
        _window.SizeChanged -= OnWindowSizeChanged;
        _window.DpiChanged -= OnWindowDpiChanged;
        _window.StateChanged -= OnWindowStateChanged;
        _window.Closed -= OnWindowClosed;
    }

    private void ApplyMetrics()
    {
        if (Application.Current is null) return;

        var workArea = GetMonitorWorkAreaDip(_window);
        var winWidth = _window.ActualWidth > 0 ? _window.ActualWidth : Math.Min(_window.Width, workArea.Width);
        var winHeight = _window.ActualHeight > 0 ? _window.ActualHeight : Math.Min(_window.Height, workArea.Height);

        if (double.IsNaN(winWidth) || winWidth <= 0) winWidth = workArea.Width;
        if (double.IsNaN(winHeight) || winHeight <= 0) winHeight = workArea.Height;

        var viewportWidth = Math.Max(640.0, winWidth);
        var viewportHeight = Math.Max(420.0, winHeight - EstimatedShellChromeHeight);

        var widthRatio = Math.Clamp(viewportWidth / ReferenceViewportWidth, 0.78, 1.15);
        var heightRatio = Math.Clamp(viewportHeight / ReferenceViewportHeight, 0.78, 1.15);
        var scale = Math.Min(widthRatio, heightRatio);

        CurrentViewportWidth = viewportWidth;
        CurrentViewportHeight = viewportHeight;
        CurrentScale = scale;

        var res = Application.Current.Resources;

        // 1. Cỡ chữ tính theo tỉ lệ % màn hình (có biên chặn trên/dưới để luôn dễ đọc)
        res["UiFontXs"] = RoundHalf(Math.Clamp(11.0 * scale, 10.0, 12.0));
        res["UiFontSm"] = RoundHalf(Math.Clamp(12.0 * scale, 10.5, 13.0));
        res["UiFontBody"] = RoundHalf(Math.Clamp(12.5 * scale, 11.0, 14.0));
        res["UiFontSubhead"] = RoundHalf(Math.Clamp(14.0 * scale, 12.5, 16.0));
        res["UiFontTitle"] = RoundHalf(Math.Clamp(20.0 * scale, 16.5, 23.0));
        res["UiFontKpiLabel"] = RoundHalf(Math.Clamp(viewportWidth * 0.0088, 10.5, 12.5));
        res["UiFontKpiValue"] = RoundHalf(Math.Clamp(viewportWidth * 0.0185, 18.0, 27.0));
        res["UiFontKpiSub"] = RoundHalf(Math.Clamp(viewportWidth * 0.0085, 10.5, 12.0));

        // 2. Kích thước DataGrid theo % chiều cao & độ rộng vùng hiển thị
        var rowHeight = Math.Round(Math.Clamp(viewportHeight * 0.052, 32.0, 42.0));
        var headerHeight = Math.Round(Math.Clamp(viewportHeight * 0.048, 32.0, 38.0));
        var gridMinHeight = Math.Round(Math.Clamp(viewportHeight * 0.38, 220.0, 380.0));
        var gridMaxHeight = Math.Round(Math.Clamp(viewportHeight * 0.56, 280.0, 620.0));
        var cellHorizPad = viewportWidth < 1080 ? 8.0 : viewportWidth < 1360 ? 11.0 : 14.0;

        res["UiGridRowHeight"] = rowHeight;
        res["UiGridHeaderHeight"] = headerHeight;
        res["UiGridMinHeight"] = gridMinHeight;
        res["UiGridMaxHeight"] = gridMaxHeight;
        res["UiGridCellPadding"] = new Thickness(cellHorizPad, 0, cellHorizPad, 0);

        // 3. Chiều cao biểu đồ & khoảng đệm trang/thẻ
        res["UiChartHeight"] = Math.Round(Math.Clamp(viewportHeight * 0.28, 165.0, 240.0));
        // RowDefinition.Height cần GridLength; gán double sẽ ném XamlParseException khi tải màn Tổng quan
        res["UiCompactChartHeight"] = new GridLength(Math.Round(Math.Clamp(viewportHeight * 0.24, 150.0, 210.0)));

        var pagePadX = viewportWidth < 1080 ? 14.0 : viewportWidth < 1360 ? 20.0 : 28.0;
        var pagePadY = viewportHeight < 520 ? 12.0 : viewportHeight < 680 ? 16.0 : 22.0;
        res["UiPageMargin"] = new Thickness(pagePadX, pagePadY, pagePadX, pagePadY);

        var cardPadX = viewportWidth < 1080 ? 12.0 : 16.0;
        var cardPadY = viewportHeight < 520 ? 10.0 : 14.0;
        res["UiCardPadding"] = new Thickness(cardPadX, cardPadY, cardPadX, cardPadY);

        MetricsChanged?.Invoke(this, EventArgs.Empty);
    }

    private static double RoundHalf(double value) => Math.Round(value * 2.0, MidpointRounding.AwayFromZero) / 2.0;

    private const uint MonitorDefaultToNearest = 2;

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfo lpmi);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MonitorInfo
    {
        public int cbSize;
        public NativeRect rcMonitor;
        public NativeRect rcWork;
        public uint dwFlags;
    }
}

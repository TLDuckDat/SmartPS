using System.IO;
using System.Text.Json;
using LiveChartsCore.SkiaSharpView;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SmartPS.Data;
using SmartPS.Services.Auth;
using SmartPS.Services.Authorization;
using SmartPS.Services.Customers;
using SmartPS.Services.Dialog;
using SmartPS.Services.Localization;
using SmartPS.Services.Logging;
using SmartPS.Services.ParkingZones;
using SmartPS.Services.Payment;
using SmartPS.Services.Payment.Mock;
using SmartPS.Services.Payment.PayOS;
using SmartPS.Services.Payment.Webhook;
using SmartPS.Services.Shifts;
using SmartPS.ViewModels;
using SmartPS.ViewModels.Auth;
using SmartPS.ViewModels.Dashboard;
using SmartPS.Views.Auth;
using SmartPS.Views.Dashboard;

namespace SmartPS;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    public static IServiceProvider ServiceProvider { get; private set; } = null!;

    private static ImageSource? _cachedWindowIcon;

    private static ImageSource? GetOrCreateWindowIcon()
    {
        if (_cachedWindowIcon != null)
            return _cachedWindowIcon;

        try
        {
            if (Current?.TryFindResource("Illust_BrandLogo") is DrawingImage drawingImage && drawingImage.Drawing != null)
            {
                const int size = 64;
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen())
                {
                    dc.DrawImage(drawingImage, new Rect(0, 0, size, size));
                }
                var rtb = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(visual);
                rtb.Freeze();
                var frame = BitmapFrame.Create(rtb);
                frame.Freeze();
                _cachedWindowIcon = frame;
            }
        }
        catch
        {
            // Ignore icon rendering errors in headless test environments
        }

        return _cachedWindowIcon;
    }

    private static bool _globalFontApplied;

    /// <summary>
    /// Đặt Be Vietnam Pro làm font mặc định cho mọi cửa sổ, menu xổ xuống, chú thích và hộp chọn.
    /// Style ngầm định TargetType=Window trong App.xaml không áp dụng cho lớp con (LoginView, DashboardView...)
    /// nên trước đây một số chỗ hiện Be Vietnam Pro, chỗ khác lại hiện Segoe UI, nhìn lệch nhau.
    /// </summary>
    private void ApplyGlobalFont()
    {
        if (_globalFontApplied || TryFindResource("AppFontFamily") is not FontFamily font)
            return;

        _globalFontApplied = true;
        var options = FrameworkPropertyMetadataOptions.Inherits
            | FrameworkPropertyMetadataOptions.AffectsMeasure
            | FrameworkPropertyMetadataOptions.AffectsRender;

        foreach (var type in new[]
                 {
                     typeof(Window), typeof(System.Windows.Controls.ToolTip), typeof(System.Windows.Controls.ContextMenu),
                     typeof(System.Windows.Controls.Primitives.Popup)
                 })
        {
            try
            {
                if (type == typeof(System.Windows.Controls.Primitives.Popup))
                {
                    System.Windows.Documents.TextElement.FontFamilyProperty.OverrideMetadata(type, new FrameworkPropertyMetadata(font, options));
                }
                else
                {
                    System.Windows.Controls.Control.FontFamilyProperty.OverrideMetadata(type, new FrameworkPropertyMetadata(font, options));
                }
            }
            catch (ArgumentException)
            {
                // Kiểu đã có metadata riêng: bỏ qua, các kiểu còn lại vẫn được áp dụng
            }
        }
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Nạp ngôn ngữ đã chọn trước tiên để cả lỗi khởi động cũng hiện đúng ngôn ngữ
        var preferences = new SmartPS.Services.Preferences.UserPreferencesStore();
        var localization = new LocalizationService(preferences);

        // Lệnh cài đặt một lần (vd --import-keys): chạy xong thì thoát, không mở giao diện chính
        if (DesktopCommands.TryRun(e.Args))
        {
            Shutdown();
            return;
        }

        // Xử lý lỗi toàn cục: lỗi không được bắt ở đâu khác được ghi log và không làm ứng dụng văng
        DispatcherUnhandledException += (_, args) =>
        {
            SmartPS.Services.Logging.ErrorLog.Error("UI", args.Exception);
            args.Handled = true;
            try
            {
                MessageBox.Show(
                    AppText.Get("Msg_App_Unexpected"),
                    "SmartPS",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            catch
            {
                // Không có cửa sổ để hiển thị thông báo (ví dụ đang tắt) thì chỉ giữ việc ghi log
            }
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            SmartPS.Services.Logging.ErrorLog.Error(
                "Domain",
                args.ExceptionObject as Exception,
                args.ExceptionObject?.ToString());
        };
        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            SmartPS.Services.Logging.ErrorLog.Error("Task", args.Exception);
            args.SetObserved();
        };

        EventManager.RegisterClassHandler(
            typeof(Window),
            FrameworkElement.LoadedEvent,
            new RoutedEventHandler((sender, _) =>
            {
                if (sender is Window w && w.Icon == null)
                {
                    w.Icon = GetOrCreateWindowIcon();
                }
            }));

        // Biểu đồ LiveCharts2: Skia + giao diện sáng; Segoe UI để hiển thị đúng tiếng Việt/Nhật
        LiveChartsCore.LiveCharts.Configure(config => config
            .AddSkiaSharp()
            .AddDefaultMappers()
            .AddLightTheme()
            .HasTextSettings(new TextSettings
            {
                DefaultTypeface = SkiaSharp.SKTypeface.FromFamilyName("Segoe UI")
            }));

        // 1. Khởi tạo cấu hình ứng dụng từ appsettings.json & appsettings.local.json (bắt lỗi cú pháp JSON rõ tệp & dòng)
        IConfiguration configuration;
        try
        {
            ValidateJsonConfigFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"));
            ValidateJsonConfigFile(Path.Combine(AppContext.BaseDirectory, "appsettings.local.json"));

            configuration = new ConfigurationBuilder()
                .SetBasePath(AppContext.BaseDirectory)
                .AddJsonFile("appsettings.json", optional: true, reloadOnChange: true)
                .AddJsonFile("appsettings.local.json", optional: true, reloadOnChange: true)
                .AddEnvironmentVariables("SMARTPS_")
                .Build();
        }
        catch (Exception ex)
        {
            ErrorLog.Error("Startup.Config", ex);
            MessageBox.Show(
                AppText.Get("Msg_App_ConfigError", ex.Message),
                AppText.Get("Str_App_ConfigErrorTitle"),
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        SmartPS.Services.Common.AppMode.Load(configuration);
        ApplyGlobalFont();

        // 2. Cấu hình Service Collection (Dependency Injection)
        var services = new ServiceCollection();

        services.AddSingleton<IConfiguration>(configuration);

        // Lõi nghiệp vụ dùng chung với cổng web; desktop có một người dùng mỗi tiến trình nên dùng Singleton
        services.AddSmartPsCore(configuration, ServiceLifetime.Singleton);

        // Phần riêng của desktop
        services.AddSingleton<ICurrentUserContext, CurrentUserContext>();
        services.AddSingleton<ICredentialStore, CredentialStore>();
        services.AddSingleton<IDialogService, DialogService>();
        services.AddSingleton<SmartPS.Services.Dialog.IFileDialogService, SmartPS.Services.Dialog.FileDialogService>();
        services.AddSingleton<SmartPS.Services.Preferences.IUserPreferencesStore>(preferences);
        services.AddSingleton(localization);
        services.AddSingleton<ILocalizationService>(localization);
        services.AddHttpClient(SmartPS.Services.Currency.ExchangeRateClient.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(10));
        services.AddSingleton(sp => new SmartPS.Services.Currency.ExchangeRateService(sp.GetRequiredService<System.Net.Http.IHttpClientFactory>(), localization));
        services.AddSingleton<SmartPS.Services.Audio.IAudioAlertService, SmartPS.Services.Audio.SystemAudioAlertService>();
        services.AddSingleton<SmartPS.Services.OcrLisencePlate.IOcrLicensePlateService, SmartPS.Services.OcrLisencePlate.LicensePlateOcrService>();
        services.AddSingleton<SmartPS.Services.OcrLisencePlate.IOcrFeedbackService, SmartPS.Services.OcrLisencePlate.OcrFeedbackService>();
        services.AddSingleton<SmartPS.Services.GateControl.ICameraWatcherService, SmartPS.Services.GateControl.CameraWatcherService>();
        services.AddSingleton<PaymentWebhookServer>();

        // Đăng ký ViewModels
        services.AddTransient<LoginViewModel>();
        services.AddTransient<DashboardViewModel>();
        services.AddTransient<SmartPS.ViewModels.Overview.OverviewViewModel>();
        services.AddTransient<SmartPS.Services.GateControl.ExitSecurity>();
        services.AddTransient<SmartPS.ViewModels.GateControl.GateControlViewModel>();
        services.AddTransient<SmartPS.ViewModels.ParkingMap.ParkingMapViewModel>();
        services.AddTransient<SmartPS.ViewModels.Customers.CustomersViewModel>();
        services.AddTransient<SmartPS.ViewModels.Reports.ReportsViewModel>();
        services.AddTransient<SmartPS.ViewModels.Incidents.IncidentsViewModel>();
        services.AddTransient<SmartPS.ViewModels.Transactions.TransactionsViewModel>();
        services.AddTransient<SmartPS.ViewModels.Shifts.ShiftsViewModel>();
        services.AddTransient<SmartPS.ViewModels.UserManagement.UserManagementViewModel>();
        services.AddTransient<SmartPS.ViewModels.Pricing.PricingViewModel>();
        services.AddTransient<SmartPS.ViewModels.Settings.SettingsViewModel>();
        services.AddTransient<SmartPS.ViewModels.RolePermissions.RolePermissionsViewModel>();
        services.AddTransient<SmartPS.ViewModels.Audit.AuditLogViewModel>();

        // Đăng ký Views
        services.AddTransient<LoginView>();
        services.AddTransient<DashboardView>();

        ServiceProvider = services.BuildServiceProvider();

        // Gắn bộ định tuyến lỗi toàn cục cho AsyncRelayCommand: lỗi nghiệp vụ hiện đúng thông điệp, lỗi bất ngờ ghi log & báo thân thiện
        AsyncRelayCommand.GlobalExceptionHandler = ex =>
        {
            try
            {
                var dialog = ServiceProvider?.GetService<IDialogService>();
                if (ex is UnauthorizedAccessException or InvalidOperationException or ArgumentException or KeyNotFoundException)
                {
                    if (dialog is not null)
                        dialog.ShowWarning(ex.Message);
                    else
                        MessageBox.Show(ex.Message, "SmartPS", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                var msg = DbConnectionHelper.IsConnectionException(ex)
                    ? AppText.Get("Msg_App_DbUnreachable")
                    : AppText.Get("Msg_App_UnexpectedDetail", ex.Message);

                if (dialog is not null)
                    dialog.ShowError(msg);
                else
                    MessageBox.Show(msg, "SmartPS", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch
            {
                // Bỏ qua nếu không thể hiển thị hộp thoại khi ứng dụng đang đóng
            }
        };

        // 3. Tự động kiểm tra, tạo Database SQL Server (Code First) và nạp dữ liệu mặc định (có hộp thoại Thử lại rõ ràng khi lỗi)
        var (dbConnected, shouldExit) = await InitializeDatabaseWithRetryAsync();
        if (shouldExit)
        {
            Shutdown(1);
            return;
        }

        // 4. Khởi động Webhook HTTP Server nền cho cổng thanh toán
        try
        {
            var webhookServer = ServiceProvider.GetRequiredService<PaymentWebhookServer>();
            _ = webhookServer.StartAsync();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[SmartPS Webhook Server Warning]: {ex.Message}");
        }

        // 5. Bật bộ đọc biển số chạy nền để ảnh đầu tiên tại cổng không phải chờ nạp mô hình
        var ocrEngine = ServiceProvider.GetRequiredService<SmartPS.Services.OcrLisencePlate.IOcrLicensePlateService>();
        _ = Task.Run(() => ocrEngine.EnsureEngineStartedAsync());

        // 6. Tỷ giá để đổi đơn vị tiền theo ngôn ngữ
        ServiceProvider.GetRequiredService<SmartPS.Services.Currency.ExchangeRateService>().Start();

        // Trang mã lấy xe để demo: chỉ chạy khi cấu hình DemoCodes:Folder
        SmartPS.Services.GateControl.DemoCodes.Folder = configuration["DemoCodes:Folder"];
        var demoCodesFactory = ServiceProvider.GetRequiredService<IDbContextFactory<SmartPsDbContext>>();
        _ = Task.Run(() => SmartPS.Services.GateControl.DemoCodes.RunAsync(demoCodesFactory, CancellationToken.None));

        // 7. Khởi tạo và hiển thị màn hình Đăng nhập
        var loginView = ServiceProvider.GetRequiredService<LoginView>();
        loginView.ViewModel.SetInitialDbStatus(dbConnected);
        loginView.Show();
    }

    private static void ValidateJsonConfigFile(string filePath)
    {
        if (!File.Exists(filePath)) return;

        var content = File.ReadAllText(filePath);
        try
        {
            using var _ = JsonDocument.Parse(content, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            });
        }
        catch (JsonException ex)
        {
            var fileName = Path.GetFileName(filePath);
            var line = ex.LineNumber.HasValue ? ex.LineNumber.Value + 1 : 0;
            var pos = ex.BytePositionInLine.HasValue ? ex.BytePositionInLine.Value + 1 : 0;
            var location = line > 0 ? AppText.Get("Str_App_JsonLocation", line, pos) : AppText.Get("Str_App_JsonLocationUnknown");
            throw new FormatException(AppText.Get("Msg_App_JsonInvalid", fileName, location, ex.Message), ex);
        }
    }

    private static async Task<(bool Connected, bool ShouldExit)> InitializeDatabaseWithRetryAsync()
    {
        while (true)
        {
            try
            {
                var dbContextFactory = ServiceProvider.GetRequiredService<IDbContextFactory<SmartPsDbContext>>();
                using var connectCts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                await using var dbContext = await dbContextFactory.CreateDbContextAsync(connectCts.Token);

                var databaseCreator = dbContext.GetService<IRelationalDatabaseCreator>();
                if (!await databaseCreator.ExistsAsync(connectCts.Token))
                {
                    System.Diagnostics.Debug.WriteLine("[SmartPS SQL Server Auto-DB]: Chưa có database, sẽ tạo mới khi áp dụng migration.");
                }

                using var initializeCts = new CancellationTokenSource(TimeSpan.FromSeconds(120));
                await DbInitializer.InitializeAsync(dbContext, initializeCts.Token);
                await SmartPS.Services.Security.IdentityCardMigration.EncryptLegacyAsync(
                    dbContext,
                    ServiceProvider.GetRequiredService<SmartPS.Services.Security.IdentityCardProtector>(),
                    initializeCts.Token);
                return (true, false);
            }
            catch (Exception ex)
            {
                ErrorLog.Error("Startup.Database", ex);
                var choice = MessageBox.Show(
                    AppText.Get("Msg_App_DbStartError", ex.Message, ErrorLog.LogDirectory),
                    AppText.Get("Str_App_DbErrorTitle"),
                    MessageBoxButton.YesNoCancel,
                    MessageBoxImage.Warning);

                if (choice == MessageBoxResult.Yes) continue;
                if (choice == MessageBoxResult.Cancel) return (false, true);
                return (false, false);
            }
        }
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        try
        {
            var webhookServer = ServiceProvider?.GetService<PaymentWebhookServer>();
            if (webhookServer != null)
            {
                await webhookServer.StopAsync();
            }
        }
        catch { }

        try
        {
            var ocrService = ServiceProvider?.GetService<SmartPS.Services.OcrLisencePlate.IOcrLicensePlateService>();
            if (ocrService != null)
            {
                await ocrService.StopEngineAsync();
            }
        }
        catch { }

        if (ServiceProvider is IDisposable disposable)
        {
            disposable.Dispose();
        }

        base.OnExit(e);
    }
}

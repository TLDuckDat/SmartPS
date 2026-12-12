using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SmartPS.Data;
using SmartPS.Services.Audit;
using SmartPS.Services.Auth;
using SmartPS.Services.Authorization;
using SmartPS.Services.Customers;
using SmartPS.Services.GateControl;
using SmartPS.Services.Incidents;
using SmartPS.Services.ParkingZones;
using SmartPS.Services.Payment;
using SmartPS.Services.Payment.Mock;
using SmartPS.Services.Payment.PayOS;
using SmartPS.Services.Pricing;
using SmartPS.Services.Reports;
using SmartPS.Services.Security;
using SmartPS.Services.RolePermissions;
using SmartPS.Services.Settings;
using SmartPS.Services.Shifts;
using SmartPS.Services.Storage;

namespace SmartPS;

/// <summary>
/// Đăng ký lõi nghiệp vụ dùng chung cho mọi host (desktop WPF, cổng web).
/// Host tự đăng ký phần riêng của mình: <see cref="ICurrentUserContext"/>, <c>ILocalizationService</c>, dialog, OCR...
/// </summary>
public static class SmartPsCoreServiceCollectionExtensions
{
    /// <param name="services">Service collection của host.</param>
    /// <param name="configuration">Cấu hình đã nạp (ConnectionStrings, PayOS...).</param>
    /// <param name="userBoundLifetime">
    /// Vòng đời của các service phụ thuộc người đang thao tác (guard, audit, nghiệp vụ có kiểm quyền):
    /// desktop dùng <see cref="ServiceLifetime.Singleton"/> (một người dùng mỗi tiến trình),
    /// web dùng <see cref="ServiceLifetime.Scoped"/> (mỗi request một người dùng).
    /// </param>
    public static IServiceCollection AddSmartPsCore(
        this IServiceCollection services,
        IConfiguration configuration,
        ServiceLifetime userBoundLifetime)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        AddPersistence(services, configuration);
        AddStatelessServices(services, configuration);
        AddPaymentGateway(services, configuration);
        AddUserBoundServices(services, userBoundLifetime);

        return services;
    }

    private static void AddPersistence(IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? DbConnectionHelper.DefaultConnectionString;

        // Chuỗi kết nối cho code ADO.NET thuần (không qua EF Core)
        services.AddSingleton(new DatabaseConnectionInfo(connectionString));
        services.AddDbContextFactory<SmartPsDbContext>(options => options.UseSqlServer(connectionString));
    }

    /// <summary>Không giữ trạng thái người dùng: dùng chung một instance cho mọi host.</summary>
    private static void AddStatelessServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<IImageStorageService, ImageStorageService>();
        services.AddSingleton<IPricingEngine, PricingEngine>();
        services.AddSingleton<IParkingFeeCalculator, StandardParkingFeeCalculator>();
        services.AddSingleton<IParkingFeeEstimator, ParkingFeeEstimator>();
        services.AddSingleton<IPlateOwnershipReader, PlateOwnershipReader>();
        services.AddSingleton<IExpiringTicketsExportService, ExpiringTicketsExportService>();
        // Đọc cấu hình host truyền vào AddSmartPsCore – không bắt container phải có IConfiguration
        services.AddSingleton<IIdentityCardKeyStore>(_ => new FileIdentityCardKeyStore(configuration));
        services.AddSingleton<IdentityCardProtector>();
    }

    /// <summary>
    /// Phụ thuộc trực tiếp hoặc gián tiếp vào <see cref="ICurrentUserContext"/> (qua guard/audit),
    /// nên vòng đời phải khớp với vòng đời của ngữ cảnh người dùng của host.
    /// </summary>
    private static void AddUserBoundServices(IServiceCollection services, ServiceLifetime lifetime)
    {
        void Add<TService, TImplementation>()
            where TService : class
            where TImplementation : class, TService
            => services.Add(new ServiceDescriptor(typeof(TService), typeof(TImplementation), lifetime));

        Add<IAuditService, AuditService>();
        Add<IPermissionService, PermissionService>();
        Add<IAuthorizationGuard, AuthorizationGuard>();
        Add<IAuthService, AuthService>();
        Add<IRolePermissionService, RolePermissionService>();
        Add<IAuditQueryService, AuditQueryService>();
        Add<IAuditIntegrityVerifier, AuditIntegrityVerifier>();
        Add<IPricingService, PricingService>();
        Add<IGateControlService, GateControlService>();
        Add<IPaymentService, PaymentService>();
        Add<IShiftService, ShiftService>();
        Add<IReportService, ReportService>();
        Add<IReportExportService, ReportExportService>();
        Add<IParkingZoneService, ParkingZoneService>();
        Add<IVehiclesService, VehiclesService>();
        Add<ITicketsService, TicketsService>();
        Add<ICustomersService, CustomersService>();
        Add<ICustomerImportService, CustomerImportService>();
        Add<IIncidentService, IncidentService>();
        Add<ISystemSettingsService, SystemSettingsService>();
        Add<IDatabaseBackupService, DatabaseBackupService>();
    }

    /// <summary>
    /// PayOS thật hoặc Mock theo <c>PayOS:UseMock</c>; khi không khai báo thì dùng Mock nếu thiếu khoá.
    /// Cổng thanh toán luôn là Singleton (Mock giữ danh sách đơn đã thanh toán trong bộ nhớ).
    /// </summary>
    private static void AddPaymentGateway(IServiceCollection services, IConfiguration configuration)
    {
        var payOs = configuration.GetSection("PayOS");
        services.Configure<PayOSPaymentGatewayOptions>(payOs);

        var timeoutSeconds = int.TryParse(payOs["TimeoutSeconds"], out var t) && t > 0 ? t : 15;
        services.AddHttpClient("PayOS", client => client.Timeout = TimeSpan.FromSeconds(timeoutSeconds));

        if (UsePaymentMock(payOs))
        {
            services.AddSingleton<IPaymentGateway, MockPaymentGateway>();
        }
        else
        {
            services.AddSingleton<IPaymentGateway, PayOSPaymentGateway>();
        }
    }

    internal static bool UsePaymentMock(IConfiguration payOs)
    {
        var hasKeys = !string.IsNullOrWhiteSpace(payOs["ClientId"])
                      && !string.IsNullOrWhiteSpace(payOs["ApiKey"])
                      && !string.IsNullOrWhiteSpace(payOs["ChecksumKey"]);

        return bool.TryParse(payOs["UseMock"], out var useMock) ? useMock : !hasKeys;
    }
}

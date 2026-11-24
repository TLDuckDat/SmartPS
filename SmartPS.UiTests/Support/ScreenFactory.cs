using SmartPS.Services.Audit;
using SmartPS.Services.Auth;
using SmartPS.Services.Authorization;
using SmartPS.Services.Customers;
using SmartPS.Services.Dialog;
using SmartPS.Services.GateControl;
using SmartPS.Services.Incidents;
using SmartPS.Services.Localization;
using SmartPS.Services.OcrLisencePlate;
using SmartPS.Services.ParkingZones;
using SmartPS.Services.Payment;
using SmartPS.Services.Payment.Webhook;
using SmartPS.Services.Pricing;
using SmartPS.Services.Reports;
using SmartPS.Services.RolePermissions;
using SmartPS.Services.Settings;
using SmartPS.Services.Shifts;
using SmartPS.Models.Auth;
using SmartPS.ViewModels.Audit;
using SmartPS.ViewModels.Customers;
using SmartPS.ViewModels.GateControl;
using SmartPS.ViewModels.Incidents;
using SmartPS.ViewModels.ParkingMap;
using SmartPS.ViewModels.Pricing;
using SmartPS.ViewModels.Reports;
using SmartPS.ViewModels.RolePermissions;
using SmartPS.ViewModels.Settings;
using SmartPS.ViewModels.Shifts;
using SmartPS.ViewModels.Transactions;
using SmartPS.ViewModels.UserManagement;

namespace SmartPS.UiTests.Support;

/// <summary>Dựng ViewModel thật của từng màn hình với PermissionService thật và dịch vụ nghiệp vụ giả.</summary>
internal sealed class ScreenFactory
{
    public CurrentUserContext Context { get; } = new();
    public IPermissionService Permissions { get; }
    public IAuthService Auth { get; }
    public IDialogService Dialogs { get; } = new FakeDialogService();
    public ILocalizationService Localization { get; } = new FakeLocalizationService();

    public ScreenFactory(User? user)
    {
        Context.SetUser(user);
        Permissions = new PermissionService(Context);
        Auth = new FakeAuthService(Context);
    }

    public CustomersViewModel Customers() => new(Stub.Of<ICustomersService>(), Stub.Of<ITicketsService>(), Stub.Of<IVehiclesService>(),
        Dialogs, Permissions, Stub.Of<ICustomerImportService>());

    public PricingViewModel Pricing() => new(Stub.Of<IPricingService>(), Dialogs, Permissions);

    public IncidentsViewModel Incidents() => new(Stub.Of<IIncidentService>(), Permissions, Dialogs);

    public SettingsViewModel Settings() => new(Stub.Of<ISystemSettingsService>(), Stub.Of<IOcrLicensePlateService>(), Stub.Of<IPaymentGateway>(),
        Stub.Uninitialized<PaymentWebhookServer>(), Dialogs, Permissions);

    public RolePermissionsViewModel Roles() => new(Stub.Of<IRolePermissionService>(), Permissions, Dialogs, Localization);

    public AuditLogViewModel Audit() => new(Stub.Of<IAuditQueryService>(), Stub.Of<IAuditIntegrityVerifier>(), Permissions, Dialogs, Localization);

    public UserManagementViewModel Users() => new(Auth, Dialogs, Localization, Permissions);

    public ShiftsViewModel Shifts() => new(Stub.Of<IShiftService>(), Auth, Permissions, Dialogs, Localization);

    public TransactionsViewModel Transactions() => new(Stub.Of<IGateControlService>(), Stub.Of<IPaymentService>(), Auth,
        Stub.Of<IShiftService>(), Permissions, Localization);

    public ParkingMapViewModel ParkingMap() => new(Stub.Of<IGateControlService>(), Stub.Of<IParkingZoneService>(), Permissions, Dialogs, Localization);

    public ReportsViewModel Reports() => new(Stub.Of<IReportService>(), Stub.Of<IReportExportService>(), Permissions, Dialogs,
        Stub.Of<IFileDialogService>(), Localization);

    public GateControlViewModel Gate() => new(Stub.Of<IOcrLicensePlateService>(), Stub.Of<IGateControlService>(), Stub.Of<ICameraWatcherService>(),
        Dialogs, Localization, Auth, Permissions, Stub.Of<SmartPS.Services.Audio.IAudioAlertService>());
}

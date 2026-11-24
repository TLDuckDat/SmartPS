using Microsoft.Extensions.DependencyInjection;
using SmartPS.Models.Auth;
using SmartPS.Services.Audit;
using SmartPS.Services.Auth;
using SmartPS.Services.Authorization;
using SmartPS.Services.Dialog;
using SmartPS.Services.Localization;
using SmartPS.ViewModels;
using SmartPS.ViewModels.Dashboard;

namespace SmartPS.UiTests.Support;

/// <summary>Dựng DashboardViewModel thật với các dịch vụ giả; mỗi phân hệ là một ViewModel rỗng.</summary>
internal sealed class DashboardHarness
{
    public CurrentUserContext Context { get; } = new();
    public FakeAuditService Audit { get; } = new();
    public FakeDialogService Dialogs { get; } = new();
    public DashboardViewModel Vm { get; }

    private sealed class StubTab(SmartPS.Models.Navigation.NavigationItemType type) : ViewModelBase
    {
        public SmartPS.Models.Navigation.NavigationItemType Type { get; } = type;
    }

    public DashboardHarness(User? user)
    {
        var services = new ServiceCollection();
        services.AddSingleton<ICurrentUserContext>(Context);
        services.AddSingleton<IPermissionService, PermissionService>();
        services.AddSingleton<IAuthService>(new FakeAuthService(Context));
        services.AddSingleton<IDialogService>(Dialogs);
        services.AddSingleton<ILocalizationService>(new FakeLocalizationService());
        services.AddSingleton<IAuditService>(Audit);
        var provider = services.BuildServiceProvider();

        // Dựng khi chưa có người dùng để gắn nhà máy ViewModel giả trước, rồi đăng nhập và áp quyền như sau khi đăng nhập thật
        Vm = ActivatorUtilities.CreateInstance<DashboardViewModel>(provider);
        Vm.ViewModelFactory = type => new StubTab(type);
        Context.SetUser(user);
        Vm.ApplyRolePermissions();
    }
}

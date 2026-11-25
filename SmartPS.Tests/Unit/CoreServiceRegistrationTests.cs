using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SmartPS.Services.Authorization;
using SmartPS.Services.Customers;
using SmartPS.Services.Localization;
using SmartPS.Services.Payment;
using SmartPS.Services.Payment.Mock;
using SmartPS.Services.Payment.PayOS;

namespace SmartPS.Tests.Unit;

/// <summary>
/// <see cref="SmartPsCoreServiceCollectionExtensions.AddSmartPsCore"/> phải dựng được cả cấu hình desktop (Singleton)
/// lẫn cấu hình web (Scoped) mà không có service Singleton nào giữ một service theo phạm vi request.
/// </summary>
public class CoreServiceRegistrationTests
{
    private static IConfiguration Config(params (string Key, string? Value)[] values)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value)))
            .Build();

    private static ServiceProvider Build(ServiceLifetime lifetime, IConfiguration? configuration = null)
    {
        IServiceCollection services = new ServiceCollection();
        services.AddSmartPsCore(configuration ?? Config(), lifetime);
        services.Add(new ServiceDescriptor(typeof(ICurrentUserContext), typeof(CurrentUserContext), lifetime));
        services.AddSingleton<ILocalizationService, FakeLocalizationService>();

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    [Theory]
    [InlineData(ServiceLifetime.Singleton)]
    [InlineData(ServiceLifetime.Scoped)]
    public void Core_services_resolve_for_both_hosts(ServiceLifetime lifetime)
    {
        using var provider = Build(lifetime);
        using var scope = provider.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetRequiredService<ITicketsService>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IAuthorizationGuard>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IPaymentService>());
    }

    [Fact]
    public void Web_lifetime_gives_each_request_its_own_user_bound_services()
    {
        using var provider = Build(ServiceLifetime.Scoped);
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();

        Assert.NotSame(
            first.ServiceProvider.GetRequiredService<ICurrentUserContext>(),
            second.ServiceProvider.GetRequiredService<ICurrentUserContext>());
        Assert.NotSame(
            first.ServiceProvider.GetRequiredService<ITicketsService>(),
            second.ServiceProvider.GetRequiredService<ITicketsService>());
    }

    [Fact]
    public void Payment_gateway_is_mock_when_keys_are_missing()
    {
        using var provider = Build(ServiceLifetime.Singleton);

        Assert.IsType<MockPaymentGateway>(provider.GetRequiredService<IPaymentGateway>());
    }

    [Fact]
    public void Payment_gateway_is_payos_when_mock_is_disabled()
    {
        using var provider = Build(ServiceLifetime.Singleton, Config(("PayOS:UseMock", "false")));

        Assert.IsType<PayOSPaymentGateway>(provider.GetRequiredService<IPaymentGateway>());
    }
}

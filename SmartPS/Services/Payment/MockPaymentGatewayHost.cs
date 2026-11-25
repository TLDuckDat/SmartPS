using System.Runtime.CompilerServices;
using SmartPS.Services.Payment.Mock;

namespace SmartPS.Services.Payment;

/// <summary>
/// Giữ hành vi cũ của cổng thanh toán mock trên desktop: khi có WPF Application thì giao dịch chờ thu ngân xác nhận,
/// khi chạy không giao diện (test) thì coi như đã thanh toán.
/// </summary>
internal static class MockPaymentGatewayHost
{
    [ModuleInitializer]
    internal static void Register()
        => MockPaymentGateway.IsInteractiveHost = static () => System.Windows.Application.Current is not null;
}

using System.Globalization;
using System.Windows;
using System.Windows.Data;
using SmartPS.Models.Parking;

namespace SmartPS.Resources.Converters;

/// <summary>Chuyển đổi enum PaymentMethod sang tên hiển thị địa phương hóa (Tiền mặt, Chuyển khoản, Thẻ, Miễn phí).</summary>
public sealed class PaymentMethodLocalizedConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is null) return "—";
        if (value is PaymentMethod method)
        {
            return Resolve(method);
        }

        if (value is string s && Enum.TryParse<PaymentMethod>(s, ignoreCase: true, out var parsed))
        {
            return Resolve(parsed);
        }

        return value.ToString() ?? string.Empty;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;

    public static string Resolve(PaymentMethod method)
    {
        var key = method switch
        {
            PaymentMethod.Cash => "Str_Shifts_PaymentCash",
            PaymentMethod.VietQR => "Str_Shifts_PaymentVietQr",
            PaymentMethod.Card => "Str_Shifts_PaymentCard",
            PaymentMethod.Free => "Str_Shifts_PaymentFree",
            _ => null
        };

        if (key is not null && Application.Current?.TryFindResource(key) is string localized && !string.IsNullOrWhiteSpace(localized))
        {
            return localized;
        }

        return method switch
        {
            PaymentMethod.Cash => "Tiền mặt",
            PaymentMethod.VietQR => "Chuyển khoản",
            PaymentMethod.Card => "Thẻ",
            PaymentMethod.Free => "Miễn phí",
            _ => method.ToString()
        };
    }
}

using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Markup;
using SmartPS.Models.Parking;

namespace SmartPS.Services.Localization;

/// <summary>Re-evaluate display values when WPF changes the cell language. Stored values stay unchanged.</summary>
public sealed class LocalizedValueExtension(string path) : MarkupExtension, IMultiValueConverter
{
    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        var binding = new MultiBinding { Converter = this, Mode = BindingMode.OneWay };
        binding.Bindings.Add(new Binding(path));
        binding.Bindings.Add(new Binding("Language") { RelativeSource = RelativeSource.Self });
        binding.Bindings.Add(LocalizedTextExtension.CreateVersionBinding());
        return binding.ProvideValue(serviceProvider);
    }

    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) => values[0] switch
    {
        string description when path == "Description" => description switch
        {
            "Bảng giá gửi xe máy tiêu chuẩn" => AppText.Get("Str_Pricing_DefaultMotorbike"),
            "Bảng giá gửi xe ô tô tiêu chuẩn" => AppText.Get("Str_Pricing_DefaultCar"),
            "Bảng giá gửi xe đạp tiêu chuẩn" => AppText.Get("Str_Pricing_DefaultBicycle"),
            _ => description
        },
        null when path is "Description" or "Reason" => string.Empty,
        string name => SeededLabels.Display(name),
        decimal amount => Money.Format(amount),
        TicketHistoryAction.Issue => AppText.Get("Str_Shifts_Issue"),
        TicketHistoryAction.Renew => AppText.Get("Str_Shifts_Renew"),
        TicketHistoryAction.ChangePlate => AppText.Get("Str_UI_Plate"),
        TicketHistoryAction.Lock => AppText.Get("Str_Customers_Lock"),
        TicketHistoryAction.Unlock => AppText.Get("Str_Customers_Unlock"),
        TicketHistoryAction.Cancel => AppText.Get("Str_Customers_CancelPass"),
        PaymentMethod.Cash => AppText.Get("Str_Shifts_PaymentCash"),
        PaymentMethod.Card => AppText.Get("Str_Shifts_PaymentCard"),
        PaymentMethod.VietQR => AppText.Get("Str_Shifts_PaymentVietQr"),
        PaymentMethod.Free => AppText.Get("Str_Shifts_PaymentFree"),
        _ => "--"
    };

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

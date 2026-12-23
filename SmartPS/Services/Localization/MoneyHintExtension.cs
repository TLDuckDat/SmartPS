using System.Globalization;
using System.Windows.Data;
using System.Windows.Markup;
using SmartPS.ViewModels.Shifts;

namespace SmartPS.Services.Localization;

/// <summary>
/// Số quy đổi cạnh ô nhập tiền VND, ví dụ "VND ≈ $0.19"; tính lại khi gõ, đổi ngôn ngữ hoặc đổi tỷ giá.
/// Giá trị nhập và lưu vẫn là VND. Tiếng Việt hoặc chưa có tỷ giá thì không có phần quy đổi.
/// </summary>
public sealed class MoneyHintExtension(string path) : MarkupExtension, IMultiValueConverter
{
    /// <summary>Hiện cả đơn vị của ô nhập (VNĐ/VND) phía trước.</summary>
    public bool ShowUnit { get; set; }

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        var binding = new MultiBinding { Converter = this, Mode = BindingMode.OneWay };
        binding.Bindings.Add(new Binding(path));
        binding.Bindings.Add(LocalizedTextExtension.CreateVersionBinding());
        return binding.ProvideValue(serviceProvider);
    }

    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        var unit = ShowUnit ? AppText.Get("Str_Currency_InputUnit") : string.Empty;
        if (CurrencyRates.VndPer(Money.CurrentCode) is null || !ShiftsViewModel.TryParseMoney(values[0] as string, out var vnd)) return unit;
        return $"{unit} ≈ {Money.Format(vnd)}".TrimStart();
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

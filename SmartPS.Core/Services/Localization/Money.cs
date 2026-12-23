using System.Globalization;

namespace SmartPS.Services.Localization;

/// <summary>
/// Số tiền VND hiển thị theo tiền tệ của ngôn ngữ đang chọn (khóa Str_Currency_Code: VND, USD, JPY). Trong chuỗi ngôn ngữ,
/// <c>{0:M}</c> là số tiền đã quy đổi, <c>{0:MV}</c> là số tiền đã quy đổi kèm số VND gốc; các định dạng khác áp dụng cho số VND.
/// </summary>
public readonly struct Money(decimal vnd) : IFormattable
{
    private const string CodeKey = "Str_Currency_Code";

    /// <summary>Mã tiền tệ của ngôn ngữ đang chọn; chưa nạp từ điển thì là VND.</summary>
    public static string CurrentCode => AppText.Get(CodeKey) is var code && code != CodeKey ? code : "VND";

    /// <summary>Số tiền theo tiền tệ đang hiển thị. Chưa có tỷ giá thì hiện số VND, không đoán.</summary>
    public static string Format(decimal vnd)
    {
        var code = CurrentCode;
        if (CurrencyRates.VndPer(code) is not { } rate) return FormatVnd(vnd);

        var decimals = code == "JPY" ? 0 : 2;
        var amount = Math.Round(vnd / rate, decimals, MidpointRounding.AwayFromZero);
        var number = Math.Abs(amount).ToString(decimals == 0 ? "#,##0" : "#,##0.00", CultureInfo.InvariantCulture);
        return (amount < 0 ? "-" : string.Empty) + (code == "JPY" ? "¥" : "$") + number;
    }

    /// <summary>Dùng ở chỗ thu tiền thật: kèm số VND phải thu, ví dụ "$0.19 (5,000 VND)".</summary>
    public static string FormatWithVnd(decimal vnd)
        => CurrencyRates.VndPer(CurrentCode) is null ? FormatVnd(vnd) : $"{Format(vnd)} ({FormatVnd(vnd)})";

    public static string FormatVnd(decimal vnd) => $"{vnd:N0} {(CurrentCode == "VND" ? "đ" : "VND")}";

    /// <summary>Bọc các tham số kiểu decimal để chuỗi ngôn ngữ dùng được định dạng M và MV.</summary>
    public static object?[] WrapArgs(object?[] args) => Array.ConvertAll(args, a => a is decimal d ? new Money(d) : a);

    public override string ToString() => Format(vnd);

    public string ToString(string? format, IFormatProvider? formatProvider) => format switch
    {
        "M" => Format(vnd),
        "MV" => FormatWithVnd(vnd),
        _ => vnd.ToString(format, formatProvider)
    };
}

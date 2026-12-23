using SmartPS.Services.Localization;

namespace SmartPS.Services.Reports;

/// <summary>
/// Immutable snapshot of every report label. It is resolved on the calling (UI) thread before any await, so the
/// workbook writer running on a worker thread never touches <see cref="ILocalizationService"/>.
/// </summary>
public sealed class ReportWorkbookLabels
{
    private readonly IReadOnlyDictionary<string, string> _values;

    private ReportWorkbookLabels(IReadOnlyDictionary<string, string> values) => _values = values;

    public static ReportWorkbookLabels Resolve(ILocalizationService localization)
    {
        ArgumentNullException.ThrowIfNull(localization);

        var values = new Dictionary<string, string>(ReportTextKeys.All.Count, StringComparer.Ordinal);
        foreach (var key in ReportTextKeys.All)
        {
            values[key] = localization.GetString(key);
        }

        foreach (var key in new[] { "Str_UI_Motorbike", "Str_UI_Car", "Str_UI_Bicycle" }.Concat(ExtraKeys).Concat(SeededLabels.Keys))
            values[key] = localization.GetString(key);

        return new ReportWorkbookLabels(values);
    }

    public static ReportWorkbookLabels FromDictionary(IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return new ReportWorkbookLabels(new Dictionary<string, string>(values, StringComparer.Ordinal));
    }

    /// <summary>The label for <paramref name="key"/>, or the key itself when it is unknown.</summary>
    public string this[string key] => _values.TryGetValue(key, out var value) ? value : key;

    private static readonly string[] ExtraKeys =
    {
        "Str_RptX_Overview", "Str_RptX_Daily", "Str_RptX_Hourly", "Str_RptX_Shifts", "Str_RptX_VehicleTypes", "Str_RptX_Sessions",
        "Str_RptX_Total", "Str_RptX_Footer", "Str_RptX_Page", "Str_RptX_Minutes", "Str_RptX_MinutesShort", "Str_RptX_Currency"
    };

    /// <summary>Nhãn của <paramref name="key"/>, hoặc <paramref name="fallback"/> nếu bộ nhãn không có khóa này.</summary>
    public string Text(string key, string fallback) => _values.TryGetValue(key, out var value) && value != key ? value : fallback;

    /// <summary>Tên trang tính theo ngôn ngữ; tên gốc là một trong <see cref="ReportSheetNames"/>.</summary>
    public string SheetName(string name) => name switch
    {
        ReportSheetNames.Overview => Text("Str_RptX_Overview", name),
        ReportSheetNames.Daily => Text("Str_RptX_Daily", name),
        ReportSheetNames.Hourly => Text("Str_RptX_Hourly", name),
        ReportSheetNames.Shifts => Text("Str_RptX_Shifts", name),
        ReportSheetNames.VehicleTypes => Text("Str_RptX_VehicleTypes", name),
        ReportSheetNames.Sessions => Text("Str_RptX_Sessions", name),
        _ => name
    };

    /// <summary>Khu đỗ, tài khoản do SmartPS tạo sẵn; tên người dùng tự nhập giữ nguyên.</summary>
    public string SeededName(string? name) => SeededLabels.Display(name, key => this[key]);

    public string VehicleName(string name) => VehicleTypeLabels.Display(name, key => this[key]);

    public string Format(string key, params object[] args)
    {
        var template = this[key];
        if (args.Length == 0)
        {
            return template;
        }

        try
        {
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, template, args);
        }
        catch (FormatException)
        {
            return template;
        }
    }
}

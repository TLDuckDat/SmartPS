using SmartPS.Services.Localization;
using System.Globalization;
using SmartPS.Models.Reports;

namespace SmartPS.Services.Reports;

/// <summary>Định dạng số trên màn hình theo ngôn ngữ đang chọn, không phụ thuộc culture của luồng (tiếng Việt: 1.250.000 ₫, 45,3%).</summary>
public static class ReportFormat
{
    public const string Dash = "—";

    /// <summary>Dấu phân cách theo ngôn ngữ đang chọn: 45,3 (Việt) hoặc 45.3 (Anh, Nhật).</summary>
    public static NumberFormatInfo DisplayNumbers => Money.CurrentCode == "VND" ? VietnameseNumbers : NumberFormatInfo.InvariantInfo;

    public static NumberFormatInfo VietnameseNumbers { get; } = CreateNumberFormat();

    /// <summary>Tiền trên màn hình: tiếng Việt là đồng, ngôn ngữ khác đổi theo tỷ giá.</summary>
    public static string Currency(decimal amount)
        => Money.CurrentCode == "VND" ? amount.ToString("#,##0", VietnameseNumbers) + " ₫" : Money.Format(amount);

    public static string Number(double value, int decimals = 0)
        => value.ToString("N" + Math.Max(decimals, 0).ToString(CultureInfo.InvariantCulture), DisplayNumbers);

    public static string Percent(double? value)
        => value is null ? Dash : value.Value.ToString("0.#", DisplayNumbers) + "%";

    /// <summary>"▲20%" | "▼12,5%" | "0%" | "—".</summary>
    public static string Change(KpiComparison? comparison)
    {
        if (comparison?.ChangePercent is not { } change)
        {
            return Dash;
        }

        var magnitude = Math.Abs(change).ToString("0.#", DisplayNumbers);
        return comparison.Trend switch
        {
            KpiTrend.Up => "▲" + magnitude + "%",
            KpiTrend.Down => "▼" + magnitude + "%",
            _ => "0%"
        };
    }

    public static string DayLabel(DateOnly day)
        => day.ToString("dd/MM", CultureInfo.InvariantCulture);

    public static string HourRange(int? hourVn)
        => hourVn is null
            ? Dash
            : string.Create(CultureInfo.InvariantCulture, $"{hourVn.Value:00}:00–{hourVn.Value + 1:00}:00");

    /// <summary>Formats minutes through the localized duration keys; <paramref name="format"/> receives a key from <see cref="ReportTextKeys"/>.</summary>
    public static string Duration(double? minutes, Func<string, object[], string> format)
    {
        if (minutes is null)
        {
            return Dash;
        }

        var total = (int)Math.Round(minutes.Value, MidpointRounding.AwayFromZero);
        return total >= 60
            ? format(ReportTextKeys.DurationFormat, new object[] { total / 60, total % 60 })
            : format(ReportTextKeys.DurationMinutes, new object[] { total });
    }

    private static NumberFormatInfo CreateNumberFormat()
    {
        var info = (NumberFormatInfo)CultureInfo.InvariantCulture.NumberFormat.Clone();
        info.NumberGroupSeparator = ".";
        info.NumberDecimalSeparator = ",";
        info.NegativeSign = "-";
        info.NumberGroupSizes = new[] { 3 };
        return NumberFormatInfo.ReadOnly(info);
    }
}

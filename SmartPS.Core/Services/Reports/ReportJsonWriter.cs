using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using SmartPS.Models.Reports;

namespace SmartPS.Services.Reports;

/// <summary>
/// Xuất báo cáo ra JSON (UTF-8, thụt lề, tiếng Việt không bị mã hoá \uXXXX) để hệ thống khác đọc được.
/// Cùng dữ liệu và cùng bộ lọc với file Excel/CSV; thời gian ở dạng UTC chuẩn ISO 8601, số tiền là số, không có chữ "₫".
/// </summary>
public sealed class ReportJsonWriter
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    public ReportExportRowCounts Write(Stream output, ReportResult result, SessionDetailPage sessions)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(sessions);

        var document = new
        {
            generatedAtUtc = result.GeneratedAtUtc,
            period = new { from = result.Filter.Range.FromVn, to = result.Filter.Range.ToVn },
            previousPeriod = new { from = result.PreviousRange.FromVn, to = result.PreviousRange.ToVn },
            filter = result.Filter,
            kpis = result.Kpis,
            daily = result.Daily,
            hourly = result.Hourly,
            shifts = result.Shifts,
            vehicleTypes = result.VehicleTypes,
            topPlates = result.TopPlates,
            zones = result.Zones,
            customerGroups = result.CustomerGroups,
            sessions = new { totalCount = sessions.TotalCount, isTruncated = sessions.IsTruncated, rows = sessions.Rows }
        };

        JsonSerializer.Serialize(output, document, Options);
        output.Flush();
        return new ReportExportRowCounts(result.Daily.Count, result.Hourly.Count, result.Shifts.Count, result.VehicleTypes.Count, sessions.Rows.Count);
    }
}

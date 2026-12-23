using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SmartPS.Constants;
using SmartPS.Data;
using SmartPS.Models.Parking;
using SmartPS.Services.Authorization;
using SmartPS.Models.Reports;
using SmartPS.Services.Reports;
using SmartPS.Web.Application.Common.Results;

namespace SmartPS.Web.Application.Features.Admin.Reports;

/// <param name="From">Ngày bắt đầu (giờ Việt Nam) khi <paramref name="Preset"/> là Custom.</param>
/// <param name="To">Ngày kết thúc (giờ Việt Nam, tính cả ngày này) khi <paramref name="Preset"/> là Custom.</param>
public sealed record ReportQuery(
    ReportPeriodPreset Preset,
    DateOnly? From,
    DateOnly? To,
    int? VehicleTypeId,
    ReportCustomerGroup CustomerGroup,
    int? ZoneId);

/// <summary>Doanh thu vé tháng một ngày (giờ Việt Nam), tách theo nguồn: quầy (desktop) và đơn online (ADR-007).</summary>
public sealed record MonthlyTicketRevenueDay(DateOnly Day, decimal CounterAmount, int CounterCount, decimal OnlineAmount, int OnlineCount);

public sealed record MonthlyTicketRevenue(
    DateOnly From, DateOnly To, decimal CounterTotal, int CounterCount, decimal OnlineTotal, int OnlineCount,
    IReadOnlyList<MonthlyTicketRevenueDay> Days);

public sealed record ReportFile(string FileName, byte[] Content)
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
}

public sealed class ReportQueryValidator : AbstractValidator<ReportQuery>
{
    public ReportQueryValidator()
    {
        RuleFor(x => x.Preset).IsInEnum();
        RuleFor(x => x.CustomerGroup).IsInEnum();
        RuleFor(x => x.VehicleTypeId).GreaterThan(0).When(x => x.VehicleTypeId.HasValue);
        RuleFor(x => x.ZoneId).GreaterThan(0).When(x => x.ZoneId.HasValue);
    }
}

/// <summary>
/// Báo cáo dùng lại toàn bộ ReportService/ReportExportService của desktop: cùng số liệu, cùng kiểm quyền
/// (Report.View / Report.Export, ghi ACCESS_DENIED khi thiếu) và cùng nhật ký REPORT_EXPORT.
/// </summary>
public sealed class ReportQueries(
    IReportService reports,
    IReportExportService exporter,
    IDbContextFactory<SmartPsDbContext> dbFactory,
    IAuthorizationGuard guard,
    TimeProvider clock)
{
    /// <summary>
    /// Doanh thu vé tháng (cấp mới + gia hạn) theo ngày trong kỳ đã chọn: đơn web đã ghi sổ ca được tính vào "quầy".
    /// Giữ nguyên cách phân loại lịch sử trước khi liên kết sổ ca. Cần Report.View.
    /// </summary>
    public async Task<Result<MonthlyTicketRevenue>> GetMonthlyTicketRevenueAsync(ReportQuery query, CancellationToken ct)
    {
        await guard.DemandAsync(Permissions.ReportView, "Report", cancellationToken: ct);
        var filter = ToFilter(query);
        if (!filter.IsSuccess)
        {
            return filter.Error;
        }

        var range = filter.Value.Range;
        var (startUtc, endUtc) = ReportPeriodCalculator.ToUtcRange(range);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var rows = await db.MonthlyTicketHistories.AsNoTracking()
            .Where(h => h.CreatedAt >= startUtc && h.CreatedAt < endUtc && h.Amount > 0
                && (h.Action == TicketHistoryAction.Issue || h.Action == TicketHistoryAction.Renew))
            .Select(h => new { h.CreatedAt, h.Amount, Online = h.PerformedByCustomerAccountId != null &&
                !db.FinancialTransactions.Any(f => f.MonthlyTicketHistoryId == h.HistoryId) })
            .ToListAsync(ct);

        var byDay = rows.GroupBy(r => ReportPeriodCalculator.ToVietnamDate(r.CreatedAt)).ToDictionary(g => g.Key);
        var days = range.Days().Select(day =>
        {
            var items = byDay.TryGetValue(day, out var g) ? g.ToList() : [];
            return new MonthlyTicketRevenueDay(day,
                items.Where(i => !i.Online).Sum(i => i.Amount), items.Count(i => !i.Online),
                items.Where(i => i.Online).Sum(i => i.Amount), items.Count(i => i.Online));
        }).ToList();

        return new MonthlyTicketRevenue(range.FromVn, range.ToVn,
            days.Sum(d => d.CounterAmount), days.Sum(d => d.CounterCount),
            days.Sum(d => d.OnlineAmount), days.Sum(d => d.OnlineCount), days);
    }

    public Task<ReportFilterOptions> GetOptionsAsync(CancellationToken ct) => reports.GetFilterOptionsAsync(ct);

    public async Task<Result<ReportResult>> RunAsync(ReportQuery query, CancellationToken ct)
    {
        var filter = ToFilter(query);
        return filter.IsSuccess ? await reports.GetReportAsync(filter.Value, ct) : filter.Error;
    }

    public async Task<Result<ReportFile>> ExportAsync(ReportQuery query, CancellationToken ct)
    {
        var filter = ToFilter(query);
        if (!filter.IsSuccess)
        {
            return filter.Error;
        }

        var path = Path.Combine(Path.GetTempPath(), $"smartps-report-{Guid.NewGuid():N}.xlsx");
        try
        {
            var result = await exporter.ExportAsync(filter.Value, path, ct);
            if (result.Status != ReportExportStatus.Success || !File.Exists(path))
            {
                return new Error("Report.ExportFailed", "The report file could not be created.", ErrorType.Unexpected);
            }

            var content = await File.ReadAllBytesAsync(path, ct);
            return new ReportFile(exporter.GetDefaultFileName(filter.Value.Range), content);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private Result<ReportFilter> ToFilter(ReportQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        var todayVn = ReportPeriodCalculator.TodayVn(clock.GetUtcNow().UtcDateTime);

        if (query.Preset == ReportPeriodPreset.Custom)
        {
            var validation = ReportPeriodCalculator.Validate(query.From, query.To, todayVn);
            if (validation != ReportRangeValidation.Valid)
            {
                return Error.Validation($"Report.Range{validation}", "The report date range is not valid.");
            }
        }

        var range = ReportPeriodCalculator.Resolve(query.Preset, todayVn, query.From, query.To);
        return new ReportFilter(range, query.VehicleTypeId, query.CustomerGroup, query.ZoneId, query.Preset);
    }
}

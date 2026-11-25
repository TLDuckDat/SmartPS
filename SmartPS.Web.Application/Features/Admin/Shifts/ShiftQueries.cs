using Microsoft.EntityFrameworkCore;
using SmartPS.Constants;
using SmartPS.Data;
using SmartPS.Models.Shifts;
using SmartPS.Services.Authorization;
using SmartPS.Services.Common;
using SmartPS.Web.Application.Common.Paging;

namespace SmartPS.Web.Application.Features.Admin.Shifts;

public sealed record ShiftListItem(
    int ShiftId,
    string ShiftCode,
    string OpenedBy,
    DateTime OpenedAt,
    DateTime? ClosedAt,
    decimal BeginningCash,
    decimal? ExpectedCash,
    decimal? ActualCash,
    decimal? Difference,
    ShiftStatus Status,
    string? ReviewedBy,
    DateTime? ReviewedAt);

public sealed record SearchShiftsQuery(DateOnly? FromDate, DateOnly? ToDate, ShiftStatus? Status, int? Page, int? PageSize);

/// <summary>Lịch sử ca trực của mọi nhân viên (quyền Shift.View).</summary>
public sealed class ShiftQueries(IDbContextFactory<SmartPsDbContext> dbFactory, IAuthorizationGuard guard)
{
    public async Task<PagedResult<ShiftListItem>> SearchAsync(SearchShiftsQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        await guard.DemandAsync(Permissions.ShiftView, "Shift", null, ct);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var shifts = db.Shifts.AsNoTracking();

        if (query.FromDate is { } from)
        {
            var fromUtc = VietnamTime.DateStartUtc(from);
            shifts = shifts.Where(s => s.OpenedAt >= fromUtc);
        }

        if (query.ToDate is { } to)
        {
            var toUtcExclusive = VietnamTime.DateStartUtc(to.AddDays(1));
            shifts = shifts.Where(s => s.OpenedAt < toUtcExclusive);
        }

        if (query.Status is { } status)
        {
            shifts = shifts.Where(s => s.Status == status);
        }

        return await shifts
            .OrderByDescending(s => s.OpenedAt)
            .Select(s => new ShiftListItem(
                s.ShiftId,
                s.ShiftCode ?? "CA-#" + s.ShiftId,
                s.OpenedByUser != null ? s.OpenedByUser.FullName : string.Empty,
                s.OpenedAt,
                s.ClosedAt,
                s.BeginningCash,
                s.ExpectedCash,
                s.ActualCash,
                s.Difference,
                s.Status,
                s.ReviewedByUser != null ? s.ReviewedByUser.FullName : null,
                s.ReviewedAt))
            .ToPagedResultAsync(new PageRequest(query.Page, query.PageSize), ct);
    }
}

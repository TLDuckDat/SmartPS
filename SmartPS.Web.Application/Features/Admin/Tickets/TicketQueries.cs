using System.Globalization;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using SmartPS.Constants;
using SmartPS.Data;
using SmartPS.Models.Parking;
using SmartPS.Services.Authorization;
using SmartPS.Web.Application.Common.Paging;
using SmartPS.Web.Application.Common.Results;

namespace SmartPS.Web.Application.Features.Admin.Tickets;

/// <summary>Vé tháng; <see cref="Status"/> là trạng thái hiệu lực (vé Active đã quá hạn hiển thị Expired).</summary>
public sealed record TicketListItem(
    int TicketId,
    string TicketCode,
    int CustomerId,
    string CustomerName,
    string LicensePlate,
    string VehicleTypeName,
    int DurationMonths,
    DateTime StartDate,
    DateTime EndDate,
    MonthlyTicketStatus Status,
    decimal MonthlyPrice,
    DateTime CreatedAt);

public sealed record TicketHistoryItem(
    int HistoryId,
    TicketHistoryAction Action,
    string? OldLicensePlate,
    string? NewLicensePlate,
    DateTime? OldEndDate,
    DateTime? NewEndDate,
    int? AddedMonths,
    decimal Amount,
    PaymentMethod? PaymentMethod,
    string? Reason,
    string? PerformedBy,
    DateTime CreatedAt);

public sealed record SearchTicketsQuery(string? Search, MonthlyTicketStatus? Status, int? ExpiringWithinDays, int? Page, int? PageSize);

/// <summary>Danh sách vé tháng và lịch sử thay đổi (quyền Parking.Configure như TicketsService).</summary>
public sealed class TicketQueries(IDbContextFactory<SmartPsDbContext> dbFactory, IAuthorizationGuard guard, TimeProvider clock)
{
    public const int MaxExpiringWithinDays = 90;

    public static Expression<Func<MonthlyTicket, TicketListItem>> ListItem(DateTime now)
        => t => new TicketListItem(
            t.TicketId,
            t.TicketCode,
            t.CustomerId,
            t.Customer!.FullName,
            t.RegisteredLicensePlate,
            t.VehicleType!.TypeName,
            t.DurationMonths,
            t.StartDate,
            t.EndDate,
            t.Status == MonthlyTicketStatus.Active && t.EndDate < now ? MonthlyTicketStatus.Expired : t.Status,
            t.MonthlyPrice,
            t.CreatedAt);

    public async Task<PagedResult<TicketListItem>> SearchAsync(SearchTicketsQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        await guard.DemandAsync(Permissions.ParkingConfigure, "MonthlyTicket", null, ct);
        var now = clock.GetUtcNow().UtcDateTime;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var tickets = db.MonthlyTickets.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            tickets = tickets.Where(t =>
                t.TicketCode.Contains(term)
                || t.RegisteredLicensePlate.Contains(term)
                || t.Customer!.FullName.Contains(term)
                || t.Customer.PhoneNumber.Contains(term));
        }

        tickets = query.Status switch
        {
            MonthlyTicketStatus.Active => tickets.Where(t => t.Status == MonthlyTicketStatus.Active && t.EndDate >= now),
            MonthlyTicketStatus.Expired => tickets.Where(t =>
                t.Status == MonthlyTicketStatus.Expired || (t.Status == MonthlyTicketStatus.Active && t.EndDate < now)),
            { } other => tickets.Where(t => t.Status == other),
            null => tickets,
        };

        if (query.ExpiringWithinDays is { } days)
        {
            var until = now.AddDays(Math.Clamp(days, 0, MaxExpiringWithinDays));
            tickets = tickets.Where(t => t.Status == MonthlyTicketStatus.Active && t.EndDate >= now && t.EndDate <= until);
        }

        return await tickets
            .OrderBy(t => t.EndDate).ThenBy(t => t.TicketId)
            .Select(ListItem(now))
            .ToPagedResultAsync(new PageRequest(query.Page, query.PageSize), ct);
    }

    public async Task<Result<IReadOnlyList<TicketHistoryItem>>> GetHistoryAsync(int ticketId, CancellationToken ct)
    {
        await guard.DemandAsync(Permissions.ParkingConfigure, "MonthlyTicket", ticketId.ToString(CultureInfo.InvariantCulture), ct);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (!await db.MonthlyTickets.AnyAsync(t => t.TicketId == ticketId, ct))
        {
            return Error.NotFound("Ticket.NotFound", "The monthly ticket does not exist.");
        }

        var history = await db.MonthlyTicketHistories.AsNoTracking()
            .Where(h => h.TicketId == ticketId)
            .OrderByDescending(h => h.CreatedAt)
            .Select(h => new TicketHistoryItem(
                h.HistoryId,
                h.Action,
                h.OldLicensePlate,
                h.NewLicensePlate,
                h.OldEndDate,
                h.NewEndDate,
                h.AddedMonths,
                h.Amount,
                h.PaymentMethod,
                h.Reason,
                db.Users.Where(u => u.UserId == h.PerformedByUserId).Select(u => u.FullName).FirstOrDefault(),
                h.CreatedAt))
            .ToListAsync(ct);

        return history;
    }
}

using Microsoft.EntityFrameworkCore;
using SmartPS.Data;
using SmartPS.Models.Parking;
using SmartPS.Services.Common;
using SmartPS.Web.Application.Common.Paging;
using SmartPS.Web.Application.Common.Results;
using SmartPS.Web.Application.Features.Admin.Sessions;
using SmartPS.Web.Application.Features.Admin.Tickets;

namespace SmartPS.Web.Application.Features.Portal;

public sealed record PortalProfile(
    Guid PublicId,
    string DisplayName,
    string Email,
    string ContactPhone,
    bool IsLinked,
    string? CustomerName,
    string? ApartmentCode,
    bool NotifyByEmail,
    string PreferredLanguage);

public sealed record PortalVehicle(int VehicleId, string LicensePlate, string VehicleTypeName, string? Brand, string? Color);

public sealed record PortalDashboard(
    PortalProfile Profile,
    int ActiveTickets,
    int ExpiringTickets,
    IReadOnlyList<TicketListItem> Tickets,
    IReadOnlyList<SessionListItem> VehiclesInLot);

public sealed record MySessionsQuery(DateOnly? FromDate, DateOnly? ToDate, int? Page, int? PageSize);

/// <summary>
/// Dữ liệu của chính khách đang đăng nhập. <c>customerId</c> luôn lấy từ tài khoản của phiên (SEC-21) – không bao giờ
/// nhận từ request; tài khoản chưa liên kết hồ sơ chỉ thấy danh sách rỗng.
/// </summary>
public sealed class PortalQueries(IDbContextFactory<SmartPsDbContext> dbFactory, TimeProvider clock)
{
    public const int ExpiringWithinDays = 7;

    public async Task<Result<PortalProfile>> GetProfileAsync(int accountId, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var profile = await db.CustomerAccounts.AsNoTracking()
            .Where(a => a.CustomerAccountId == accountId)
            .Select(a => new PortalProfile(
                a.PublicId,
                a.DisplayName,
                a.Email,
                a.ContactPhone,
                a.CustomerId != null,
                a.Customer != null ? a.Customer.FullName : null,
                a.Customer != null && a.Customer.Household != null ? a.Customer.Household.ApartmentCode : null,
                a.NotifyByEmail,
                a.PreferredLanguage))
            .FirstOrDefaultAsync(ct);

        return profile is null ? Error.Unauthorized("Auth.SessionExpired", "The session is no longer valid.") : profile;
    }

    public async Task<Result<PortalDashboard>> GetDashboardAsync(int accountId, CancellationToken ct)
    {
        var profile = await GetProfileAsync(accountId, ct);
        if (!profile.IsSuccess)
        {
            return profile.Error;
        }

        var tickets = await GetTicketsAsync(accountId, ct);
        var now = clock.GetUtcNow().UtcDateTime;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var customerId = await CustomerIdAsync(db, accountId, ct);
        var inLot = customerId is null
            ? []
            : await db.ParkingSessions.AsNoTracking()
                .Where(s => s.CustomerId == customerId && s.Status == SessionStatus.Active)
                .OrderByDescending(s => s.CheckInTime)
                .Select(SessionQueries.ListItem)
                .ToListAsync(ct);

        return new PortalDashboard(
            profile.Value,
            tickets.Count(t => t.Status == MonthlyTicketStatus.Active),
            tickets.Count(t => t.Status == MonthlyTicketStatus.Active && t.EndDate <= now.AddDays(ExpiringWithinDays)),
            tickets,
            inLot);
    }

    public async Task<IReadOnlyList<TicketListItem>> GetTicketsAsync(int accountId, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var customerId = await CustomerIdAsync(db, accountId, ct);
        if (customerId is null)
        {
            return [];
        }

        return await db.MonthlyTickets.AsNoTracking()
            .Where(t => t.CustomerId == customerId)
            .OrderByDescending(t => t.EndDate)
            .Select(TicketQueries.ListItem(clock.GetUtcNow().UtcDateTime))
            .ToListAsync(ct);
    }

    /// <summary>Lịch sử một vé – chỉ khi vé thuộc về khách này; không thì 404 (không lộ vé có tồn tại hay không).</summary>
    public async Task<Result<IReadOnlyList<TicketHistoryItem>>> GetTicketHistoryAsync(int accountId, string ticketCode, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var customerId = await CustomerIdAsync(db, accountId, ct);
        var ticketId = customerId is null
            ? (int?)null
            : await db.MonthlyTickets.Where(t => t.TicketCode == ticketCode && t.CustomerId == customerId)
                .Select(t => (int?)t.TicketId).FirstOrDefaultAsync(ct);

        if (ticketId is null)
        {
            return Error.NotFound("Ticket.NotFound", "The monthly ticket does not exist.");
        }

        return await db.MonthlyTicketHistories.AsNoTracking()
            .Where(h => h.TicketId == ticketId)
            .OrderByDescending(h => h.CreatedAt)
            .Select(h => new TicketHistoryItem(
                h.HistoryId, h.Action, h.OldLicensePlate, h.NewLicensePlate, h.OldEndDate, h.NewEndDate,
                h.AddedMonths, h.Amount, h.PaymentMethod, h.Reason, null, h.CreatedAt))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<PortalVehicle>> GetVehiclesAsync(int accountId, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var customerId = await CustomerIdAsync(db, accountId, ct);
        if (customerId is null)
        {
            return [];
        }

        return await db.Vehicles.AsNoTracking()
            .Where(v => v.OwnerCustomerId == customerId && v.IsActive)
            .OrderBy(v => v.LicensePlate)
            .Select(v => new PortalVehicle(v.VehicleId, v.LicensePlate, v.VehicleType!.TypeName, v.Brand, v.Color))
            .ToListAsync(ct);
    }

    public async Task<Result<PagedResult<SessionListItem>>> GetSessionsAsync(int accountId, MySessionsQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.FromDate is { } from && query.ToDate is { } to
            && (to < from || to.DayNumber - from.DayNumber + 1 > SessionQueries.MaxRangeDays))
        {
            return Error.Validation("Range.Invalid", "The date range must be valid and at most a year.");
        }

        var paging = new PageRequest(query.Page, query.PageSize);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var customerId = await CustomerIdAsync(db, accountId, ct);
        if (customerId is null)
        {
            return new PagedResult<SessionListItem>([], paging.Page, paging.PageSize, 0);
        }

        var sessions = db.ParkingSessions.AsNoTracking().Where(s => s.CustomerId == customerId);
        if (query.FromDate is { } fromDate)
        {
            var fromUtc = VietnamTime.DateStartUtc(fromDate);
            sessions = sessions.Where(s => s.CheckInTime >= fromUtc);
        }

        if (query.ToDate is { } toDate)
        {
            var toUtc = VietnamTime.DateStartUtc(toDate.AddDays(1));
            sessions = sessions.Where(s => s.CheckInTime < toUtc);
        }

        return await sessions
            .OrderByDescending(s => s.CheckInTime)
            .Select(SessionQueries.ListItem)
            .ToPagedResultAsync(paging, ct);
    }

    private static Task<int?> CustomerIdAsync(SmartPsDbContext db, int accountId, CancellationToken ct)
        => db.CustomerAccounts.Where(a => a.CustomerAccountId == accountId).Select(a => a.CustomerId).FirstOrDefaultAsync(ct);
}

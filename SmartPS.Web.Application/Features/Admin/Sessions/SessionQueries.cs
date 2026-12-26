using System.Globalization;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using SmartPS.Constants;
using SmartPS.Data;
using SmartPS.Models.Parking;
using SmartPS.Models.Payment;
using SmartPS.Services.Authorization;
using SmartPS.Services.Common;
using SmartPS.Web.Application.Common.Paging;
using SmartPS.Web.Application.Common.Results;

namespace SmartPS.Web.Application.Features.Admin.Sessions;

public sealed record SessionListItem(
    int SessionId,
    string TicketCode,
    string LicensePlate,
    string VehicleTypeName,
    string? SlotCode,
    DateTime CheckInTime,
    DateTime? CheckOutTime,
    decimal TotalFee,
    PaymentMethod PaymentMethod,
    SessionStatus Status,
    bool IsMonthlyPass,
    CustomerType CustomerType,
    string? CustomerName, bool Locked = false, bool AwaitingApproval = false);

public sealed record SessionPayment(int PaymentId, decimal Amount, PaymentMethod Method, PaymentStatus Status, DateTime CreatedAt, DateTime? PaidAt);

/// <param name="FeeBreakdownJson">Chi tiết cước (JSON) đã chốt lúc xe ra; null với phiên chưa ra hoặc phiên cũ.</param>
public sealed record SessionDetail(
    SessionListItem Session,
    string? CreatedBy,
    string? FeeBreakdownJson,
    IReadOnlyList<SessionPayment> Payments);

/// <param name="FromDate">Ngày bắt đầu theo giờ Việt Nam (lọc theo giờ vào).</param>
/// <param name="ToDate">Ngày kết thúc theo giờ Việt Nam (tính cả ngày này).</param>
public sealed record SearchSessionsQuery(
    DateOnly? FromDate,
    DateOnly? ToDate,
    string? Plate,
    SessionStatus? Status,
    CustomerType? CustomerType,
    int? Page,
    int? PageSize);

/// <summary>Tra cứu lượt gửi xe của toàn bãi (quyền Parking.View). Khoảng ngày tối đa 366 ngày (SEC-37).</summary>
public sealed class SessionQueries(IDbContextFactory<SmartPsDbContext> dbFactory, IAuthorizationGuard guard)
{
    public const int MaxRangeDays = 366;

    public static readonly Expression<Func<ParkingSession, SessionListItem>> ListItem = s => new SessionListItem(
        s.SessionId,
        s.TicketCode,
        s.LicensePlate,
        s.VehicleType!.TypeName,
        s.Slot != null ? s.Slot.SlotCode : null,
        s.CheckInTime,
        s.CheckOutTime,
        s.TotalFee,
        s.PaymentMethod,
        s.Status,
        s.IsMonthlyPass,
        s.CustomerType,
        s.Customer != null ? s.Customer.FullName : null, s.SecurityHold != null, s.RequestedBy != null && s.ApprovedBy == null);

    public async Task<Result<PagedResult<SessionListItem>>> SearchAsync(SearchSessionsQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        await guard.DemandAsync(Permissions.ParkingView, "ParkingSession", null, ct);

        if (query.FromDate is { } from && query.ToDate is { } to
            && (to < from || to.DayNumber - from.DayNumber + 1 > MaxRangeDays))
        {
            return Error.Validation("Range.Invalid", $"The date range must be valid and at most {MaxRangeDays} days.");
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var sessions = db.ParkingSessions.AsNoTracking();

        if (query.FromDate is { } fromDate)
        {
            var fromUtc = VietnamTime.DateStartUtc(fromDate);
            sessions = sessions.Where(s => s.CheckInTime >= fromUtc);
        }

        if (query.ToDate is { } toDate)
        {
            var toUtcExclusive = VietnamTime.DateStartUtc(toDate.AddDays(1));
            sessions = sessions.Where(s => s.CheckInTime < toUtcExclusive);
        }

        if (!string.IsNullOrWhiteSpace(query.Plate))
        {
            var plate = query.Plate.Trim();
            sessions = sessions.Where(s => s.LicensePlate.Contains(plate) || s.TicketCode.Contains(plate));
        }

        if (query.Status is { } status)
        {
            sessions = sessions.Where(s => s.Status == status);
        }

        if (query.CustomerType is { } customerType)
        {
            sessions = sessions.Where(s => s.CustomerType == customerType);
        }

        return await sessions
            .OrderByDescending(s => s.CheckInTime).ThenByDescending(s => s.SessionId)
            .Select(ListItem)
            .ToPagedResultAsync(new PageRequest(query.Page, query.PageSize), ct);
    }

    public async Task<Result<SessionDetail>> GetAsync(int sessionId, CancellationToken ct)
    {
        await guard.DemandAsync(Permissions.ParkingView, "ParkingSession", sessionId.ToString(CultureInfo.InvariantCulture), ct);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var sessions = db.ParkingSessions.AsNoTracking().Where(s => s.SessionId == sessionId);
        var item = await sessions.Select(ListItem).FirstOrDefaultAsync(ct);
        if (item is null)
        {
            return Error.NotFound("Session.NotFound", "The parking session does not exist.");
        }

        var extra = await sessions
            .Select(s => new { CreatedBy = s.CreatedByUser != null ? s.CreatedByUser.FullName : null, s.FeeBreakdownJson })
            .FirstAsync(ct);

        var payments = await db.Payments.AsNoTracking()
            .Where(p => p.SessionId == sessionId)
            .OrderBy(p => p.CreatedAt)
            .Select(p => new SessionPayment(p.PaymentId, p.Amount, p.PaymentMethod, p.Status, p.CreatedAt, p.PaidAt))
            .ToListAsync(ct);

        return new SessionDetail(item, extra.CreatedBy, extra.FeeBreakdownJson, payments);
    }
}

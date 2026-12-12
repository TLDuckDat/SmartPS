using Microsoft.EntityFrameworkCore;
using SmartPS.Constants;
using SmartPS.Data;
using SmartPS.Models.Parking;
using SmartPS.Models.Reports;
using SmartPS.Models.Shifts;
using SmartPS.Services.Authorization;
using SmartPS.Services.Incidents;
using SmartPS.Services.Reports;
using SmartPS.Web.Application.Features.Admin.Sessions;

namespace SmartPS.Web.Application.Features.Admin.Operations;

public sealed record ExpiringTicketSummary(
    int TicketId,
    string TicketCode,
    string CustomerName,
    string? ApartmentCode,
    string? PhoneNumber,
    string LicensePlate,
    DateTime EndDate,
    int DaysRemaining);

public sealed record OverdueSessionAlert(
    int SessionId,
    string TicketCode,
    string LicensePlate,
    string VehicleTypeName,
    string? SlotCode,
    DateTime CheckInTime,
    int HoursParked);

public sealed record ShiftDiscrepancyAlert(
    int ShiftId,
    string ShiftCode,
    string OpenedBy,
    DateTime OpenedAt,
    DateTime? ClosedAt,
    ShiftStatus Status,
    decimal? Difference,
    int? HoursOpen);

public sealed record DashboardData(
    OverviewSnapshot Overview,
    IReadOnlyList<SessionListItem> RecentSessions,
    IReadOnlyList<OverviewHourlyPoint> HourlyTrafficToday,
    IReadOnlyList<OverviewDailyRevenuePoint> RevenueLast7Days,
    IReadOnlyList<ExpiringTicketSummary> ExpiringTickets7Days,
    IReadOnlyList<OverdueSessionAlert> OverdueSessions48h,
    IReadOnlyList<ShiftDiscrepancyAlert> ShiftDiscrepancies);

public sealed record MapSlot(int SlotId, string SlotCode, SlotStatus Status, string? CurrentLicensePlate);

public sealed record MapZone(
    int ZoneId,
    string ZoneCode,
    string ZoneName,
    ZoneAudience Audience,
    string? VehicleTypeName,
    int Available,
    int Occupied,
    int Maintenance,
    IReadOnlyList<MapSlot> Slots);

/// <summary>Tổng quan, sơ đồ bãi và sự cố – chỉ đọc (dùng lại service của Core khi có sẵn).</summary>
public sealed class OperationsQueries(
    IDbContextFactory<SmartPsDbContext> dbFactory,
    IAuthorizationGuard guard,
    IReportService reports,
    IIncidentService incidents)
{
    private const int RecentSessionCount = 10;
    private const int ExpiringTicketLimit = 10;
    private const int AlertItemLimit = 10;
    private const int OverdueSessionHours = 48;
    private const int LongOpenShiftHours = 16;

    public async Task<DashboardData> GetDashboardAsync(CancellationToken ct)
    {
        await guard.DemandAsync(Permissions.ParkingView, "Overview", null, ct);

        var overviewTask = reports.GetOverviewSnapshotAsync(ct);
        var trendsTask = reports.GetOverviewTrendsAsync(ct);

        var recentTask = Task.Run(async () =>
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            return await db.ParkingSessions.AsNoTracking()
                .OrderByDescending(s => s.CheckOutTime ?? s.CheckInTime)
                .Take(RecentSessionCount)
                .Select(SessionQueries.ListItem)
                .ToListAsync(ct);
        }, ct);

        var expiringTask = Task.Run(async () =>
        {
            var nowUtc = DateTime.UtcNow;
            var cutoffUtc = nowUtc.AddDays(7);
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var raw = await db.MonthlyTickets.AsNoTracking()
                .Where(t => t.Status == MonthlyTicketStatus.Active && t.EndDate > nowUtc && t.EndDate <= cutoffUtc)
                .OrderBy(t => t.EndDate)
                .Take(ExpiringTicketLimit)
                .Select(t => new
                {
                    t.TicketId,
                    t.TicketCode,
                    CustomerName = t.Customer != null ? t.Customer.FullName : string.Empty,
                    ApartmentCode = t.Customer != null && t.Customer.Household != null ? t.Customer.Household.ApartmentCode : null,
                    PhoneNumber = t.Customer != null ? t.Customer.PhoneNumber : null,
                    t.RegisteredLicensePlate,
                    t.EndDate,
                })
                .ToListAsync(ct);

            return raw.Select(t => new ExpiringTicketSummary(
                    t.TicketId,
                    t.TicketCode,
                    t.CustomerName,
                    t.ApartmentCode,
                    t.PhoneNumber,
                    t.RegisteredLicensePlate,
                    t.EndDate,
                    Math.Max(0, (int)Math.Ceiling((t.EndDate - nowUtc).TotalDays))))
                .ToList();
        }, ct);

        var overdueTask = Task.Run(async () =>
        {
            var nowUtc = DateTime.UtcNow;
            var cutoffUtc = nowUtc.AddHours(-OverdueSessionHours);
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var raw = await db.ParkingSessions.AsNoTracking()
                .Where(s => s.Status == SessionStatus.Active && s.CheckInTime <= cutoffUtc)
                .OrderBy(s => s.CheckInTime)
                .Take(AlertItemLimit)
                .Select(s => new
                {
                    s.SessionId,
                    s.TicketCode,
                    s.LicensePlate,
                    VehicleTypeName = s.VehicleType != null ? s.VehicleType.TypeName : string.Empty,
                    SlotCode = s.Slot != null ? s.Slot.SlotCode : null,
                    s.CheckInTime,
                })
                .ToListAsync(ct);

            return raw.Select(s => new OverdueSessionAlert(
                    s.SessionId,
                    s.TicketCode,
                    s.LicensePlate,
                    s.VehicleTypeName,
                    s.SlotCode,
                    s.CheckInTime,
                    Math.Max(OverdueSessionHours, (int)Math.Floor((nowUtc - s.CheckInTime).TotalHours))))
                .ToList();
        }, ct);

        var shiftAlertTask = Task.Run(async () =>
        {
            var nowUtc = DateTime.UtcNow;
            var openCutoffUtc = nowUtc.AddHours(-LongOpenShiftHours);
            var recentWindowUtc = nowUtc.AddDays(-14);
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var raw = await db.Shifts.AsNoTracking()
                .Where(s =>
                    (s.Status == ShiftStatus.Active && s.OpenedAt <= openCutoffUtc)
                    || (s.Status != ShiftStatus.Active
                        && s.Status != ShiftStatus.Reviewed
                        && s.Difference != null
                        && s.Difference != 0m
                        && s.OpenedAt >= recentWindowUtc))
                .OrderByDescending(s => s.OpenedAt)
                .Take(AlertItemLimit)
                .Select(s => new
                {
                    s.ShiftId,
                    s.ShiftCode,
                    OpenedBy = s.OpenedByUser != null ? s.OpenedByUser.FullName : string.Empty,
                    s.OpenedAt,
                    s.ClosedAt,
                    s.Status,
                    s.Difference,
                })
                .ToListAsync(ct);

            return raw.Select(s => new ShiftDiscrepancyAlert(
                    s.ShiftId,
                    string.IsNullOrWhiteSpace(s.ShiftCode) ? $"CA-#{s.ShiftId}" : s.ShiftCode,
                    s.OpenedBy,
                    s.OpenedAt,
                    s.ClosedAt,
                    s.Status,
                    s.Difference,
                    s.Status == ShiftStatus.Active ? Math.Max(1, (int)Math.Floor((nowUtc - s.OpenedAt).TotalHours)) : null))
                .ToList();
        }, ct);

        await Task.WhenAll(overviewTask, trendsTask, recentTask, expiringTask, overdueTask, shiftAlertTask);

        var trends = trendsTask.Result;
        return new DashboardData(
            overviewTask.Result,
            recentTask.Result,
            trends.HourlyTrafficToday,
            trends.RevenueLast7Days,
            expiringTask.Result,
            overdueTask.Result,
            shiftAlertTask.Result);
    }

    public async Task<IReadOnlyList<MapZone>> GetParkingMapAsync(CancellationToken ct)
    {
        await guard.DemandAsync(Permissions.ParkingView, "ParkingZone", null, ct);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var zones = await db.ParkingZones.AsNoTracking()
            .OrderBy(z => z.ZoneCode)
            .Select(z => new
            {
                z.ZoneId,
                z.ZoneCode,
                z.ZoneName,
                z.Audience,
                VehicleTypeName = z.VehicleType != null ? z.VehicleType.TypeName : null,
                Slots = z.Slots
                    .OrderBy(s => s.SlotCode)
                    .Select(s => new MapSlot(s.SlotId, s.SlotCode, s.Status, s.CurrentLicensePlate))
                    .ToList(),
            })
            .AsSplitQuery()
            .ToListAsync(ct);

        return zones.Select(z => new MapZone(
                z.ZoneId,
                z.ZoneCode,
                z.ZoneName,
                z.Audience,
                z.VehicleTypeName,
                z.Slots.Count(s => s.Status == SlotStatus.Available),
                z.Slots.Count(s => s.Status == SlotStatus.Occupied),
                z.Slots.Count(s => s.Status == SlotStatus.Maintenance),
                z.Slots))
            .ToList();
    }

    /// <summary>Sự cố (IncidentService tự kiểm quyền); web quản trị yêu cầu thêm Incident.Manage.</summary>
    public async Task<IReadOnlyList<IncidentInfo>> GetIncidentsAsync(CancellationToken ct)
    {
        await guard.DemandAsync(Permissions.IncidentManage, "Incident", null, ct);
        return await incidents.GetIncidentsAsync(ct);
    }
}

using Microsoft.EntityFrameworkCore;
using SmartPS.Constants;
using SmartPS.Data;
using SmartPS.Models.Parking;
using SmartPS.Models.Reports;
using SmartPS.Services.Authorization;
using SmartPS.Services.Incidents;
using SmartPS.Services.Reports;
using SmartPS.Web.Application.Features.Admin.Sessions;

namespace SmartPS.Web.Application.Features.Admin.Operations;

public sealed record DashboardData(OverviewSnapshot Overview, IReadOnlyList<SessionListItem> RecentSessions);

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

    public async Task<DashboardData> GetDashboardAsync(CancellationToken ct)
    {
        await guard.DemandAsync(Permissions.ParkingView, "Overview", null, ct);
        var overview = await reports.GetOverviewSnapshotAsync(ct);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var recent = await db.ParkingSessions.AsNoTracking()
            .OrderByDescending(s => s.CheckOutTime ?? s.CheckInTime)
            .Take(RecentSessionCount)
            .Select(SessionQueries.ListItem)
            .ToListAsync(ct);

        return new DashboardData(overview, recent);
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

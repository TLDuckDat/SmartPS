using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SmartPS.Data;
using SmartPS.Models.Parking;
using SmartPS.Models.Portal;

namespace SmartPS.Web.Api.Realtime;

/// <summary>
/// Theo dõi biến động dữ liệu vận hành trong SQL Server (kể cả thay đổi ghi trực tiếp từ ứng dụng Desktop)
/// bằng truy vấn watermark siêu nhẹ và đẩy sự kiện qua SignalR xuống các tab Web Admin đang mở.
/// Khi không có kết nối SignalR nào, bỏ qua hoàn toàn để không tạo tải lên DB.
/// </summary>
internal sealed partial class OperationsChangeMonitor(
    IServiceScopeFactory scopes,
    IHubContext<OperationsHub> hub,
    OperationsHubTracker tracker,
    IOptions<RealtimeOptions> options,
    TimeProvider clock,
    ILogger<OperationsChangeMonitor> logger) : BackgroundService
{
    private ParkingWatermark? _lastParking;
    private RegistrationWatermark? _lastRegistration;

    private readonly record struct ParkingWatermark(
        int TotalSessions,
        int ActiveSessions,
        int MaxSessionId,
        DateTime? MaxCheckOutUtc,
        int OccupiedSlots,
        int AvailableSlots,
        int MaintenanceSlots);

    private readonly record struct RegistrationWatermark(
        int PendingCount,
        DateTime? MaxUpdatedAtUtc);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        var seconds = Math.Clamp(options.Value.PollIntervalSeconds, 1, 60);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(seconds), clock);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            if (tracker.ActiveConnections <= 0)
            {
                // Reset mốc để lần tới có người mở lại không bắn tín hiệu giả
                _lastParking = null;
                _lastRegistration = null;
                continue;
            }

            try
            {
                await CheckAndBroadcastAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogMonitorFailed(logger, ex);
            }
        }
    }

    private async Task CheckAndBroadcastAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var dbFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<SmartPsDbContext>>();
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var sessionAgg = await db.ParkingSessions.AsNoTracking()
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Total = g.Count(),
                Active = g.Count(s => s.Status == SessionStatus.Active),
                MaxId = g.Max(s => (int?)s.SessionId) ?? 0,
                MaxCheckOut = g.Max(s => s.CheckOutTime),
            })
            .FirstOrDefaultAsync(ct);

        var slotAgg = await db.ParkingSlots.AsNoTracking()
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Occupied = g.Count(s => s.Status == SlotStatus.Occupied),
                Available = g.Count(s => s.Status == SlotStatus.Available),
                Maintenance = g.Count(s => s.Status == SlotStatus.Maintenance),
            })
            .FirstOrDefaultAsync(ct);

        var currentParking = new ParkingWatermark(
            sessionAgg?.Total ?? 0,
            sessionAgg?.Active ?? 0,
            sessionAgg?.MaxId ?? 0,
            sessionAgg?.MaxCheckOut,
            slotAgg?.Occupied ?? 0,
            slotAgg?.Available ?? 0,
            slotAgg?.Maintenance ?? 0);

        if (_lastParking is { } prevParking && prevParking != currentParking)
        {
            await hub.Clients.All.SendAsync(
                OperationsHubEvents.ParkingUpdated,
                new { timestampUtc = clock.GetUtcNow().UtcDateTime },
                ct);
        }

        _lastParking = currentParking;

        var regAgg = await db.RegistrationRequests.AsNoTracking()
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Pending = g.Count(r => r.Status == RegistrationStatus.Submitted || r.Status == RegistrationStatus.UnderReview),
                MaxUpdated = g.Max(r => (DateTime?)r.UpdatedAt),
            })
            .FirstOrDefaultAsync(ct);

        var currentRegistration = new RegistrationWatermark(
            regAgg?.Pending ?? 0,
            regAgg?.MaxUpdated);

        if (_lastRegistration is { } prevReg && prevReg != currentRegistration)
        {
            await hub.Clients.All.SendAsync(
                OperationsHubEvents.RegistrationsUpdated,
                new { timestampUtc = clock.GetUtcNow().UtcDateTime },
                ct);
        }

        _lastRegistration = currentRegistration;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Operations realtime monitor check failed.")]
    private static partial void LogMonitorFailed(ILogger logger, Exception exception);
}

using Microsoft.EntityFrameworkCore;
using SmartPS.Constants;
using SmartPS.Data;
using SmartPS.Models.Incidents;
using SmartPS.Models.Parking;
using SmartPS.Models.Reports;
using SmartPS.Models.Shifts;
using SmartPS.Services.Authorization;
using SmartPS.Services.Parking;

namespace SmartPS.Services.Reports;

/// <summary>
/// Report queries. SQL filters and groups in SQL Server (no row cap); Vietnam-day bucketing and every metric rule run in
/// the pure <see cref="ReportAggregator"/> over the small aggregate sets.
/// </summary>
public sealed class ReportService : IReportService
{
    private const string EntityType = "Report";

    private readonly IDbContextFactory<SmartPsDbContext> _contextFactory;
    private readonly IAuthorizationGuard _guard;
    private readonly TimeProvider _timeProvider;

    public ReportService(IDbContextFactory<SmartPsDbContext> contextFactory, IAuthorizationGuard guard, TimeProvider? timeProvider = null)
    {
        _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
        _guard = guard ?? throw new ArgumentNullException(nameof(guard));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<ReportFilterOptions> GetFilterOptionsAsync(CancellationToken cancellationToken = default)
    {
        var typesTask = Task.Run(async () =>
        {
            await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            return await LoadVehicleTypesAsync(db, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

        var zonesTask = Task.Run(async () =>
        {
            await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            return await db.ParkingZones.AsNoTracking()
                .OrderBy(z => z.ZoneCode).ThenBy(z => z.ZoneId)
                .Select(z => new LookupItem(z.ZoneId, z.ZoneName))
                .ToListAsync(cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

        var staffTask = Task.Run(async () =>
        {
            await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            return await db.Users.AsNoTracking()
                .Where(u => u.IsActive)
                .OrderBy(u => u.FullName)
                .Select(u => new LookupItem(u.UserId, u.FullName))
                .ToListAsync(cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

        var shiftsTask = Task.Run(async () =>
        {
            await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            var shifts = await db.Shifts.AsNoTracking()
                .OrderByDescending(s => s.ShiftId)
                .Take(50)
                .Select(s => new { s.ShiftId, s.ShiftCode, Name = s.OpenedByUser != null ? s.OpenedByUser.FullName : "N/A" })
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            return shifts
                .Select(s => new LookupItem(s.ShiftId, $"{(string.IsNullOrWhiteSpace(s.ShiftCode) ? $"CA-#{s.ShiftId}" : s.ShiftCode)} - {s.Name}"))
                .ToList();
        }, cancellationToken);

        await Task.WhenAll(typesTask, zonesTask, staffTask, shiftsTask).ConfigureAwait(false);
        return new ReportFilterOptions(typesTask.Result, zonesTask.Result, staffTask.Result, shiftsTask.Result);
    }

    public async Task<ReportResult> GetReportAsync(ReportFilter filter, CancellationToken cancellationToken = default)
    {
        ValidateRange(filter);
        await _guard.DemandAsync(Permissions.ReportView, EntityType, filter.Range.Key, cancellationToken).ConfigureAwait(false);

        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var previousRange = ReportPeriodCalculator.PreviousOf(filter.Range);
        var (fromUtc, toUtc) = ReportPeriodCalculator.ToUtcRange(filter.Range);

        // Bước 1: lấy capacity nhanh rồi chạy song song các nhóm truy vấn trên nhiều DbContext riêng biệt
        int capacity;
        await using (var capDb = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false))
        {
            capacity = await ScalarAsync(capDb, ReportSql.Capacity, fromUtc, toUtc, filter, cancellationToken).ConfigureAwait(false);
        }

        var currentTask = Task.Run(async () =>
        {
            await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            return await LoadPeriodAsync(db, filter, filter.Range, capacity, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

        var previousTask = Task.Run(async () =>
        {
            await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            return await LoadPeriodAsync(db, filter, previousRange, capacity, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

        var breakdownTask = Task.Run(async () =>
        {
            await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            var activeNow = await ScalarAsync(db, ReportSql.ActiveNow, fromUtc, toUtc, filter, cancellationToken).ConfigureAwait(false);
            var vehicleTypes = await LoadVehicleTypesAsync(db, cancellationToken).ConfigureAwait(false);
            var checkOutsByType = await QueryAsync<TypeCheckOutRow>(db, ReportSql.CheckOutsByType, fromUtc, toUtc, filter, cancellationToken).ConfigureAwait(false);
            var revenueByType = await QueryAsync<TypeAmountRow>(db, ReportSql.FinancialsByType, fromUtc, toUtc, filter, cancellationToken).ConfigureAwait(false);
            return (activeNow, vehicleTypes, checkOutsByType, revenueByType);
        }, cancellationToken);

        var zonesAndPlatesTask = Task.Run(async () =>
        {
            await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            var zoneSlots = await QueryAsync<ZoneSlotsRow>(db, ReportSql.SlotsPerZone, fromUtc, toUtc, filter, cancellationToken).ConfigureAwait(false);
            var zoneActive = await QueryAsync<ZoneCountRow>(db, ReportSql.ActivePerZone, fromUtc, toUtc, filter, cancellationToken).ConfigureAwait(false);
            var plates = await QueryAsync<TopPlateSqlRow>(db, ReportSql.TopPlates, fromUtc, toUtc, filter, cancellationToken).ConfigureAwait(false);
            var shifts = await LoadShiftsAsync(db, fromUtc, toUtc, filter, cancellationToken).ConfigureAwait(false);
            return (zoneSlots, zoneActive, plates, shifts);
        }, cancellationToken);

        await Task.WhenAll(currentTask, previousTask, breakdownTask, zonesAndPlatesTask).ConfigureAwait(false);

        var current = currentTask.Result;
        var previous = previousTask.Result;
        var (activeNow, vehicleTypes, checkOutsByType, revenueByType) = breakdownTask.Result;
        var (zoneSlots, zoneActive, plates, shifts) = zonesAndPlatesTask.Result;

        var currentSummary = ReportAggregator.Summarize(current, nowUtc);
        var previousSummary = ReportAggregator.Summarize(previous, nowUtc);

        var activeByZone = zoneActive.ToDictionary(z => z.ZoneId, z => z.Count);
        var zones = zoneSlots
            .Select(z => new ZoneOccupancyRow(z.ZoneId, z.ZoneName, activeByZone.GetValueOrDefault(z.ZoneId), z.Count))
            .ToList();

        var topPlates = plates
            .Select((p, index) => new TopPlateRow(index + 1, p.LicensePlate, p.Visits, AsUtc(p.LastCheckIn)))
            .ToList();

        var byTypeRevenue = revenueByType.Select(r => new VehicleRevenue(r.VehicleTypeId, r.Amount)).ToList();
        var byTypeCheckOuts = checkOutsByType.Select(r => new VehicleCheckOutStat(r.VehicleTypeId, r.Count, r.DurationSeconds)).ToList();

        return new ReportResult(
            filter,
            previousRange,
            nowUtc,
            ReportAggregator.BuildKpis(currentSummary, previousSummary, activeNow),
            ReportAggregator.BuildDaily(current),
            ReportAggregator.BuildHourly(current),
            shifts,
            ReportAggregator.BuildVehicleTypes(vehicleTypes, current.GroupVehicleCounts, byTypeCheckOuts, byTypeRevenue),
            topPlates,
            zones,
            currentSummary.Groups);
    }

    public async Task<SessionDetailPage> GetSessionDetailsAsync(
        ReportFilter filter, int maxRows = ReportLimits.MaxExportSessionRows, CancellationToken cancellationToken = default)
    {
        ValidateRange(filter);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxRows);
        await _guard.DemandAsync(Permissions.ReportExport, EntityType, filter.Range.Key, cancellationToken);

        var (fromUtc, toUtc) = ReportPeriodCalculator.ToUtcRange(filter.Range);
        await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken);

        var query = db.ParkingSessions.AsNoTracking()
            .Where(s => s.Status != SessionStatus.Cancelled && s.CheckInTime >= fromUtc && s.CheckInTime < toUtc);
        if (filter.VehicleTypeId is { } vehicleTypeId)
        {
            query = query.Where(s => s.VehicleTypeId == vehicleTypeId);
        }

        if (filter.ZoneId is { } zoneId)
        {
            query = query.Where(s => s.Slot != null && s.Slot.ZoneId == zoneId);
        }

        if (filter.StaffUserId is { } staffUserId)
        {
            query = query.Where(s => (db.FinancialTransactions
                .Where(f => f.ParkingSessionId == s.SessionId && f.Type == FinancialTransactionType.ParkingFee)
                .Select(f => (int?)f.CreatedByUserId).FirstOrDefault() ?? s.CreatedByUserId) == staffUserId);
        }

        if (filter.PaymentMethod is { } paymentMethod)
        {
            query = query.Where(s => s.PaymentMethod == paymentMethod);
        }

        if (filter.ShiftId is { } shiftId)
        {
            query = query.Where(s => s.Payments.Any(p => p.ShiftId == shiftId) ||
                db.FinancialTransactions.Any(f => f.ParkingSessionId == s.SessionId &&
                    f.Type == FinancialTransactionType.ParkingFee && f.ShiftId == shiftId));
        }

        query = ReportCustomerGroupRules.Apply(query, filter.CustomerGroup);

        var total = await query.CountAsync(cancellationToken);
        var rows = await query
            .OrderBy(s => s.CheckInTime).ThenBy(s => s.SessionId)
            .Take(maxRows)
            .Select(s => new
            {
                s.SessionId,
                s.TicketCode,
                s.LicensePlate,
                VehicleTypeName = s.VehicleType != null ? s.VehicleType.TypeName : string.Empty,
                s.CustomerType,
                s.IsMonthlyPass,
                ZoneName = s.Slot != null && s.Slot.Zone != null ? s.Slot.Zone.ZoneName : null,
                SlotCode = s.Slot != null ? s.Slot.SlotCode : null,
                s.CheckInTime,
                s.CheckOutTime,
                s.Status,
                s.TotalFee,
                s.PaymentMethod
            })
            .ToListAsync(cancellationToken);

        var details = rows.Select(r => new SessionDetailRow(
                r.SessionId,
                r.TicketCode,
                r.LicensePlate,
                r.VehicleTypeName,
                ReportCustomerGroupRules.Classify(r.CustomerType, r.IsMonthlyPass),
                r.ZoneName,
                r.SlotCode,
                AsUtc(r.CheckInTime),
                r.CheckOutTime is null ? null : AsUtc(r.CheckOutTime.Value),
                r.CheckOutTime is null ? null : (r.CheckOutTime.Value - r.CheckInTime).TotalMinutes,
                r.Status,
                r.TotalFee,
                r.PaymentMethod))
            .ToList();

        return new SessionDetailPage(details, total, total > details.Count);
    }

    public async Task<OverviewSnapshot> GetOverviewSnapshotAsync(CancellationToken cancellationToken = default)
    {
        var todayVn = ReportPeriodCalculator.TodayVn(_timeProvider.GetUtcNow().UtcDateTime);
        var (fromUtc, toUtc) = ReportPeriodCalculator.ToUtcRange(new ReportDateRange(todayVn, todayVn));

        // Chạy song song các truy vấn độc lập trên từng DbContext riêng để giảm độ trễ mở Tổng quan
        var activeTask = Task.Run(async () =>
        {
            await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            return await db.ParkingSessions.AsNoTracking()
                .Where(s => s.Status == SessionStatus.Active)
                .Select(s => new { s.VehicleTypeId, s.CustomerType, s.IsMonthlyPass })
                .ToListAsync(cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

        var slotsTask = Task.Run(async () =>
        {
            await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            return await db.ParkingSlots.AsNoTracking()
                .GroupBy(s => s.Status)
                .Select(g => new { Status = g.Key, Count = g.Count() })
                .ToListAsync(cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

        var todayCountsTask = Task.Run(async () =>
        {
            await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            var checkIns = await db.ParkingSessions.AsNoTracking()
                .CountAsync(s => s.Status != SessionStatus.Cancelled && s.CheckInTime >= fromUtc && s.CheckInTime < toUtc, cancellationToken).ConfigureAwait(false);
            var checkOuts = await db.ParkingSessions.AsNoTracking()
                .CountAsync(s => s.Status == SessionStatus.Completed && s.CheckOutTime >= fromUtc && s.CheckOutTime < toUtc, cancellationToken).ConfigureAwait(false);
            return (checkIns, checkOuts);
        }, cancellationToken);

        var revenueTask = Task.Run(async () =>
        {
            await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            return await db.FinancialTransactions.AsNoTracking()
                .Where(f => f.CreatedAt >= fromUtc && f.CreatedAt < toUtc
                            && (f.Type == FinancialTransactionType.ParkingFee
                                || f.Type == FinancialTransactionType.MonthlyTicketFee
                                || f.Type == FinancialTransactionType.Refund
                                || f.Type == FinancialTransactionType.Adjustment))
                .SumAsync(f => (decimal?)f.Amount, cancellationToken).ConfigureAwait(false) ?? 0m;
        }, cancellationToken);

        var typesTask = Task.Run(async () =>
        {
            await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            return await LoadVehicleTypesAsync(db, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

        await Task.WhenAll(activeTask, slotsTask, todayCountsTask, revenueTask, typesTask).ConfigureAwait(false);

        var active = activeTask.Result;
        var slotsByStatus = slotsTask.Result;
        var (checkIns, checkOuts) = todayCountsTask.Result;
        var revenue = revenueTask.Result;
        var types = typesTask.Result;

        var physicalTotal = slotsByStatus.Sum(s => s.Count);
        var availableSlots = slotsByStatus.Where(s => s.Status == SlotStatus.Available).Sum(s => s.Count);
        var maintenanceSlots = slotsByStatus.Where(s => s.Status == SlotStatus.Maintenance).Sum(s => s.Count);

        var capacity = ParkingCapacityCalculator.Compute(physicalTotal, availableSlots, maintenanceSlots, active.Count);

        var parkedByType = types
            .Select(t => new VehicleTypeCount(t.Id, t.Name, active.Count(a => a.VehicleTypeId == t.Id)))
            .ToList();

        var residents = active.Count(a => ReportCustomerGroupRules.Classify(a.CustomerType, a.IsMonthlyPass) == ReportCustomerGroup.Resident);
        var monthly = active.Count(a => ReportCustomerGroupRules.Classify(a.CustomerType, a.IsMonthlyPass) == ReportCustomerGroup.MonthlyPass);
        var visitors = active.Count - residents - monthly;

        return new OverviewSnapshot(
            todayVn,
            capacity.UsableSlots,
            capacity.AvailableSlots,
            capacity.MaintenanceSlots,
            capacity.OccupiedNow,
            capacity.OccupancyPercent,
            checkIns,
            checkOuts,
            revenue,
            parkedByType,
            residents,
            monthly,
            visitors);
    }

    public async Task<OverviewTrends> GetOverviewTrendsAsync(CancellationToken cancellationToken = default)
    {
        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var todayVn = ReportPeriodCalculator.TodayVn(nowUtc);
        var (todayFromUtc, todayToUtc) = ReportPeriodCalculator.ToUtcRange(new ReportDateRange(todayVn, todayVn));
        var start7DaysVn = todayVn.AddDays(-6);
        var (revFromUtc, revToUtc) = ReportPeriodCalculator.ToUtcRange(new ReportDateRange(start7DaysVn, todayVn));

        var hourlyTask = Task.Run(async () =>
        {
            await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            var checkInTimes = await db.ParkingSessions.AsNoTracking()
                .Where(s => s.Status != SessionStatus.Cancelled && s.CheckInTime >= todayFromUtc && s.CheckInTime < todayToUtc)
                .Select(s => s.CheckInTime)
                .ToListAsync(cancellationToken).ConfigureAwait(false);
            var checkOutTimes = await db.ParkingSessions.AsNoTracking()
                .Where(s => s.Status == SessionStatus.Completed && s.CheckOutTime >= todayFromUtc && s.CheckOutTime < todayToUtc)
                .Select(s => s.CheckOutTime!.Value)
                .ToListAsync(cancellationToken).ConfigureAwait(false);

            var inByHour = new int[24];
            var outByHour = new int[24];
            foreach (var t in checkInTimes) inByHour[t.AddHours(7).Hour]++;
            foreach (var t in checkOutTimes) outByHour[t.AddHours(7).Hour]++;

            var list = new List<OverviewHourlyPoint>(24);
            for (var h = 0; h < 24; h++)
                list.Add(new OverviewHourlyPoint(h, inByHour[h], outByHour[h]));
            return (IReadOnlyList<OverviewHourlyPoint>)list;
        }, cancellationToken);

        var rev7Task = Task.Run(async () =>
        {
            await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            var rows = await db.FinancialTransactions.AsNoTracking()
                .Where(f => f.CreatedAt >= revFromUtc && f.CreatedAt < revToUtc
                            && (f.Type == FinancialTransactionType.ParkingFee
                                || f.Type == FinancialTransactionType.MonthlyTicketFee
                                || f.Type == FinancialTransactionType.Refund
                                || f.Type == FinancialTransactionType.Adjustment))
                .Select(f => new { f.CreatedAt, f.Amount })
                .ToListAsync(cancellationToken).ConfigureAwait(false);

            var totals = new Dictionary<DateOnly, decimal>();
            foreach (var r in rows)
            {
                var d = DateOnly.FromDateTime(r.CreatedAt.AddHours(7));
                totals[d] = totals.GetValueOrDefault(d) + r.Amount;
            }

            var list = new List<OverviewDailyRevenuePoint>(7);
            for (var i = 0; i < 7; i++)
            {
                var d = start7DaysVn.AddDays(i);
                list.Add(new OverviewDailyRevenuePoint(d, totals.GetValueOrDefault(d)));
            }
            return (IReadOnlyList<OverviewDailyRevenuePoint>)list;
        }, cancellationToken);

        var alertsTask = Task.Run(async () =>
        {
            await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
            var thresholdHours = await db.ParkingSettings.AsNoTracking()
                .Select(s => (int?)s.OverstayThresholdHours)
                .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false) ?? 48;
            var overstayCutoff = nowUtc.AddHours(-Math.Max(1, thresholdHours));
            var expireCutoff = nowUtc.AddDays(15);

            var expiring = await db.MonthlyTickets.AsNoTracking()
                .CountAsync(t => t.Status == MonthlyTicketStatus.Active && t.EndDate > nowUtc && t.EndDate <= expireCutoff, cancellationToken).ConfigureAwait(false);
            var overstay = await db.ParkingSessions.AsNoTracking()
                .CountAsync(s => s.Status == SessionStatus.Active && s.CheckInTime <= overstayCutoff, cancellationToken).ConfigureAwait(false);
            var incidents = await db.Incidents.AsNoTracking()
                .CountAsync(i => i.Status == IncidentStatus.Open, cancellationToken).ConfigureAwait(false);
            return (expiring, overstay, incidents);
        }, cancellationToken);

        await Task.WhenAll(hourlyTask, rev7Task, alertsTask).ConfigureAwait(false);
        var (expiringCount, overstayCount, incidentsCount) = alertsTask.Result;

        return new OverviewTrends(
            hourlyTask.Result,
            rev7Task.Result,
            expiringCount,
            overstayCount,
            incidentsCount);
    }

    public async Task<IReadOnlyList<ParkingSession>> GetRecentSessionsAsync(int count = 15, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        await using var db = await _contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.ParkingSessions.AsNoTracking()
            .Include(s => s.VehicleType)
            .Include(s => s.Slot)
            .OrderByDescending(s => s.CheckInTime).ThenByDescending(s => s.SessionId)
            .Take(count)
            .ToListAsync(cancellationToken);
    }

    private void ValidateRange(ReportFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var validation = ReportPeriodCalculator.Validate(filter.Range.FromVn, filter.Range.ToVn, ReportPeriodCalculator.TodayVn(_timeProvider.GetUtcNow().UtcDateTime));
        if (validation != ReportRangeValidation.Valid)
        {
            throw new ArgumentException($"Invalid report range: {validation}.", nameof(filter));
        }
    }

    private static DateTime AsUtc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static Task<List<T>> QueryAsync<T>(
        SmartPsDbContext db, string sql, DateTime fromUtc, DateTime toUtc, ReportFilter filter, CancellationToken ct)
        => db.Database.SqlQueryRaw<T>(sql, ReportSqlParameters.Create(fromUtc, toUtc, filter)).ToListAsync(ct);

    private static async Task<int> ScalarAsync(
        SmartPsDbContext db, string sql, DateTime fromUtc, DateTime toUtc, ReportFilter filter, CancellationToken ct)
    {
        var rows = await QueryAsync<ScalarIntRow>(db, sql, fromUtc, toUtc, filter, ct);
        return rows.Count == 0 ? 0 : rows[0].Value;
    }

    private static async Task<List<LookupItem>> LoadVehicleTypesAsync(SmartPsDbContext db, CancellationToken ct)
        => await db.VehicleTypes.AsNoTracking()
            .OrderBy(v => v.VehicleTypeId)
            .Select(v => new LookupItem(v.VehicleTypeId, v.TypeName))
            .ToListAsync(ct);

    private static async Task<PeriodRawData> LoadPeriodAsync(
        SmartPsDbContext db, ReportFilter filter, ReportDateRange range, int capacity, CancellationToken ct)
    {
        var (fromUtc, toUtc) = ReportPeriodCalculator.ToUtcRange(range);

        var ins = await QueryAsync<CheckInHourRow>(db, ReportSql.CheckInsByHour, fromUtc, toUtc, filter, ct);
        var outs = await QueryAsync<CheckOutHourRow>(db, ReportSql.CheckOutsByHour, fromUtc, toUtc, filter, ct);
        var groups = await QueryAsync<TypeGroupRow>(db, ReportSql.CheckInsByTypeAndGroup, fromUtc, toUtc, filter, ct);
        var money = await QueryAsync<FinancialDayRow>(db, ReportSql.FinancialsByDay, fromUtc, toUtc, filter, ct);
        var initial = await ScalarAsync(db, ReportSql.InitialOccupancy, fromUtc, toUtc, filter, ct);

        var hours = new Dictionary<DateTime, HourBucket>();
        foreach (var row in ins)
        {
            var hour = AsUtc(row.HourUtc);
            hours[hour] = new HourBucket(hour, row.Count, 0, 0, 0);
        }

        foreach (var row in outs)
        {
            var hour = AsUtc(row.HourUtc);
            hours[hour] = hours.TryGetValue(hour, out var existing)
                ? existing with { CheckOuts = row.Count, FreeCheckOuts = row.FreeCount, CheckOutDurationSeconds = row.DurationSeconds }
                : new HourBucket(hour, 0, row.Count, row.FreeCount, row.DurationSeconds);
        }

        return new PeriodRawData(
            range,
            hours.Values.OrderBy(h => h.HourUtc).ToList(),
            money.Select(m => new FinancialDayBucket(m.DayVn, (FinancialTransactionType)m.Type, (PaymentMethod)m.Method, m.Amount)).ToList(),
            groups.Select(g => new GroupVehicleCount(g.VehicleTypeId, (ReportCustomerGroup)g.Group, g.Count)).ToList(),
            initial,
            capacity);
    }

    private static async Task<List<ShiftReportRow>> LoadShiftsAsync(SmartPsDbContext db, DateTime fromUtc, DateTime toUtc, ReportFilter filter, CancellationToken ct)
    {
        var query = db.Shifts.AsNoTracking()
            .Where(s => (s.ClosedAt == null || s.ClosedAt >= fromUtc) && s.OpenedAt < toUtc);

        if (filter.ShiftId.HasValue)
            query = query.Where(s => s.ShiftId == filter.ShiftId.Value);
        if (filter.StaffUserId.HasValue)
            query = query.Where(s => s.OpenedByUserId == filter.StaffUserId.Value);

        var rows = await query
            .OrderBy(s => s.OpenedAt).ThenBy(s => s.ShiftId)
            .Select(s => new
            {
                s.ShiftId,
                s.ShiftCode,
                OpenedByName = s.OpenedByUser != null ? s.OpenedByUser.FullName : string.Empty,
                s.OpenedAt,
                s.ClosedAt,
                s.BeginningCash,
                s.ExpectedCash,
                s.ActualCash,
                s.Difference,
                s.Status
            })
            .ToListAsync(ct);

        return rows.Select(r => new ShiftReportRow(
                r.ShiftId,
                r.OpenedByName,
                AsUtc(r.OpenedAt),
                r.ClosedAt is null ? null : AsUtc(r.ClosedAt.Value),
                r.BeginningCash,
                r.ExpectedCash,
                r.ActualCash,
                r.Difference,
                r.Status,
                r.ShiftCode))
            .ToList();
    }
}

namespace SmartPS.Models.Reports;

public sealed record VehicleTypeCount(int VehicleTypeId, string Name, int Count);

public sealed record OverviewHourlyPoint(int Hour, int CheckIns, int CheckOuts);

public sealed record OverviewDailyRevenuePoint(DateOnly DateVn, decimal NetRevenue);

public sealed record OverviewTrends(
    IReadOnlyList<OverviewHourlyPoint> HourlyTrafficToday,
    IReadOnlyList<OverviewDailyRevenuePoint> RevenueLast7Days,
    int ExpiringTickets15Days,
    int OverstayVehiclesCount,
    int ActiveIncidentsCount)
{
    public static OverviewTrends Empty { get; } = new(
        Array.Empty<OverviewHourlyPoint>(),
        Array.Empty<OverviewDailyRevenuePoint>(),
        0,
        0,
        0);
}

public sealed record OverviewSnapshot(
    DateOnly TodayVn, int TotalSlots, int AvailableSlots, int MaintenanceSlots, int OccupiedNow, double OccupancyPercent,
    int TodayCheckIns, int TodayCheckOuts, decimal TodayNetRevenue, IReadOnlyList<VehicleTypeCount> ParkedByVehicleType,
    int ParkedResidents, int ParkedMonthlyPass, int ParkedVisitors)
{
    /// <summary>Tổng số ô vật lý (bao gồm cả ô đang bảo trì).</summary>
    public int PhysicalTotalSlots => TotalSlots + MaintenanceSlots;
}

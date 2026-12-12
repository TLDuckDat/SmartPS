using Microsoft.EntityFrameworkCore;
using SmartPS.Data;
using SmartPS.Models.Parking;

namespace SmartPS.Services.Parking;

/// <summary>
/// Nguồn tính sức chứa bãi xe duy nhất dùng chung giữa Desktop (Tổng quan, Sơ đồ bãi),
/// Quản trị Web và Cổng khách hàng.
/// Quy ước: Sức chứa khả dụng (<see cref="UsableSlots"/>) = Tổng ô vật lý trừ ô đang bảo trì;
/// Tỉ lệ lấp đầy tính trên <see cref="UsableSlots"/> để khớp tuyệt đối:
/// Đang gửi + Còn trống = Sức chứa khả dụng (khi trạng thái ô đồng bộ với phiên gửi).
/// </summary>
public readonly record struct ParkingCapacitySummary(
    int PhysicalTotalSlots,
    int UsableSlots,
    int AvailableSlots,
    int MaintenanceSlots,
    int OccupiedNow,
    double OccupancyPercent);

public static class ParkingCapacityCalculator
{
    public static ParkingCapacitySummary Compute(
        int physicalTotalSlots,
        int availableSlots,
        int maintenanceSlots,
        int occupiedNow)
    {
        var usableSlots = Math.Max(0, physicalTotalSlots - maintenanceSlots);
        var occupancyPercent = usableSlots == 0
            ? 0d
            : Math.Round(occupiedNow * 100.0 / usableSlots, 1);

        return new ParkingCapacitySummary(
            PhysicalTotalSlots: physicalTotalSlots,
            UsableSlots: usableSlots,
            AvailableSlots: availableSlots,
            MaintenanceSlots: maintenanceSlots,
            OccupiedNow: occupiedNow,
            OccupancyPercent: occupancyPercent);
    }

    /// <summary>
    /// Truy vấn sức chứa hiện tại từ bảng ParkingSlots theo quy ước thống nhất toàn hệ thống.
    /// </summary>
    public static async Task<ParkingCapacitySummary> GetLotCapacityAsync(
        SmartPsDbContext db,
        int occupiedNow,
        CancellationToken cancellationToken = default)
    {
        var slotsByStatus = await db.ParkingSlots.AsNoTracking()
            .GroupBy(s => s.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var physicalTotal = slotsByStatus.Sum(s => s.Count);
        var available = slotsByStatus.Where(s => s.Status == SlotStatus.Available).Sum(s => s.Count);
        var maintenance = slotsByStatus.Where(s => s.Status == SlotStatus.Maintenance).Sum(s => s.Count);

        return Compute(physicalTotal, available, maintenance, occupiedNow);
    }
}

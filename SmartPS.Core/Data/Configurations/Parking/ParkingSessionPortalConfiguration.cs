using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartPS.Models.Parking;

namespace SmartPS.Data.Configurations.Parking;

/// <summary>
/// Cấu hình bổ sung cho cổng khách hàng: lịch sử gửi xe của một khách (DATA-MODEL.md §4). Tách khỏi
/// ParkingSessionConfiguration để file của module hộ dân giữ nguyên như nhánh gốc.
/// </summary>
public class ParkingSessionPortalConfiguration : IEntityTypeConfiguration<ParkingSession>
{
    public void Configure(EntityTypeBuilder<ParkingSession> builder)
        => builder.HasIndex(x => new { x.CustomerId, x.CheckInTime });
}

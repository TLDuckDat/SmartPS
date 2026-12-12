using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartPS.Models.Parking;

namespace SmartPS.Data.Configurations.Parking;

/// <summary>Cấu hình bổ sung của báo cáo cho phiên gửi xe: các chỉ mục kết hợp tối ưu lọc theo trạng thái và ngày giờ.</summary>
public class ParkingSessionReportingConfiguration : IEntityTypeConfiguration<ParkingSession>
{
    public void Configure(EntityTypeBuilder<ParkingSession> builder)
    {
        builder.HasIndex(x => x.CheckOutTime);
        builder.HasIndex(x => new { x.Status, x.CheckInTime })
               .HasDatabaseName("IX_ParkingSessions_Status_CheckInTime");
        builder.HasIndex(x => new { x.Status, x.CheckOutTime })
               .HasDatabaseName("IX_ParkingSessions_Status_CheckOutTime");
        builder.HasIndex(x => new { x.CreatedByUserId, x.CheckInTime })
               .HasDatabaseName("IX_ParkingSessions_CreatedByUserId_CheckInTime");
    }
}

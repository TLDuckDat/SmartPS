using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartPS.Models.Parking;
using SmartPS.Models.Portal;

namespace SmartPS.Data.Configurations.Portal;

public class RegistrationRequestConfiguration : IEntityTypeConfiguration<RegistrationRequest>
{
    public void Configure(EntityTypeBuilder<RegistrationRequest> builder)
    {
        builder.ToTable("TicketRegistrationRequests");
        builder.HasKey(x => x.RequestId);

        builder.Property(x => x.RequestCode).HasMaxLength(20).IsUnicode(false).IsRequired();
        builder.HasIndex(x => x.RequestCode).IsUnique();
        builder.HasIndex(x => x.PublicId).IsUnique();
        builder.HasIndex(x => new { x.Status, x.SubmittedAt });
        builder.HasIndex(x => new { x.CustomerAccountId, x.SubmittedAt });
        builder.HasIndex(x => x.LicensePlate);

        builder.Property(x => x.ApplicantFullName).HasMaxLength(100);
        builder.Property(x => x.ApplicantPhone).HasMaxLength(15);
        builder.Property(x => x.IdentityCardEncrypted).HasMaxLength(512);
        builder.Property(x => x.IdentityCardHash).HasMaxLength(32).IsFixedLength();
        builder.Property(x => x.IdentityCardLast4).HasMaxLength(4).IsFixedLength().IsUnicode(false);
        builder.Property(x => x.ApartmentCode).HasMaxLength(20);
        builder.Property(x => x.LicensePlate).HasMaxLength(20).IsRequired();
        builder.Property(x => x.QuotedAmount).HasPrecision(18, 2);
        builder.Property(x => x.CustomerNote).HasMaxLength(500);
        builder.Property(x => x.ReviewNote).HasMaxLength(500);
        builder.Property(x => x.RejectReasonCode).HasMaxLength(50).IsUnicode(false);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne(x => x.CustomerAccount).WithMany().HasForeignKey(x => x.CustomerAccountId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(x => x.VehicleType).WithMany().HasForeignKey(x => x.VehicleTypeId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(x => x.ExistingTicket).WithMany().HasForeignKey(x => x.ExistingTicketId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(x => x.ReviewedByUser).WithMany().HasForeignKey(x => x.ReviewedByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<PricingPolicyVersion>().WithMany().HasForeignKey(x => x.PricingPolicyVersionId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Vehicle>().WithMany().HasForeignKey(x => x.VehicleId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<MonthlyTicket>().WithMany().HasForeignKey(x => x.ResultTicketId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class TicketPaymentConfiguration : IEntityTypeConfiguration<TicketPayment>
{
    public void Configure(EntityTypeBuilder<TicketPayment> builder)
    {
        builder.ToTable("TicketPayments");
        builder.HasKey(x => x.TicketPaymentId);

        builder.HasIndex(x => x.OrderCode).IsUnique();
        builder.HasIndex(x => x.RequestId);
        builder.Property(x => x.Amount).HasPrecision(18, 2);
        builder.Property(x => x.GatewayReference).HasMaxLength(100);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne(x => x.Request).WithMany().HasForeignKey(x => x.RequestId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(x => x.ConfirmedByUser).WithMany().HasForeignKey(x => x.ConfirmedByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SmartPS.Models.Shifts.Shift>().WithMany().HasForeignKey(x => x.ShiftId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>Cột nguồn vé (quầy/online) – cấu hình riêng để file của module vé tháng giữ nguyên.</summary>
public class MonthlyTicketOnlineConfiguration : IEntityTypeConfiguration<MonthlyTicket>
{
    public void Configure(EntityTypeBuilder<MonthlyTicket> builder)
    {

        builder.HasOne<RegistrationRequest>().WithMany().HasForeignKey(x => x.RegistrationRequestId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class MonthlyTicketHistoryOnlineConfiguration : IEntityTypeConfiguration<MonthlyTicketHistory>
{
    public void Configure(EntityTypeBuilder<MonthlyTicketHistory> builder)
        => builder.HasOne<CustomerAccount>().WithMany().HasForeignKey(x => x.PerformedByCustomerAccountId).OnDelete(DeleteBehavior.Restrict);
}

public class RegistrationAttachmentConfiguration : IEntityTypeConfiguration<RegistrationAttachment>
{
    public void Configure(EntityTypeBuilder<RegistrationAttachment> builder)
    {
        builder.ToTable("RegistrationAttachments");
        builder.HasKey(x => x.AttachmentId);

        builder.Property(x => x.StoredFileName).HasMaxLength(100).IsUnicode(false).IsRequired();
        builder.Property(x => x.ContentType).HasMaxLength(50).IsUnicode(false).IsRequired();
        builder.Property(x => x.Sha256).HasMaxLength(32).IsFixedLength().IsRequired();
        builder.HasIndex(x => x.RequestId);

        builder.HasOne(x => x.Request).WithMany().HasForeignKey(x => x.RequestId).OnDelete(DeleteBehavior.Cascade);
    }
}

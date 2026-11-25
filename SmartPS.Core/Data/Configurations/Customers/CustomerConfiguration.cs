using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartPS.Models.Parking;

namespace SmartPS.Data.Configurations.Customers;

public class CustomerConfiguration : IEntityTypeConfiguration<Customer>
{
    public void Configure(EntityTypeBuilder<Customer> builder)
    {
        builder.ToTable("Customers");

        builder.HasKey(x => x.CustomerId);

        builder.Property(x => x.FullName)
               .HasMaxLength(100)
               .IsRequired();

        builder.Property(x => x.PhoneNumber)
               .HasMaxLength(20)
               .IsRequired();

        builder.Property(x => x.Email)
               .HasMaxLength(100);

        // Cột cũ (dạng rõ) giữ tên "IdentityCard" để migration không mất dữ liệu; được mã hoá rồi xoá dần
        builder.Property(x => x.LegacyIdentityCard)
               .HasColumnName("IdentityCard")
               .HasMaxLength(30);

        builder.Property(x => x.IdentityCardEncrypted)
               .HasMaxLength(512);

        builder.Property(x => x.IdentityCardHash)
               .HasMaxLength(32)
               .IsFixedLength();

        builder.Property(x => x.IdentityCardLast4)
               .HasMaxLength(4)
               .IsUnicode(false);

        // Tìm theo số CCCD đầy đủ; không unique vì dữ liệu cũ có thể trùng giữa các hồ sơ
        builder.HasIndex(x => x.IdentityCardHash)
               .HasFilter("[IdentityCardHash] IS NOT NULL");

        builder.HasIndex(x => x.PhoneNumber);

        builder.Ignore(x => x.HasIdentityCard);

        builder.Property(x => x.Type)
               .IsRequired();

        builder.Property(x => x.CreatedAt)
               .IsRequired();

        builder.Property(x => x.IsActive)
               .HasDefaultValue(true);

        builder.Property(x => x.Notes)
               .HasMaxLength(500);

        builder.HasIndex(x => x.PhoneNumber);

        builder.HasOne(x => x.Household)
               .WithMany(h => h.Customers)
               .HasForeignKey(x => x.HouseholdId)
               .OnDelete(DeleteBehavior.SetNull);
    }
}


using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartPS.Models.Auth;

namespace SmartPS.Data.Configurations.Auth;

public class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("Users");

        builder.HasKey(x => x.UserId);

        builder.Property(x => x.Username)
               .HasMaxLength(50)
               .IsRequired();

        builder.Property(x => x.PasswordHash)
               .HasMaxLength(255)
               .IsRequired();

        builder.Property(x => x.FullName)
               .HasMaxLength(100)
               .IsRequired();

        builder.Property(x => x.PhoneNumber)
               .HasMaxLength(20);

        builder.Property(x => x.Email)
               .HasMaxLength(100);

        builder.Property(x => x.IsActive)
               .HasDefaultValue(true);

        builder.HasIndex(x => x.Username)
               .IsUnique();

        builder.Property(x => x.FailedLoginCount)
               .HasDefaultValue(0);

        builder.Property(x => x.LockoutLevel)
               .HasDefaultValue((byte)0);

        // Tài khoản cũ nhận stamp ngẫu nhiên khi nâng cấp DB
        builder.Property(x => x.SecurityStamp)
               .HasMaxLength(64)
               .IsRequired()
               .HasDefaultValueSql("CONVERT(nvarchar(64), REPLACE(CONVERT(nvarchar(36), NEWID()), N'-', N''))");

        builder.HasOne(x => x.Role)
               .WithMany(x => x.Users)
               .HasForeignKey(x => x.RoleId)
               .OnDelete(DeleteBehavior.Restrict);
    }
}


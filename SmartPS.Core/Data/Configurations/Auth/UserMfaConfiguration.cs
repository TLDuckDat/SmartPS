using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartPS.Models.Auth;

namespace SmartPS.Data.Configurations.Auth;

public class UserMfaConfiguration : IEntityTypeConfiguration<UserMfa>
{
    public void Configure(EntityTypeBuilder<UserMfa> builder)
    {
        builder.ToTable("UserMfa");

        builder.HasKey(x => x.UserId);

        builder.Property(x => x.SecretProtected)
               .HasMaxLength(1024)
               .IsRequired();

        builder.Property(x => x.RecoveryCodeHashes)
               .HasMaxLength(2048)
               .IsRequired();

        builder.HasOne(x => x.User)
               .WithOne(x => x.Mfa)
               .HasForeignKey<UserMfa>(x => x.UserId)
               .OnDelete(DeleteBehavior.Cascade);
    }
}

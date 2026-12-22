using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartPS.Models.Portal;

namespace SmartPS.Data.Configurations.Portal;

public class CustomerAccountConfiguration : IEntityTypeConfiguration<CustomerAccount>
{
    public void Configure(EntityTypeBuilder<CustomerAccount> builder)
    {
        builder.ToTable("CustomerAccounts");
        builder.HasKey(x => x.CustomerAccountId);

        builder.HasIndex(x => x.PublicId).IsUnique();
        builder.HasIndex(x => x.Email).IsUnique();

        // Mỗi hồ sơ khách chỉ liên kết với một tài khoản web
        builder.HasIndex(x => x.CustomerId).IsUnique().HasFilter("[CustomerId] IS NOT NULL");

        builder.Property(x => x.Email).HasMaxLength(254).IsRequired();
        builder.Property(x => x.DisplayName).HasMaxLength(100).IsRequired();
        builder.Property(x => x.ContactPhone).HasMaxLength(15).IsRequired();
        builder.Property(x => x.PasswordHash).HasMaxLength(100).IsRequired();
        builder.Property(x => x.SecurityStamp).HasMaxLength(64).IsRequired();
        builder.Property(x => x.PreferredLanguage).HasMaxLength(5).IsUnicode(false).IsRequired();
        builder.Property(x => x.ConsentVersion).HasMaxLength(20).IsRequired();
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne(x => x.Customer)
               .WithMany()
               .HasForeignKey(x => x.CustomerId)
               .OnDelete(DeleteBehavior.Restrict);
    }
}

public class VerificationCodeConfiguration : IEntityTypeConfiguration<VerificationCode>
{
    public void Configure(EntityTypeBuilder<VerificationCode> builder)
    {
        builder.ToTable("VerificationCodes");
        builder.HasKey(x => x.VerificationCodeId);

        builder.Property(x => x.Target).HasMaxLength(254).IsRequired();
        builder.Property(x => x.CodeHash).HasMaxLength(32).IsFixedLength().IsRequired();
        builder.Property(x => x.CreatedIp).HasMaxLength(45).IsUnicode(false);

        builder.HasIndex(x => new { x.Target, x.Purpose, x.CreatedAt });
    }
}

public class OutboundMessageConfiguration : IEntityTypeConfiguration<OutboundMessage>
{
    public void Configure(EntityTypeBuilder<OutboundMessage> builder)
    {
        builder.ToTable("OutboundMessages");
        builder.HasKey(x => x.OutboundMessageId);

        builder.Property(x => x.TemplateKey).HasMaxLength(64).IsUnicode(false).IsRequired();
        builder.Property(x => x.TargetMasked).HasMaxLength(254).IsRequired();
        builder.Property(x => x.Error).HasMaxLength(500);

        builder.HasIndex(x => x.CreatedAt);
    }
}

public class CustomerNotificationConfiguration : IEntityTypeConfiguration<CustomerNotification>
{
    public void Configure(EntityTypeBuilder<CustomerNotification> builder)
    {
        builder.ToTable("CustomerNotifications");
        builder.HasKey(x => x.NotificationId);

        builder.Property(x => x.Data).HasMaxLength(1000);

        builder.HasIndex(x => new { x.CustomerAccountId, x.CreatedAt });

        builder.HasOne(x => x.CustomerAccount)
               .WithMany()
               .HasForeignKey(x => x.CustomerAccountId)
               .OnDelete(DeleteBehavior.Cascade);
    }
}

public class ChatQuestionLogConfiguration : IEntityTypeConfiguration<ChatQuestionLog>
{
    public void Configure(EntityTypeBuilder<ChatQuestionLog> builder)
    {
        builder.ToTable("ChatQuestionLogs");
        builder.HasKey(x => x.ChatQuestionLogId);

        builder.Property(x => x.Language).HasMaxLength(2).IsUnicode(false).IsRequired();
        builder.Property(x => x.Question).HasMaxLength(300).IsRequired();
        builder.Property(x => x.Intent).HasMaxLength(40).IsUnicode(false).IsRequired();

        builder.HasIndex(x => x.AskedAt);
    }
}

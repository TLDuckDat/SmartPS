using Microsoft.EntityFrameworkCore;
using SmartPS.Models.Audit;
using SmartPS.Models.Auth;
using SmartPS.Models.Incidents;
using SmartPS.Models.Parking;
using SmartPS.Models.Payment;
using SmartPS.Models.Shifts;

namespace SmartPS.Data;

public class SmartPsDbContext : DbContext
{
    public SmartPsDbContext(DbContextOptions<SmartPsDbContext> options) : base(options) { }

    // Auth Tables
    public DbSet<User> Users => Set<User>();
    public DbSet<UserMfa> UserMfa => Set<UserMfa>();
    public DbSet<SmartPS.Models.Portal.CustomerAccount> CustomerAccounts => Set<SmartPS.Models.Portal.CustomerAccount>();
    public DbSet<SmartPS.Models.Portal.VerificationCode> VerificationCodes => Set<SmartPS.Models.Portal.VerificationCode>();
    public DbSet<SmartPS.Models.Portal.ChatQuestionLog> ChatQuestionLogs => Set<SmartPS.Models.Portal.ChatQuestionLog>();
    public DbSet<SmartPS.Models.Portal.OutboundMessage> OutboundMessages => Set<SmartPS.Models.Portal.OutboundMessage>();
    public DbSet<SmartPS.Models.Portal.CustomerNotification> CustomerNotifications => Set<SmartPS.Models.Portal.CustomerNotification>();
    public DbSet<SmartPS.Models.Portal.RegistrationRequest> RegistrationRequests => Set<SmartPS.Models.Portal.RegistrationRequest>();
    public DbSet<SmartPS.Models.Portal.TicketPayment> TicketPayments => Set<SmartPS.Models.Portal.TicketPayment>();
    public DbSet<SmartPS.Models.Portal.RegistrationAttachment> RegistrationAttachments => Set<SmartPS.Models.Portal.RegistrationAttachment>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();

    // Parking & Billing Tables
    public DbSet<VehicleType> VehicleTypes => Set<VehicleType>();
    public DbSet<ParkingZone> ParkingZones => Set<ParkingZone>();
    public DbSet<ParkingSlot> ParkingSlots => Set<ParkingSlot>();
    public DbSet<PricingRule> PricingRules => Set<PricingRule>();
    public DbSet<PricingPolicyVersion> PricingPolicyVersions => Set<PricingPolicyVersion>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<MonthlyTicket> MonthlyTickets => Set<MonthlyTicket>();
    public DbSet<MonthlyTicketHistory> MonthlyTicketHistories => Set<MonthlyTicketHistory>();
    public DbSet<Household> Households => Set<Household>();
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();
    public DbSet<BlacklistedVehicle> BlacklistedVehicles => Set<BlacklistedVehicle>();
    public DbSet<ParkingSettings> ParkingSettings => Set<ParkingSettings>();
    public DbSet<ParkingSession> ParkingSessions => Set<ParkingSession>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<PaymentTransaction> PaymentTransactions => Set<PaymentTransaction>();
    public DbSet<PaymentAttempt> PaymentAttempts => Set<PaymentAttempt>();
    public DbSet<PaymentWebhook> PaymentWebhooks => Set<PaymentWebhook>();
    public DbSet<Shift> Shifts => Set<Shift>();
    public DbSet<FinancialTransaction> FinancialTransactions => Set<FinancialTransaction>();

    // Incidents
    public DbSet<Incident> Incidents => Set<Incident>();

    // Audit Trail (append-only)
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    /// <summary>
    /// Collation của database: phân biệt hoa/thường (giống PostgreSQL, để so khớp mã/biển số/tên đăng nhập chính xác)
    /// và sắp xếp đúng tiếng Việt.
    /// </summary>
    public const string DatabaseCollation = "Vietnamese_100_CS_AS";

    /// <summary>Collation không phân biệt hoa/thường cho các truy vấn tìm kiếm (thay ILIKE của PostgreSQL).</summary>
    public const string CaseInsensitiveCollation = "Vietnamese_100_CI_AS";

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);

        // Mọi thời điểm được lưu theo UTC; datetime2 không lưu Kind nên gắn lại Kind = Utc khi đọc (như timestamptz của PostgreSQL)
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        configurationBuilder.Properties<DateTime?>().HaveConversion<UtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<ParkingSession>().Property(s => s.ExitTokenHash).HasMaxLength(64);
        modelBuilder.Entity<ParkingSession>().HasIndex(s => s.ExitTokenHash).IsUnique().HasFilter("[ExitTokenHash] IS NOT NULL");
        modelBuilder.UseCollation(DatabaseCollation);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(SmartPsDbContext).Assembly);
        SmartPS.Data.Configurations.Payment.PaymentConfiguration.Configure(modelBuilder);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        EnsureAuditLogsAreAppendOnly();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        EnsureAuditLogsAreAppendOnly();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void EnsureAuditLogsAreAppendOnly()
    {
        ChangeTracker.DetectChanges();
        var blocked = ChangeTracker.Entries<AuditLog>()
            .Any(entry => entry.State is EntityState.Modified or EntityState.Deleted);
        if (blocked)
        {
            throw new AuditLogImmutableException("AuditLogs is append-only: records cannot be modified or deleted.");
        }
    }
}

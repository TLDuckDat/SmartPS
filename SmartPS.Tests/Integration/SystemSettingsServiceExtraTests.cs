using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SmartPS.Data;
using SmartPS.Services.Common;
using SmartPS.Services.Settings;

namespace SmartPS.Tests.Integration;

/// <summary>Phần còn lại của SystemSettingsService: biên giá trị, nhật ký thay đổi, không ghi khi không đổi, mất kết nối.</summary>
[Collection(DatabaseCollection.Name)]
[Trait("Category", "Integration")]
public class SystemSettingsServiceExtraTests : IClassFixture<SqlServerDatabaseFixture>
{
    private sealed class FixedFactory : IDbContextFactory<SmartPsDbContext>
    {
        private readonly string _connectionString;

        public FixedFactory(string connectionString) => _connectionString = connectionString;

        public SmartPsDbContext CreateDbContext() => SqlServerDatabaseFixture.CreateContext(_connectionString);
    }

    private readonly SqlServerDatabaseFixture _db;

    public SystemSettingsServiceExtraTests(SqlServerDatabaseFixture db)
    {
        _db = db;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(720)]
    public async Task Boundary_values_are_accepted_and_stored(int overstayHours)
    {
        _db.RequireAvailable();
        using var sp = IntegrationServices.Create(_db);
        await sp.LoginAdminAsync();
        var settings = sp.GetRequiredService<ISystemSettingsService>();

        var result = await settings.UpdateOperationalSettingsAsync(new OperationalSettings(overstayHours));

        Assert.True(result.Success, result.Message);
        Assert.Equal(new OperationalSettings(overstayHours), await settings.GetOperationalSettingsAsync());
    }

    [Fact]
    public async Task Validation_message_names_the_allowed_range()
    {
        _db.RequireAvailable();
        using var sp = IntegrationServices.Create(_db);
        await sp.LoginAdminAsync();
        var settings = sp.GetRequiredService<ISystemSettingsService>();

        var hours = await settings.UpdateOperationalSettingsAsync(new OperationalSettings(721));

        Assert.Contains("1", hours.Message);
        Assert.Contains("720", hours.Message);
    }

    [Fact]
    public async Task Rejected_values_leave_stored_settings_untouched_and_write_no_audit_row()
    {
        _db.RequireAvailable();
        using var sp = IntegrationServices.Create(_db);
        await sp.LoginAdminAsync();
        var settings = sp.GetRequiredService<ISystemSettingsService>();
        await settings.UpdateOperationalSettingsAsync(new OperationalSettings(60));
        var idBefore = await AuditDb.MaxIdAsync(_db.Factory);

        var result = await settings.UpdateOperationalSettingsAsync(new OperationalSettings(0));

        Assert.False(result.Success);
        Assert.Equal(new OperationalSettings(60), await settings.GetOperationalSettingsAsync());
        Assert.Empty(await AuditDb.RowsAfterAsync(_db.Factory, idBefore, AuditActions.SettingsUpdate));
    }

    [Fact]
    public async Task Changing_settings_writes_one_audit_row_with_before_and_after()
    {
        _db.RequireAvailable();
        using var sp = IntegrationServices.Create(_db);
        await sp.LoginAdminAsync();
        var settings = sp.GetRequiredService<ISystemSettingsService>();
        await settings.UpdateOperationalSettingsAsync(new OperationalSettings(50));
        var idBefore = await AuditDb.MaxIdAsync(_db.Factory);

        var result = await settings.UpdateOperationalSettingsAsync(new OperationalSettings(100));

        Assert.True(result.Success, result.Message);
        var row = Assert.Single(await AuditDb.RowsAfterAsync(_db.Factory, idBefore, AuditActions.SettingsUpdate));
        Assert.Equal(AuditOutcome.Success, row.Outcome);
        Assert.Equal("ParkingSettings", row.EntityType);
        var details = AuditDb.Details(row);
        Assert.Equal(50, details.GetProperty("before").GetProperty("overstayThresholdHours").GetInt32());
        Assert.False(details.GetProperty("before").TryGetProperty("maxVehiclesPerHousehold", out _));
        Assert.Equal(100, details.GetProperty("after").GetProperty("overstayThresholdHours").GetInt32());
        Assert.False(details.GetProperty("after").TryGetProperty("maxVehiclesPerHousehold", out _));
    }

    [Fact]
    public async Task Saving_identical_values_succeeds_without_an_audit_row()
    {
        _db.RequireAvailable();
        using var sp = IntegrationServices.Create(_db);
        await sp.LoginAdminAsync();
        var settings = sp.GetRequiredService<ISystemSettingsService>();
        await settings.UpdateOperationalSettingsAsync(new OperationalSettings(55));
        var idBefore = await AuditDb.MaxIdAsync(_db.Factory);

        var result = await settings.UpdateOperationalSettingsAsync(new OperationalSettings(55));

        Assert.True(result.Success);
        Assert.Empty(await AuditDb.RowsAfterAsync(_db.Factory, idBefore, AuditActions.SettingsUpdate));
    }

    [Fact]
    public async Task Updating_operational_settings_no_longer_touches_max_vehicles_per_household()
    {
        _db.RequireAvailable();
        using var sp = IntegrationServices.Create(_db);
        await sp.LoginAdminAsync();
        var settings = sp.GetRequiredService<ISystemSettingsService>();
        await _db.ExecuteAsync("UPDATE \"ParkingSettings\" SET \"DefaultMaxVehiclesPerHousehold\" = 7");

        var result = await settings.UpdateOperationalSettingsAsync(new OperationalSettings(33));

        Assert.True(result.Success, result.Message);
        Assert.Equal(7, await _db.ScalarAsync<int>("SELECT TOP 1 \"DefaultMaxVehiclesPerHousehold\" FROM \"ParkingSettings\" ORDER BY \"SettingsId\""));
    }

    [Fact]
    public async Task Settings_stay_in_a_single_row_after_several_updates()
    {
        _db.RequireAvailable();
        using var sp = IntegrationServices.Create(_db);
        await sp.LoginAdminAsync();
        var settings = sp.GetRequiredService<ISystemSettingsService>();

        await settings.UpdateOperationalSettingsAsync(new OperationalSettings(10));
        await settings.UpdateOperationalSettingsAsync(new OperationalSettings(20));
        await settings.UpdateOperationalSettingsAsync(new OperationalSettings(30));

        Assert.Equal(1L, await _db.ScalarAsync<long>("SELECT COUNT(*) FROM \"ParkingSettings\""));
    }

    [Fact]
    public async Task Denied_user_changes_nothing_and_writes_no_settings_audit_row()
    {
        _db.RequireAvailable();
        var op = await TestUsers.CreateAsync(_db.Factory, "Operator");
        using var sp = IntegrationServices.Create(_db);
        await sp.LoginAdminAsync();
        var admin = sp.GetRequiredService<ISystemSettingsService>();
        await admin.UpdateOperationalSettingsAsync(new OperationalSettings(70));

        using var opSp = IntegrationServices.Create(_db);
        await opSp.LoginAsync(op.Username);
        var idBefore = await AuditDb.MaxIdAsync(_db.Factory);

        var result = await opSp.GetRequiredService<ISystemSettingsService>().UpdateOperationalSettingsAsync(new OperationalSettings(1));

        Assert.Equal(OperationError.PermissionDenied, result.Error);
        Assert.Equal(new OperationalSettings(70), await admin.GetOperationalSettingsAsync());
        Assert.Empty(await AuditDb.RowsAfterAsync(_db.Factory, idBefore, AuditActions.SettingsUpdate));
        Assert.NotEmpty(await AuditDb.RowsAfterAsync(_db.Factory, idBefore, AuditActions.AccessDenied));
    }

    [Fact]
    public async Task Nobody_logged_in_is_denied()
    {
        _db.RequireAvailable();
        using var sp = IntegrationServices.Create(_db);

        var result = await sp.GetRequiredService<ISystemSettingsService>().UpdateOperationalSettingsAsync(new OperationalSettings(48));

        Assert.True(result.IsPermissionDenied);
    }

    [Fact]
    public async Task Null_settings_are_rejected()
    {
        _db.RequireAvailable();
        using var sp = IntegrationServices.Create(_db);

        await Assert.ThrowsAsync<ArgumentNullException>(
            () => sp.GetRequiredService<ISystemSettingsService>().UpdateOperationalSettingsAsync(null!));
    }

    [Fact]
    public async Task Unreachable_database_gives_default_settings_and_an_offline_status_with_error()
    {
        _db.RequireAvailable();
        using var sp = IntegrationServices.Create(_db);
        var missing = _db.WithDatabase("smartps_test_missing_" + Guid.NewGuid().ToString("N")[..8]);
        var service = new SystemSettingsService(
            new FixedFactory(missing),
            sp.GetRequiredService<SmartPS.Services.Authorization.IAuthorizationGuard>(),
            sp.GetRequiredService<SmartPS.Services.Audit.IAuditService>());

        var settings = await service.GetOperationalSettingsAsync();
        var status = await service.GetDatabaseStatusAsync();

        Assert.Equal(new OperationalSettings(48), settings);
        Assert.False(status.IsOnline);
        Assert.False(string.IsNullOrWhiteSpace(status.Error));
        Assert.False(string.IsNullOrWhiteSpace(status.Server));
        Assert.StartsWith("smartps_test_missing_", status.Database);
        Assert.Equal(0, status.AppliedMigrations);
    }

    [Fact]
    public async Task Cancelled_token_is_not_swallowed_as_offline()
    {
        _db.RequireAvailable();
        using var sp = IntegrationServices.Create(_db);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var service = sp.GetRequiredService<ISystemSettingsService>();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.GetOperationalSettingsAsync(cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.GetDatabaseStatusAsync(cts.Token));
    }

    [Fact]
    public void Constructor_rejects_null_dependencies()
    {
        _db.RequireAvailable();
        using var sp = IntegrationServices.Create(_db);
        var guard = sp.GetRequiredService<SmartPS.Services.Authorization.IAuthorizationGuard>();
        var audit = sp.GetRequiredService<SmartPS.Services.Audit.IAuditService>();
        var factory = new FixedFactory(_db.ConnectionString);

        Assert.Throws<ArgumentNullException>(() => new SystemSettingsService(null!, guard, audit));
        Assert.Throws<ArgumentNullException>(() => new SystemSettingsService(factory, null!, audit));
        Assert.Throws<ArgumentNullException>(() => new SystemSettingsService(factory, guard, null!));
    }
}

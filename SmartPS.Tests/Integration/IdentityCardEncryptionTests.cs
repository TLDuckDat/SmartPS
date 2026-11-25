using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SmartPS.Models.Parking;
using SmartPS.Services.Customers;
using SmartPS.Services.Security;

namespace SmartPS.Tests.Integration;

/// <summary>T-SEC-17: CCCD chỉ lưu dạng mã hoá; tìm theo số đầy đủ; dữ liệu cũ dạng rõ được mã hoá (ADR-017).</summary>
[Collection(DatabaseCollection.Name)]
[Trait("Category", "Integration")]
public class IdentityCardEncryptionTests : IClassFixture<SqlServerDatabaseFixture>
{
    private readonly SqlServerDatabaseFixture _db;

    public IdentityCardEncryptionTests(SqlServerDatabaseFixture db)
    {
        _db = db;
    }

    private static string UniqueIdentity() => "0" + Random.Shared.NextInt64(10_000_000_000, 99_999_999_999);

    [Fact]
    public async Task New_customer_identity_card_is_stored_encrypted_only()
    {
        _db.RequireAvailable();
        using var sp = IntegrationServices.Create(_db);
        await sp.LoginAdminAsync();
        var identity = UniqueIdentity();
        var name = "CCCD " + Guid.NewGuid().ToString("N")[..8];

        var result = await sp.GetRequiredService<ICustomersService>()
            .AddCustomerAsync(new CreateCustomerRequest(name, "0912000001", identity, null, null, null));

        Assert.True(result.Success, result.Message);
        await using var db = await _db.Factory.CreateDbContextAsync();
        var customer = await db.Customers.AsNoTracking().SingleAsync(c => c.FullName == name);
        Assert.Null(customer.LegacyIdentityCard);
        Assert.Equal(identity[^4..], customer.IdentityCardLast4);
        Assert.Equal(identity, sp.GetRequiredService<IdentityCardProtector>().Decrypt(customer.IdentityCardEncrypted!));

        // Không có cột nào trong bảng chứa số CCCD dạng rõ
        var plainMatches = await db.Database
            .SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM [Customers] WHERE [IdentityCard] = {identity}")
            .SingleAsync();
        Assert.Equal(0, plainMatches);
    }

    [Fact]
    public async Task Search_finds_the_full_number_but_not_a_fragment()
    {
        _db.RequireAvailable();
        using var sp = IntegrationServices.Create(_db);
        await sp.LoginAdminAsync();
        var customers = sp.GetRequiredService<ICustomersService>();
        var identity = UniqueIdentity();
        var name = "Search " + Guid.NewGuid().ToString("N")[..8];
        Assert.True((await customers.AddCustomerAsync(new CreateCustomerRequest(name, "0912000002", identity, null, null, null))).Success);

        var byFullNumber = await customers.GetCustomersAsync(identity);
        var byFragment = await customers.GetCustomersAsync(identity[..6]);

        Assert.Contains(byFullNumber, c => c.FullName == name);
        Assert.DoesNotContain(byFragment, c => c.FullName == name);
    }

    [Fact]
    public async Task Legacy_plain_identity_cards_are_encrypted_and_cleared()
    {
        _db.RequireAvailable();
        using var sp = IntegrationServices.Create(_db);
        var protector = sp.GetRequiredService<IdentityCardProtector>();
        var identity = UniqueIdentity();
        int customerId;
        await using (var db = await _db.Factory.CreateDbContextAsync())
        {
            var legacy = new Customer { FullName = "Legacy " + identity, PhoneNumber = "0912000003", LegacyIdentityCard = identity };
            db.Customers.Add(legacy);
            await db.SaveChangesAsync();
            customerId = legacy.CustomerId;

            Assert.True(await IdentityCardMigration.EncryptLegacyAsync(db, protector) >= 1);
        }

        await using var verify = await _db.Factory.CreateDbContextAsync();
        var customer = await verify.Customers.AsNoTracking().SingleAsync(c => c.CustomerId == customerId);
        Assert.Null(customer.LegacyIdentityCard);
        Assert.Equal(identity, protector.Decrypt(customer.IdentityCardEncrypted!));
        Assert.Equal(protector.Hash(identity), customer.IdentityCardHash);
    }

    [Fact]
    public async Task Without_keys_an_identity_card_is_refused_instead_of_stored_in_plain_text()
    {
        _db.RequireAvailable();
        using var sp = IntegrationServices.Create(_db, services =>
        {
            services.RemoveAll<IIdentityCardKeyStore>();
            services.AddSingleton<IIdentityCardKeyStore>(new InMemoryIdentityCardKeyStore(null));
        });
        await sp.LoginAdminAsync();

        var result = await sp.GetRequiredService<ICustomersService>()
            .AddCustomerAsync(new CreateCustomerRequest("No keys", "0912000004", UniqueIdentity(), null, null, null));

        Assert.False(result.Success);
        Assert.Contains("CCCD", result.Message, StringComparison.Ordinal);
    }
}

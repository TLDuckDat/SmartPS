using Microsoft.EntityFrameworkCore;
using SmartPS.Data;
using SmartPS.Models.Auth;
using SmartPS.Models.GateControl;
using SmartPS.Models.Parking;
using SmartPS.Models.Shifts;
using SmartPS.Models.Payment;
using SmartPS.Models.Portal;
using SmartPS.Services.Audit;
using SmartPS.Services.Authorization;
using SmartPS.Services.Customers;
using SmartPS.Services.GateControl;
using Xunit;

namespace SmartPS.Web.Tests;

public sealed class ExitDatabaseTests
{
    private sealed class Factory(DbContextOptions<SmartPsDbContext> options) : IDbContextFactory<SmartPsDbContext>
    {
        public SmartPsDbContext CreateDbContext() => new(options);
    }

    public static bool LocalDb => Environment.GetEnvironmentVariable("SMARTPS_TEST_LOCALDB") == "1";

    [Fact(Skip = "Requires SQL Server LocalDB", SkipUnless = nameof(LocalDb))]
    public async Task ConcurrentClaimAndCheckout()
    {
        var ct = TestContext.Current.CancellationToken;
        var name = "SmartPS_Test_" + Guid.NewGuid().ToString("N");
        var factory = new Factory(new DbContextOptionsBuilder<SmartPsDbContext>()
            .UseSqlServer($@"Server=(localdb)\MSSQLLocalDB;Database={name};Integrated Security=true;TrustServerCertificate=true;Pooling=false").Options);
        await using var db = factory.CreateDbContext();
        Assert.Equal(name, db.Database.GetDbConnection().Database);
        try
        {
            await db.Database.MigrateAsync(ct);
            var user = new User { Username = "tester", Role = new Role { RoleName = "Admin" } };
            var type = new VehicleType { TypeName = "TestBike" };
            db.AddRange(user, type);
            await db.SaveChangesAsync(ct);
            db.Shifts.Add(new Shift { OpenedByUserId = user.UserId });
            var s = new ParkingSession { LicensePlate = "59X112345", TicketCode = "TEST001", VehicleTypeId = type.VehicleTypeId, CheckInTime = DateTime.UtcNow };
            var claim = ExitSecurity.Issue(s, true, DateTime.UtcNow);
            db.ParkingSessions.Add(s);
            await db.SaveChangesAsync(ct);
            var current = new CurrentUserContext();
            current.SetUser(user);
            var audit = new AuditService(factory, current);
            var guard = new AuthorizationGuard(new PermissionService(current), current, audit);
            var security = new ExitSecurity(factory, audit, guard);
            var claims = await Task.WhenAll(security.RedeemAsync(claim, ct), security.RedeemAsync(claim, ct));
            Assert.Single(claims, x => x != null);
            await db.Entry(s).ReloadAsync(ct);
            var exit = ExitSecurity.Issue(s, false, DateTime.UtcNow);
            await db.SaveChangesAsync(ct);
            var gate = new GateControlService(guard, audit, factory);
            var req = new GateCheckOutRequest { SessionId = s.SessionId, ActorUserId = user.UserId, ObservedPlate = s.LicensePlate };
            Assert.False((await gate.CompleteCheckOutAsync(req, ct)).Success);
            req.ExitCode = exit;
            var results = await Task.WhenAll(gate.CompleteCheckOutAsync(req, ct), gate.CompleteCheckOutAsync(req, ct));
            Assert.True(results.Count(r => r.Success) == 1, string.Join(" / ", results.Select(x => x.Message)));
            await db.Entry(s).ReloadAsync(ct);
            Assert.Equal(SessionStatus.Completed, s.Status);
            Assert.Null(s.ExitTokenHash);
            var paperSession = new ParkingSession { LicensePlate = "59X112349", TicketCode = "TEST003", VehicleTypeId = type.VehicleTypeId,
                CreatedByUserId = user.UserId, CheckInTime = DateTime.UtcNow };
            var abandoned = ExitSecurity.Issue(paperSession, true, DateTime.UtcNow);
            db.ParkingSessions.Add(paperSession);
            await db.SaveChangesAsync(ct);
            var printed = await security.ActAsync(user.UserId, paperSession.SessionId, ExitAction.Paper, "fallback", ct);
            Assert.NotNull(printed);
            Assert.Null(printed.Expires);
            Assert.Null(await security.RedeemAsync(abandoned, ct));
            var policy = await MonthlyQuota.EvaluateAsync(db, type.VehicleTypeId, null, null, DateTime.UtcNow, ct);
            Assert.NotNull(policy.Error);

            var owner = new Customer { FullName = "Test", PhoneNumber = "0900000000" };
            var account = new CustomerAccount { Customer = owner, Status = CustomerAccountStatus.Active, Email = "test@example.invalid" };
            var manager = new User { Username = "manager", Role = user.Role };
            var other = new ParkingSession { Customer = owner, IsMonthlyPass = true, LicensePlate = "59X112346",
                TicketCode = "TEST002", VehicleTypeId = type.VehicleTypeId, CheckInTime = DateTime.UtcNow };
            db.AddRange(manager, account, other);
            await db.SaveChangesAsync(ct);
            Assert.Null(await security.OwnerAsync(account.CustomerAccountId + 1, other.SessionId, false, ct));
            Assert.NotNull(await security.OwnerAsync(account.CustomerAccountId, other.SessionId, false, ct));
            db.Payments.Add(new Payment { SessionId = other.SessionId, Amount = 5000, Status = PaymentStatus.Paid });
            await db.SaveChangesAsync(ct);
            Assert.NotNull(await security.OwnerAsync(account.CustomerAccountId, other.SessionId, true, ct));
            Assert.Null(await security.OwnerAsync(account.CustomerAccountId, other.SessionId, false, ct));
            req.SessionId = other.SessionId;
            req.ObservedPlate = other.LicensePlate;
            req.ExitCode = null;
            Assert.False((await gate.CompleteCheckOutAsync(req, ct)).Success);
            current.SetUser(manager);
            await security.ActAsync(manager.UserId, other.SessionId, ExitAction.Unlock, "verified", ct);
            current.SetUser(user);
            await security.ActAsync(user.UserId, other.SessionId, ExitAction.Request, "lost phone", ct);
            await Assert.ThrowsAsync<InvalidOperationException>(() => security.ActAsync(user.UserId, other.SessionId, ExitAction.Approve, "self", ct));
            current.SetUser(manager);
            await security.ActAsync(manager.UserId, other.SessionId, ExitAction.Approve, "verified", ct);
            current.SetUser(user);
            var paid = await gate.CompleteCheckOutAsync(req, ct);
            Assert.True(paid.Success, paid.Message);
            Assert.Equal(5000, paid.CompletedSession!.TotalFee);
            Assert.Equal(PaymentMethod.VietQR, paid.CompletedSession.PaymentMethod);
        }
        finally
        {
            if (db.Database.GetDbConnection().Database == name)
                await db.Database.EnsureDeletedAsync(CancellationToken.None);
        }
    }
}

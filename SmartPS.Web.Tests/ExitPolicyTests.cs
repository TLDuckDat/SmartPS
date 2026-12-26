using Microsoft.EntityFrameworkCore;
using SmartPS.Data;
using SmartPS.Models.Parking;
using SmartPS.Models.Portal;
using SmartPS.Services.GateControl;
using SmartPS.Services.Customers;
using Xunit;

namespace SmartPS.Web.Tests;

public sealed class ExitPolicyTests
{
    private static readonly DateTime Now = new(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task PendingResidentPrecedesVisitorAndApprovedHoldExpires()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = new SmartPsDbContext(new DbContextOptionsBuilder<SmartPsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.VehicleTypes.Add(new VehicleType { VehicleTypeId = 1, MonthlyPercent = 100, ExternalPercent = 100 });
        db.ParkingSlots.Add(new ParkingSlot { VehicleTypeId = 1 });
        db.Customers.Add(new Customer { CustomerId = 1, IdentityCardHash = new byte[32] });
        var pending = new RegistrationRequest { RequestId = 1, QuotaHouseholdId = 1, PriceGroup = "Resident",
            VehicleTypeId = 1, SubmittedAt = Now.AddHours(-1), Type = RegistrationType.NewTicket };
        db.RegistrationRequests.Add(pending);
        await db.SaveChangesAsync(ct);
        Task<MonthlyDecision> Check(DateTime at) => MonthlyQuota.EvaluateAsync(db, 1, 1, null, at, ct);
        Assert.NotNull((await Check(Now)).Error);
        Assert.Null(pending.Approve(1, Now, TimeSpan.FromHours(1), null));
        await db.SaveChangesAsync(ct);
        Assert.NotNull((await Check(Now)).Error);
        Assert.Null((await Check(Now.AddHours(1))).Error);
    }

    [Fact]
    public void PaperRequiresIndependentEvidenceAndOnlyWorksOnce()
    {
        var s = new ParkingSession();
        var code = ExitSecurity.Issue(s, false, Now);
        Assert.NotEqual(code, s.ExitTokenHash);
        Assert.NotNull(ExitSecurity.Verify(s, null, Now, 1));
        Assert.NotNull(ExitSecurity.Verify(new ParkingSession(), code, Now, 1));
        Assert.Null(ExitSecurity.Verify(s, code, Now.AddDays(1), 1));
        ExitSecurity.Revoke(s);
        Assert.NotNull(ExitSecurity.Verify(s, code, Now, 1));
    }

    [Fact]
    public void ClaimIsNeverAnExitToken()
    {
        var s = new ParkingSession();
        var claim = ExitSecurity.Issue(s, true, Now);
        Assert.Equal(Now.AddSeconds(120), s.TokenExpiresUtc);
        Assert.NotNull(ExitSecurity.Verify(s, claim, Now, 1));
    }

    [Fact]
    public void MonthlyExpiresRotatesAndRespectsLock()
    {
        var s = new ParkingSession { IsMonthlyPass = true };
        var first = ExitSecurity.Issue(s, false, Now);
        Assert.Null(ExitSecurity.Verify(s, first, Now.AddSeconds(59), 1));
        Assert.NotNull(ExitSecurity.Verify(s, first, Now.AddSeconds(60), 1));
        var second = ExitSecurity.Issue(s, false, Now);
        Assert.NotNull(ExitSecurity.Verify(s, first, Now, 1));
        s.SecurityHold = "locked";
        Assert.NotNull(ExitSecurity.Verify(s, second, Now, 1));
    }

    [Fact]
    public void ExceptionRequiresAnotherOperatorAndExpires()
    {
        var s = new ParkingSession { ApprovedBy = 2, RequestedBy = 1, ApprovalExpiresUtc = Now.AddMinutes(5) };
        Assert.NotNull(ExitSecurity.Verify(s, null, Now, 2));
        Assert.Null(ExitSecurity.Verify(s, null, Now, 1));
        Assert.NotNull(ExitSecurity.Verify(s, null, Now.AddMinutes(5), 1));
        s.SecurityHold = "locked";
        Assert.NotNull(ExitSecurity.Verify(s, null, Now, 1));
    }

    [Fact]
    public void RepeatedFailuresThrottleEvenCorrectCode()
    {
        var s = new ParkingSession();
        var code = ExitSecurity.Issue(s, false, Now);
        for (var i = 0; i < 5; i++) Assert.NotNull(ExitSecurity.Verify(s, "wrong", Now, 1));
        Assert.NotNull(ExitSecurity.Verify(s, code, Now, 1));
        Assert.Null(ExitSecurity.Verify(s, code, Now.AddMinutes(1), 1));
    }

    [Fact]
    public async Task QuotaCountsLiveTicketsNotProfilesAndExcludesRenewedTicket()
    {
        await using var db = new SmartPsDbContext(new DbContextOptionsBuilder<SmartPsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.VehicleTypes.Add(new VehicleType { VehicleTypeId = 1, TypeName = "Bike" });
        db.Households.Add(new Household { HouseholdId = 1, ApartmentCode = "A" });
        db.Customers.Add(new Customer { CustomerId = 1, HouseholdId = 1 });
        db.Customers.Add(new Customer { CustomerId = 2, IdentityCardHash = new byte[32] });
        for (var i = 1; i <= 10; i++) db.ParkingSlots.Add(new ParkingSlot { SlotId = i, VehicleTypeId = 1 });
        for (var i = 1; i <= 2; i++) db.MonthlyTickets.Add(new MonthlyTicket { TicketId = i, CustomerId = 1,
            VehicleTypeId = 1, StartDate = Now.AddDays(-i), EndDate = Now.AddDays(1), Status = MonthlyTicketStatus.Active });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        Task<MonthlyDecision> Quote(int owner, int? ticket = null) => MonthlyQuota.EvaluateAsync(db, 1, owner, ticket, Now, TestContext.Current.CancellationToken);
        Assert.Equal(150m, (await Quote(1)).Price(100));
        Assert.Equal(100m, (await Quote(1, 1)).Price(100));
        Assert.Equal(200m, (await Quote(2)).Price(100));
        Assert.Null((await Quote(2)).Error);
        db.MonthlyTickets.Add(new MonthlyTicket { TicketId = 3, CustomerId = 2, VehicleTypeId = 1, EndDate = Now.AddDays(1) });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        Assert.NotNull((await Quote(2)).Error);
        Assert.Null((await Quote(2, 3)).Error);
        db.Customers.Add(new Customer { CustomerId = 3, IdentityCardHash = Enumerable.Repeat((byte)1,32).ToArray() });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        Assert.NotNull((await Quote(3)).Error);
        for (var i = 4; i <= 9; i++) db.MonthlyTickets.Add(new MonthlyTicket { TicketId = i, CustomerId = 1, VehicleTypeId = 1, EndDate = Now.AddDays(1) });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        Assert.True((await Quote(1)).Wait);
        Assert.False((await Quote(1, 1)).Wait);
        Assert.Equal(9, MonthlyQuota.Limit(10, 90));
        Assert.Equal(1, MonthlyQuota.Limit(10, 10));
    }
}

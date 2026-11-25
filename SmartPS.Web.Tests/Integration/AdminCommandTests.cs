using System.Net;
using Microsoft.EntityFrameworkCore;
using SmartPS.Constants;
using SmartPS.Models.Parking;
using SmartPS.Web.Tests.Support;

namespace SmartPS.Web.Tests.Integration;

/// <summary>Thao tác ghi khu quản trị (PLAN 5.1–5.2, 5.9): dùng service lõi của desktop, kiểm quyền 2 lớp, có audit.</summary>
[Trait("Category", "Integration")]
public sealed class AdminCommandTests(WebAppFactory factory) : IClassFixture<WebAppFactory>
{
    private async Task<int> VehicleTypeIdAsync()
    {
        await using var db = factory.CreateDbContext();
        return await db.PricingRules.Where(r => r.Monthly1Price > 0).OrderBy(r => r.VehicleTypeId).Select(r => r.VehicleTypeId).FirstAsync();
    }

    private static string NewPlate() => $"30H-{Random.Shared.Next(100, 999)}.{Random.Shared.Next(10, 99)}";

    [Fact]
    public async Task Manager_runs_the_whole_monthly_ticket_lifecycle()
    {
        var sample = await AdminTestData.CreateCustomerWithTicketAsync(factory, "0" + Random.Shared.NextInt64(10_000_000_000, 99_999_999_999));
        using var staff = await AdminSession.SignInAsync(factory, "Manager");
        var plate = NewPlate();

        (await staff.PostAsync($"/api/v1/admin/customers/{sample.CustomerId}/vehicles", new { LicensePlate = plate, VehicleTypeId = await VehicleTypeIdAsync() }))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);
        int vehicleId;
        await using (var db = factory.CreateDbContext())
        {
            vehicleId = await db.Vehicles.Where(v => v.OwnerCustomerId == sample.CustomerId && v.LicensePlate.Contains(plate.Substring(4, 3)))
                .Select(v => v.VehicleId).SingleAsync();
        }

        (await staff.PostAsync("/api/v1/admin/monthly-tickets", new { sample.CustomerId, VehicleId = vehicleId, DurationMonths = 1, PaymentMethod = "Cash" }))
            .StatusCode.ShouldBe(HttpStatusCode.NoContent);

        using (var again = await staff.PostAsync("/api/v1/admin/monthly-tickets", new { sample.CustomerId, VehicleId = vehicleId, DurationMonths = 1, PaymentMethod = "Cash" }))
        {
            again.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            var problem = await again.JsonAsync();
            problem.GetProperty("code").GetString().ShouldBe("Operation.Rejected");
            problem.GetProperty("detail").GetString().ShouldNotBeNullOrWhiteSpace();
        }

        int ticketId;
        await using (var db = factory.CreateDbContext())
        {
            var ticket = await db.MonthlyTickets.SingleAsync(t => t.VehicleId == vehicleId);
            ticket.TicketCode.ShouldStartWith("VT-");
            ticketId = ticket.TicketId;
        }

        (await staff.PostAsync($"/api/v1/admin/monthly-tickets/{ticketId}/renew", new { AddedMonths = 3, PaymentMethod = "Cash" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await staff.PostAsync($"/api/v1/admin/monthly-tickets/{ticketId}/toggle-lock", new { Reason = "Khách báo mất xe" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await staff.PostAsync($"/api/v1/admin/monthly-tickets/{ticketId}/cancel", new { Reason = "Khách trả vé" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        await using var after = factory.CreateDbContext();
        (await after.MonthlyTickets.SingleAsync(t => t.TicketId == ticketId)).Status.ShouldBe(MonthlyTicketStatus.Cancelled);
        var actions = await after.MonthlyTicketHistories.Where(h => h.TicketId == ticketId).Select(h => h.Action).ToListAsync();
        actions.ShouldContain(TicketHistoryAction.Issue);
        actions.ShouldContain(TicketHistoryAction.Renew);
        actions.ShouldContain(TicketHistoryAction.Cancel);
        (await after.AuditLogs.AnyAsync(a => a.Action == AuditActions.TicketIssue && a.EntityId == ticketId.ToString(System.Globalization.CultureInfo.InvariantCulture))).ShouldBeTrue();
    }

    [Fact]
    public async Task Customers_households_and_blacklist_can_be_managed()
    {
        using var staff = await AdminSession.SignInAsync(factory, "Manager");
        var apartment = "W" + Random.Shared.Next(1000, 9999);
        (await staff.PostAsync("/api/v1/admin/households", new { ApartmentCode = apartment, MaxVehicles = 2 })).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        int householdId;
        await using (var db = factory.CreateDbContext())
        {
            householdId = await db.Households.Where(h => h.ApartmentCode == apartment).Select(h => h.HouseholdId).SingleAsync();
        }

        var phone = CustomerSession.UniquePhone();
        (await staff.PostAsync("/api/v1/admin/customers", new
        {
            FullName = "Lê Văn Web", PhoneNumber = phone, IdentityCard = "0" + Random.Shared.NextInt64(10_000_000_000, 99_999_999_999),
            HouseholdId = householdId, InitialPlate = NewPlate(), InitialVehicleTypeId = await VehicleTypeIdAsync(),
        })).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var plate = NewPlate();
        (await staff.PostAsync("/api/v1/admin/blacklist", new { LicensePlate = plate, Reason = "Gây rối" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        int blacklistId;
        await using (var db = factory.CreateDbContext())
        {
            var customer = await db.Customers.SingleAsync(c => c.PhoneNumber == phone);
            customer.HouseholdId.ShouldBe(householdId);
            customer.HasIdentityCard.ShouldBeTrue();
            blacklistId = await db.BlacklistedVehicles.Where(b => b.Reason == "Gây rối").OrderByDescending(b => b.BlacklistId).Select(b => b.BlacklistId).FirstAsync();
        }

        (await staff.PostAsync($"/api/v1/admin/blacklist/{blacklistId}/toggle")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await staff.SendJsonAsync(HttpMethod.Delete, $"/api/v1/admin/blacklist/{blacklistId}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Write_endpoints_need_the_permission_and_an_xsrf_token()
    {
        var viewer = await AdminSession.CreateStaffWithPermissionsAsync(factory, Permissions.WebAdminPortal, Permissions.ParkingView);
        using var limited = await AdminSession.SignInAsync(factory, viewer);
        (await limited.PostAsync("/api/v1/admin/households", new { ApartmentCode = "X1" })).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        using var manager = await AdminSession.SignInAsync(factory, "Manager");
        manager.SendXsrfHeader = false;
        using var noToken = await manager.PostAsync("/api/v1/admin/households", new { ApartmentCode = "X2" });
        (await noToken.ProblemCodeAsync()).ShouldBe("Security.AntiforgeryFailed");
    }
}

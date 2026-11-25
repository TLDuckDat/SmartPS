using System.Net;
using Microsoft.EntityFrameworkCore;
using SmartPS.Constants;
using SmartPS.Models.Shifts;
using SmartPS.Web.Tests.Support;

namespace SmartPS.Web.Tests.Integration;

/// <summary>Ca trực, sự cố, bảng giá, cài đặt trên web (PLAN 5.3, 5.8, 5.9).</summary>
[Trait("Category", "Integration")]
public sealed class OperationsAdminTests(WebAppFactory factory) : IClassFixture<WebAppFactory>
{
    private async Task<int> LockedShiftAsync()
    {
        var opener = await StaffSeed.CreateAsync(factory, "Operator");
        await using var db = factory.CreateDbContext();
        var shift = new Shift
        {
            ShiftCode = $"CA-T-{Random.Shared.Next(1000, 9999)}",
            OpenedByUserId = opener.UserId,
            OpenedAt = DateTime.UtcNow.AddHours(-8),
            ClosedAt = DateTime.UtcNow.AddHours(-1),
            BeginningCash = 500_000m,
            ExpectedCash = 500_000m,
            ActualCash = 490_000m,
            Difference = -10_000m,
            Status = ShiftStatus.Locked,
        };
        db.Shifts.Add(shift);
        await db.SaveChangesAsync();
        return shift.ShiftId;
    }

    [Fact]
    public async Task Manager_adjusts_then_reviews_a_locked_shift_and_it_becomes_read_only()
    {
        var shiftId = await LockedShiftAsync();
        using var manager = await AdminSession.SignInAsync(factory, "Manager");

        (await manager.PostAsync($"/api/v1/admin/shifts/{shiftId}/adjust",
            new { Direction = "Increase", PaymentMethod = "Cash", Amount = 10_000, Note = "Bù thiếu quỹ" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await manager.PostAsync($"/api/v1/admin/shifts/{shiftId}/review", new { Note = "Đã đối soát" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        using (var late = await manager.PostAsync($"/api/v1/admin/shifts/{shiftId}/adjust",
                   new { Direction = "Decrease", PaymentMethod = "Cash", Amount = 1_000, Note = "Quá muộn" }))
        {
            var problem = await late.JsonAsync();
            problem.GetProperty("code").GetString().ShouldBe("Operation.Rejected");
            problem.GetProperty("detail").GetString().ShouldNotBeNullOrWhiteSpace();
        }

        await using var db = factory.CreateDbContext();
        (await db.Shifts.SingleAsync(s => s.ShiftId == shiftId)).Status.ShouldBe(ShiftStatus.Reviewed);
        (await db.FinancialTransactions.SingleAsync(t => t.ShiftId == shiftId)).Amount.ShouldBe(10_000m);
    }

    [Fact]
    public async Task Incidents_can_be_reported_and_resolved()
    {
        using var manager = await AdminSession.SignInAsync(factory, "Manager");
        var marker = $"Camera cổng B hỏng {Guid.NewGuid():N}";
        (await manager.PostAsync("/api/v1/admin/incidents", new { Type = "Equipment", Description = marker })).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        int incidentId;
        await using (var db = factory.CreateDbContext())
        {
            incidentId = await db.Incidents.Where(i => i.Description == marker).Select(i => i.IncidentId).SingleAsync();
        }

        (await manager.PostAsync($"/api/v1/admin/incidents/{incidentId}/resolve", new { ResolutionNotes = "Đã thay camera" })).StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Admin_changes_portal_settings_and_pricing_round_trips()
    {
        using var admin = await AdminSession.SignInAsync(factory, "Admin");
        var settings = await (await admin.GetAsync("/api/v1/admin/settings")).JsonAsync();
        var operational = settings.GetProperty("operational");

        (await admin.SendJsonAsync(HttpMethod.Put, "/api/v1/admin/settings", new
        {
            Operational = new
            {
                OverstayThresholdHours = operational.GetProperty("overstayThresholdHours").GetInt32(),
                MaxVehiclesPerHousehold = operational.GetProperty("maxVehiclesPerHousehold").GetInt32(),
            },
            Portal = new { AllowOnlineRegistration = true, AutoApproveRenewals = false, PaymentHoldHours = 48, AllowPayAtCounter = true },
        })).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var after = await (await admin.GetAsync("/api/v1/admin/settings")).JsonAsync();
        after.GetProperty("portal").GetProperty("autoApproveRenewals").GetBoolean().ShouldBeFalse();
        after.GetProperty("portal").GetProperty("paymentHoldHours").GetInt32().ShouldBe(48);

        await using (var db = factory.CreateDbContext())
        {
            (await db.AuditLogs.AnyAsync(a => a.Action == AuditActions.SettingsUpdate && a.EntityType == "ParkingSettings")).ShouldBeTrue();
        }

        // Trả lại mặc định để không ảnh hưởng test khác dùng chung DB
        (await admin.SendJsonAsync(HttpMethod.Put, "/api/v1/admin/settings", new
        {
            Operational = new
            {
                OverstayThresholdHours = operational.GetProperty("overstayThresholdHours").GetInt32(),
                MaxVehiclesPerHousehold = operational.GetProperty("maxVehiclesPerHousehold").GetInt32(),
            },
            Portal = new { AllowOnlineRegistration = true, AutoApproveRenewals = true, PaymentHoldHours = 24, AllowPayAtCounter = true },
        })).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        using var pricing = await admin.GetAsync("/api/v1/admin/pricing");
        pricing.StatusCode.ShouldBe(HttpStatusCode.OK);
        var body = await pricing.Content.ReadAsStringAsync();
        using var save = await admin.SendContentAsync(HttpMethod.Put, "/api/v1/admin/pricing",
            new StringContent(body, System.Text.Encoding.UTF8, "application/json"));
        save.StatusCode.ShouldBe(HttpStatusCode.NoContent, await save.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Each_operation_needs_its_own_permission()
    {
        var staff = await AdminSession.CreateStaffWithPermissionsAsync(factory, Permissions.ParkingView);
        using var limited = await AdminSession.SignInAsync(factory, staff);

        (await limited.GetAsync("/api/v1/admin/settings")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await limited.GetAsync("/api/v1/admin/pricing")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await limited.PostAsync("/api/v1/admin/shifts/1/review", new { Note = "x" })).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await limited.PostAsync("/api/v1/admin/incidents", new { Type = "Other", Description = "x" })).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }
}

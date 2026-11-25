using System.Net;
using Microsoft.EntityFrameworkCore;
using SmartPS.Constants;
using SmartPS.Web.Tests.Support;

namespace SmartPS.Web.Tests.Integration;

/// <summary>Khu quản trị – đọc dữ liệu (PLAN.md giai đoạn 2).</summary>
[Trait("Category", "Integration")]
public sealed class AdminReadTests(WebAppFactory factory) : IClassFixture<WebAppFactory>
{
    [Fact]
    public async Task Dashboard_shows_the_overview_and_recent_sessions()
    {
        await AdminTestData.CreateCustomerWithTicketAsync(factory);
        using var client = await AdminSession.SignInAsync(factory, "Manager");

        using var response = await client.GetAsync("/api/v1/admin/dashboard");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var json = await response.JsonAsync();
        json.GetProperty("overview").GetProperty("totalSlots").GetInt32().ShouldBeGreaterThan(0);
        json.GetProperty("recentSessions").GetArrayLength().ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task Customer_search_finds_by_plate_and_masks_the_identity_card()
    {
        var sample = await AdminTestData.CreateCustomerWithTicketAsync(factory, identityCard: "079203001234");
        using var client = await AdminSession.SignInAsync(factory, "Manager");

        using var response = await client.GetAsync($"/api/v1/admin/customers?search={Uri.EscapeDataString(sample.Plate)}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var page = await response.JsonAsync();
        page.GetProperty("totalCount").GetInt32().ShouldBe(1);
        var item = page.GetProperty("items")[0];
        item.GetProperty("fullName").GetString().ShouldBe(sample.FullName);
        item.GetProperty("identityCardMasked").GetString().ShouldBe("********1234");
        item.GetProperty("activeTicketCount").GetInt32().ShouldBe(1);
        (await response.Content.ReadAsStringAsync()).ShouldNotContain("079203001234");
    }

    [Fact]
    public async Task Customer_search_by_full_identity_number_uses_the_blind_index()
    {
        var identity = "0" + Random.Shared.NextInt64(10_000_000_000, 99_999_999_999);
        var sample = await AdminTestData.CreateCustomerWithTicketAsync(factory, identityCard: identity);
        using var client = await AdminSession.SignInAsync(factory, "Manager");

        using var full = await client.GetAsync($"/api/v1/admin/customers?search={identity}");
        using var fragment = await client.GetAsync($"/api/v1/admin/customers?search={identity[..6]}");

        var page = await full.JsonAsync();
        page.GetProperty("totalCount").GetInt32().ShouldBe(1);
        page.GetProperty("items")[0].GetProperty("customerId").GetInt32().ShouldBe(sample.CustomerId);
        (await fragment.JsonAsync()).GetProperty("items").EnumerateArray()
            .Any(i => i.GetProperty("customerId").GetInt32() == sample.CustomerId).ShouldBeFalse();
    }

    [Fact]
    public async Task Customer_detail_lists_vehicles_tickets_and_sessions()
    {
        var sample = await AdminTestData.CreateCustomerWithTicketAsync(factory);
        using var client = await AdminSession.SignInAsync(factory, "Manager");

        using var response = await client.GetAsync($"/api/v1/admin/customers/{sample.CustomerId}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var json = await response.JsonAsync();
        json.GetProperty("vehicles")[0].GetProperty("licensePlate").GetString().ShouldBe(sample.Plate);
        json.GetProperty("tickets")[0].GetProperty("ticketCode").GetString().ShouldBe(sample.TicketCode);
        json.GetProperty("recentSessions")[0].GetProperty("sessionId").GetInt32().ShouldBe(sample.SessionId);
    }

    [Fact]
    public async Task Unknown_customer_returns_404()
    {
        using var client = await AdminSession.SignInAsync(factory, "Manager");

        using var response = await client.GetAsync("/api/v1/admin/customers/987654");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await response.ProblemCodeAsync()).ShouldBe("Customer.NotFound");
    }

    [Fact]
    public async Task Ticket_search_filters_expiring_tickets_and_shows_history()
    {
        var sample = await AdminTestData.CreateCustomerWithTicketAsync(factory);
        using var client = await AdminSession.SignInAsync(factory, "Manager");

        using var expiring = await client.GetAsync($"/api/v1/admin/monthly-tickets?expiringWithinDays=7&search={sample.TicketCode}");
        var page = await expiring.JsonAsync();
        page.GetProperty("totalCount").GetInt32().ShouldBe(1);
        page.GetProperty("items")[0].GetProperty("status").GetString().ShouldBe("Active");

        using var notExpiringSoon = await client.GetAsync($"/api/v1/admin/monthly-tickets?expiringWithinDays=2&search={sample.TicketCode}");
        (await notExpiringSoon.JsonAsync()).GetProperty("totalCount").GetInt32().ShouldBe(0);

        using var history = await client.GetAsync($"/api/v1/admin/monthly-tickets/{sample.TicketId}/history");
        history.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await history.JsonAsync())[0].GetProperty("action").GetString().ShouldBe("Issue");
    }

    [Theory]
    [InlineData("/api/v1/admin/monthly-tickets?status=Suspended")]
    [InlineData("/api/v1/admin/customers?type=Resident")]
    [InlineData("/api/v1/admin/parking-sessions?status=Completed&customerType=External")]
    public async Task Enum_filters_accept_the_enum_names_sent_by_the_web_client(string path)
    {
        using var client = await AdminSession.SignInAsync(factory, "Manager");

        using var response = await client.GetAsync(path);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Session_search_filters_by_vietnam_date_and_plate_and_returns_detail()
    {
        var sample = await AdminTestData.CreateCustomerWithTicketAsync(factory);
        using var client = await AdminSession.SignInAsync(factory, "Manager");
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7)).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var yesterday = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7).AddDays(-1)).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

        using var response = await client.GetAsync($"/api/v1/admin/parking-sessions?fromDate={yesterday}&toDate={today}&plate={sample.Plate}");
        var page = await response.JsonAsync();
        page.GetProperty("totalCount").GetInt32().ShouldBe(1);

        using var detail = await client.GetAsync($"/api/v1/admin/parking-sessions/{sample.SessionId}");
        detail.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await detail.JsonAsync()).GetProperty("session").GetProperty("licensePlate").GetString().ShouldBe(sample.Plate);
    }

    [Fact]
    public async Task Session_search_rejects_ranges_longer_than_a_year()
    {
        using var client = await AdminSession.SignInAsync(factory, "Manager");

        using var response = await client.GetAsync("/api/v1/admin/parking-sessions?fromDate=2020-01-01&toDate=2026-01-01");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.ProblemCodeAsync()).ShouldBe("Range.Invalid");
    }

    [Fact]
    public async Task Page_size_is_capped()
    {
        using var client = await AdminSession.SignInAsync(factory, "Manager");

        using var response = await client.GetAsync("/api/v1/admin/customers?pageSize=5000");

        (await response.JsonAsync()).GetProperty("pageSize").GetInt32().ShouldBe(100);
    }

    [Theory]
    [InlineData("/api/v1/admin/households")]
    [InlineData("/api/v1/admin/blacklist")]
    [InlineData("/api/v1/admin/shifts")]
    [InlineData("/api/v1/admin/parking-map")]
    [InlineData("/api/v1/admin/incidents")]
    [InlineData("/api/v1/admin/reports/options")]
    [InlineData("/api/v1/admin/audit")]
    public async Task Manager_can_read_every_operational_list(string path)
    {
        using var client = await AdminSession.SignInAsync(factory, "Manager");

        using var response = await client.GetAsync(path);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Report_runs_for_the_last_seven_days()
    {
        // Lượt gửi mẫu vào lúc "3 giờ trước": chạy test sau nửa đêm giờ VN thì lượt này thuộc hôm qua – dùng kỳ 7 ngày
        await AdminTestData.CreateCustomerWithTicketAsync(factory);
        using var client = await AdminSession.SignInAsync(factory, "Manager");

        using var response = await client.PostAsync("/api/v1/admin/reports/query", new { Preset = "Last7Days", CustomerGroup = "All" });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var json = await response.JsonAsync();
        json.GetProperty("kpis").GetProperty("checkIns").GetProperty("current").GetDecimal().ShouldBeGreaterThanOrEqualTo(1);
    }

    [Fact]
    public async Task Report_export_returns_an_excel_file_and_is_audited()
    {
        var staff = await StaffSeed.CreateAsync(factory, "Manager", withMfa: true);
        using var client = await AdminSession.SignInAsync(factory, staff);

        using var response = await client.PostAsync("/api/v1/admin/reports/export", new { Preset = "Last7Days", CustomerGroup = "All" });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        var bytes = await response.Content.ReadAsByteArrayAsync();
        bytes.Take(2).ShouldBe("PK"u8.ToArray());
        await using var db = factory.CreateDbContext();
        (await db.AuditLogs.AnyAsync(a => a.UserId == staff.UserId && a.Action == AuditActions.ReportExport)).ShouldBeTrue();
    }

    [Fact]
    public async Task Custom_report_range_must_be_valid()
    {
        using var client = await AdminSession.SignInAsync(factory, "Manager");

        using var response = await client.PostAsync("/api/v1/admin/reports/query",
            new { Preset = "Custom", From = "2026-05-10", To = "2026-05-01", CustomerGroup = "All" });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.ProblemCodeAsync()).ShouldBe("Report.RangeFromAfterTo");
    }

    [Fact]
    public async Task Audit_search_finds_this_sign_in()
    {
        var staff = await StaffSeed.CreateAsync(factory, "Admin", withMfa: true);
        using var client = await AdminSession.SignInAsync(factory, staff);

        using var response = await client.GetAsync($"/api/v1/admin/audit?username={staff.Username}&action={AuditActions.AuthLoginSuccess}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var page = await response.JsonAsync();
        page.GetProperty("totalCount").GetInt32().ShouldBeGreaterThanOrEqualTo(1);
        page.GetProperty("items")[0].TryGetProperty("hash", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task Admin_can_verify_the_audit_chain()
    {
        using var client = await AdminSession.SignInAsync(factory, "Admin");

        using var response = await client.PostAsync("/api/v1/admin/audit/verify");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.JsonAsync()).GetProperty("isValid").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task Manager_cannot_verify_the_audit_chain_by_default()
    {
        using var client = await AdminSession.SignInAsync(factory, "Manager");

        using var response = await client.PostAsync("/api/v1/admin/audit/verify");

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData("/api/v1/admin/customers")]
    [InlineData("/api/v1/admin/monthly-tickets")]
    [InlineData("/api/v1/admin/parking-sessions")]
    [InlineData("/api/v1/admin/dashboard")]
    [InlineData("/api/v1/admin/audit")]
    [InlineData("/api/v1/admin/shifts")]
    public async Task Staff_without_the_permission_is_refused(string path)
    {
        var staff = await AdminSession.CreateStaffWithPermissionsAsync(factory);
        using var client = await AdminSession.SignInAsync(factory, staff);

        using var response = await client.GetAsync(path);

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_single_permission_opens_only_its_own_area()
    {
        var staff = await AdminSession.CreateStaffWithPermissionsAsync(factory, Permissions.ShiftView);
        using var client = await AdminSession.SignInAsync(factory, staff);

        using var shifts = await client.GetAsync("/api/v1/admin/shifts");
        using var customers = await client.GetAsync("/api/v1/admin/customers");

        shifts.StatusCode.ShouldBe(HttpStatusCode.OK);
        customers.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Profile_lists_permissions_of_a_custom_role()
    {
        var staff = await AdminSession.CreateStaffWithPermissionsAsync(factory, Permissions.ReportView);
        using var client = await AdminSession.SignInAsync(factory, staff);

        using var response = await client.GetAsync("/api/v1/admin/me");

        var permissions = (await response.JsonAsync()).GetProperty("permissions").EnumerateArray().Select(p => p.GetString()).ToList();
        permissions.ShouldBe([Permissions.ReportView, Permissions.WebAdminPortal], ignoreOrder: true);
    }
}

using Microsoft.Extensions.DependencyInjection;
using SmartPS.Constants;
using SmartPS.DTOs.Parking;
using SmartPS.DTOs.Shifts;
using SmartPS.Models.Payment;
using SmartPS.Services.Authorization;
using SmartPS.Services.GateControl;
using SmartPS.Services.Incidents;
using SmartPS.Services.ParkingZones;
using SmartPS.Services.Payment;
using SmartPS.Services.Shifts;

namespace SmartPS.Tests.Integration;

/// <summary>
/// Q1: read functions of the payment, shift, user, incident, zone and gate services refuse a caller that is not signed in or
/// lacks the screen's permission (PermissionDeniedException), and run for a caller who has it. The payment webhook path stays
/// open (it runs without a signed-in user). ConfirmPaymentReceivedAsync needs Parking.CheckOut and audits the denial.
/// </summary>
[Collection(DatabaseCollection.Name)]
[Trait("Category", "Integration")]
public class ReadGuardTests : IClassFixture<SqlServerDatabaseFixture>
{
    private readonly SqlServerDatabaseFixture _db;

    public ReadGuardTests(SqlServerDatabaseFixture db)
    {
        _db = db;
    }

    private ServiceProvider Anonymous() => IntegrationServices.Create(_db);

    private async Task<ServiceProvider> WithoutGrantsAsync()
    {
        var role = await TestUsers.CreateRoleAsync(_db.Factory, TestUsers.UniqueName("nogrants"));
        var user = await TestUsers.CreateAsync(_db.Factory, role.RoleName);
        var sp = IntegrationServices.Create(_db);
        await sp.LoginAsync(user.Username);
        return sp;
    }

    private async Task<ServiceProvider> OperatorAsync()
    {
        var op = await TestUsers.CreateAsync(_db.Factory, "Operator");
        var sp = IntegrationServices.Create(_db);
        await sp.LoginAsync(op.Username);
        return sp;
    }

    private static IEnumerable<(string Name, Func<IServiceProvider, Task> Call)> Reads()
    {
        yield return ("Payment.GetStatus", sp => sp.GetRequiredService<IPaymentService>().GetPaymentStatusAsync(1));
        yield return ("Payment.Refresh", sp => sp.GetRequiredService<IPaymentService>().RefreshFromGatewayAsync(1));
        yield return ("Payment.History", sp => sp.GetRequiredService<IPaymentService>().GetPaymentHistoryAsync());
        yield return ("Payment.Details", sp => sp.GetRequiredService<IPaymentService>().GetPaymentDetailsAsync(1));
        yield return ("Shift.Active", sp => sp.GetRequiredService<IShiftService>().GetActiveShiftAsync(1));
        yield return ("Shift.History", sp => sp.GetRequiredService<IShiftService>().GetShiftHistoryAsync(new ShiftFilterRequest()));
        yield return ("Shift.Detail", sp => sp.GetRequiredService<IShiftService>().GetShiftDetailAsync(1));
        yield return ("Shift.Dashboard", sp => sp.GetRequiredService<IShiftService>().GetShiftDashboardAsync(1));
        yield return ("Shift.Transactions", sp => sp.GetRequiredService<IShiftService>().GetTransactionsAsync());
        yield return ("Auth.Users", sp => sp.Auth().GetUsersAsync());
        yield return ("Auth.Roles", sp => sp.Auth().GetRolesAsync());
        yield return ("Incident.List", sp => sp.GetRequiredService<IIncidentService>().GetIncidentsAsync());
        yield return ("Zone.List", sp => sp.GetRequiredService<IParkingZoneService>().GetZonesAsync());
        yield return ("Gate.ActiveSessions", sp => sp.GetRequiredService<IGateControlService>().GetActiveSessionsAsync());
        yield return ("Gate.AllSlots", sp => sp.GetRequiredService<IGateControlService>().GetAllSlotsAsync());
        yield return ("Gate.AllHistory", sp => sp.GetRequiredService<IGateControlService>().GetAllSessionsHistoryAsync());
        yield return ("Gate.History", sp => sp.GetRequiredService<IGateControlService>().GetSessionsHistoryAsync(new ParkingSessionHistoryFilterRequest { UserId = 1 }));
        yield return ("Gate.Calculate", sp => sp.GetRequiredService<IGateControlService>().CalculateCheckOutAsync("51A12345"));
        yield return ("Gate.Owner", sp => sp.GetRequiredService<IGateControlService>().FindVehicleOwnerAsync("51A12345"));
        yield return ("Gate.Ticket", sp => sp.GetRequiredService<IGateControlService>().FindActiveMonthlyTicketAsync("51A12345"));
        yield return ("Gate.Blacklist", sp => sp.GetRequiredService<IGateControlService>().CheckBlacklistAsync("51A12345"));
    }

    public static IEnumerable<object[]> ReadNames() => Reads().Select(r => new object[] { r.Name });

    private static Func<IServiceProvider, Task> Find(string name) => Reads().Single(r => r.Name == name).Call;

    [Theory]
    [MemberData(nameof(ReadNames))]
    public async Task Not_signed_in_is_refused(string name)
    {
        _db.RequireAvailable();
        using var sp = Anonymous();

        await Assert.ThrowsAsync<PermissionDeniedException>(() => Find(name)(sp));
    }

    [Theory]
    [MemberData(nameof(ReadNames))]
    public async Task Signed_in_without_permissions_is_refused(string name)
    {
        _db.RequireAvailable();
        using var sp = await WithoutGrantsAsync();

        await Assert.ThrowsAsync<PermissionDeniedException>(() => Find(name)(sp));
    }

    [Theory]
    [InlineData("Payment.GetStatus")]
    [InlineData("Payment.Refresh")]
    [InlineData("Payment.History")]
    [InlineData("Payment.Details")]
    [InlineData("Shift.Active")]
    [InlineData("Shift.History")]
    [InlineData("Shift.Detail")]
    [InlineData("Shift.Transactions")]
    [InlineData("Incident.List")]
    [InlineData("Zone.List")]
    [InlineData("Gate.ActiveSessions")]
    [InlineData("Gate.AllSlots")]
    [InlineData("Gate.History")]
    [InlineData("Gate.Calculate")]
    [InlineData("Gate.Owner")]
    [InlineData("Gate.Ticket")]
    [InlineData("Gate.Blacklist")]
    public async Task An_operator_with_the_screen_permission_can_read(string name)
    {
        _db.RequireAvailable();
        using var sp = await OperatorAsync();

        var ex = await Record.ExceptionAsync(() => Find(name)(sp));

        Assert.IsNotType<PermissionDeniedException>(ex);
    }

    [Fact]
    public async Task Users_list_is_open_to_the_shift_and_report_screens_but_roles_need_user_or_role_view()
    {
        _db.RequireAvailable();
        using var sp = await OperatorAsync(); // Operator: Shift.View + Report.View, no User.View / Role.View

        Assert.NotNull(await sp.Auth().GetUsersAsync());
        await Assert.ThrowsAsync<PermissionDeniedException>(() => sp.Auth().GetRolesAsync());
    }

    [Fact]
    public async Task Users_list_never_carries_password_hashes()
    {
        _db.RequireAvailable();
        using var sp = await OperatorAsync();

        var users = await sp.Auth().GetUsersAsync();

        Assert.NotEmpty(users);
        Assert.All(users, u => Assert.True(string.IsNullOrEmpty(u.PasswordHash)));
        Assert.All(users, u => Assert.NotNull(u.Role));
    }

    [Fact]
    public async Task A_denied_read_writes_an_ACCESS_DENIED_audit_row()
    {
        _db.RequireAvailable();
        using var sp = await WithoutGrantsAsync();
        var before = await AuditDb.MaxIdAsync(_db.Factory);

        await Assert.ThrowsAsync<PermissionDeniedException>(() => sp.GetRequiredService<IShiftService>().GetShiftHistoryAsync(new ShiftFilterRequest()));

        Assert.Single(await AuditDb.RowsAfterAsync(_db.Factory, before, AuditActions.AccessDenied));
    }

    // ---- ConfirmPaymentReceivedAsync ---------------------------------------------------------------------------------

    private async Task<(ServiceProvider Sp, int PaymentId, int UserId)> PendingQrAsync()
    {
        var op = await TestUsers.CreateAsync(_db.Factory, "Operator");
        var sp = IntegrationServices.Create(_db);
        await sp.LoginWithShiftAsync(op.Username);
        var plate = ParkingFlows.UniquePlate();
        await ParkingFlows.CheckInAsync(sp, plate);
        var calc = await sp.GetRequiredService<IGateControlService>().CalculateCheckOutAsync(plate);
        var created = await ParkingFlows.CreateVietQrAsync(sp, calc.ActiveSession!.SessionId, op.UserId);
        Assert.True(created.Success, created.Message);
        return (sp, created.PaymentId, op.UserId);
    }

    [Fact]
    public async Task Confirm_payment_received_is_denied_and_audited_without_the_checkout_permission()
    {
        _db.RequireAvailable();
        var (ownerSp, paymentId, _) = await PendingQrAsync();
        using var _ = ownerSp;
        using var outsider = await WithoutGrantsAsync();
        var before = await AuditDb.MaxIdAsync(_db.Factory);

        var result = await outsider.GetRequiredService<IPaymentService>().ConfirmPaymentReceivedAsync(paymentId);

        Assert.False(result.Success);
        Assert.True(result.IsPermissionDenied);
        Assert.Single(await AuditDb.RowsAfterAsync(_db.Factory, before, AuditActions.AccessDenied));
        var status = await ownerSp.GetRequiredService<IPaymentService>().GetPaymentStatusAsync(paymentId);
        Assert.NotEqual(PaymentStatus.Paid, status.Status);
    }

    [Fact]
    public async Task Confirm_payment_received_is_denied_when_nobody_is_signed_in()
    {
        _db.RequireAvailable();
        var (ownerSp, paymentId, _) = await PendingQrAsync();
        using var _ = ownerSp;
        using var anonymous = Anonymous();

        var result = await anonymous.GetRequiredService<IPaymentService>().ConfirmPaymentReceivedAsync(paymentId);

        Assert.True(result.IsPermissionDenied);
    }

    [Fact]
    public async Task Confirm_payment_received_rejects_an_actor_id_that_is_not_the_signed_in_user()
    {
        _db.RequireAvailable();
        var (sp, paymentId, userId) = await PendingQrAsync();
        using var _ = sp;

        var result = await sp.GetRequiredService<IPaymentService>().ConfirmPaymentReceivedAsync(paymentId, userId + 12345);

        Assert.True(result.IsPermissionDenied);
    }

    [Fact]
    public async Task Confirm_payment_received_works_for_the_signed_in_cashier_with_the_default_actor_id()
    {
        _db.RequireAvailable();
        var (sp, paymentId, _) = await PendingQrAsync();
        using var _ = sp;

        var result = await sp.GetRequiredService<IPaymentService>().ConfirmPaymentReceivedAsync(paymentId);

        Assert.True(result.Success, result.Message);
        Assert.Equal(PaymentStatus.Paid, result.Status);
    }
}

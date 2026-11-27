using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SmartPS.Constants;
using SmartPS.Models.GateControl;
using SmartPS.Models.Parking;
using SmartPS.Services.GateControl;

namespace SmartPS.Tests.Integration;

/// <summary>
/// Quy tắc vào bãi chốt ở đợt sửa B: bắt buộc có ca đang mở (F1), ép loại xe theo xe/vé đã đăng ký và không đoán loại cho
/// biển lạ (F3), chặn loại xe chưa có khu (F4), xe đạp không biển (loại 3) và giá chốt lúc xe vào.
/// </summary>
[Collection(DatabaseCollection.Name)]
[Trait("Category", "Integration")]
public class GateCheckInPolicyTests : IClassFixture<SqlServerDatabaseFixture>
{
    private readonly SqlServerDatabaseFixture _db;
    private readonly GateTestData _data;

    public GateCheckInPolicyTests(SqlServerDatabaseFixture db)
    {
        _db = db;
        _data = new GateTestData(db);
    }

    private async Task<(ServiceProvider Sp, int UserId)> OperatorAsync(bool openShift)
    {
        var op = await TestUsers.CreateAsync(_db.Factory, "Operator");
        var sp = IntegrationServices.Create(_db);
        if (openShift) await sp.LoginWithShiftAsync(op.Username);
        else await sp.LoginAsync(op.Username);
        return (sp, op.UserId);
    }

    private static IGateControlService Gate(IServiceProvider sp) => sp.GetRequiredService<IGateControlService>();

    private static Task<GateCheckInResult> CheckInAsync(IServiceProvider sp, string plate, int vehicleTypeId, string? note = null)
        => Gate(sp).ProcessCheckInAsync(new GateCheckInRequest { LicensePlate = plate, VehicleTypeId = vehicleTypeId, VehicleNote = note });

    // ---- F1: ca đang mở ----------------------------------------------------------------------------------------------

    [Fact]
    public async Task F1_check_in_without_an_open_shift_is_rejected_and_creates_no_session()
    {
        _db.RequireAvailable();
        var (sp, _) = await OperatorAsync(openShift: false);
        using var scope = sp;
        var vt = await _data.CreateIsolatedVehicleTypeAsync();
        await _data.CreateZoneAsync(ZoneAudience.Mixed, vt, 2);
        var plate = GateTestData.UniqueNormalizedPlate();

        var result = await CheckInAsync(sp, plate, vt);

        Assert.False(result.Success);
        Assert.Equal(CheckInRejectReason.NoOpenShift, result.RejectReason);
        Assert.Contains("mở ca", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, await _data.SessionCountForPlateAsync(plate));
    }

    [Fact]
    public async Task F1_check_in_succeeds_once_the_operator_has_opened_a_shift()
    {
        _db.RequireAvailable();
        var (sp, _) = await OperatorAsync(openShift: true);
        using var scope = sp;
        var vt = await _data.CreateIsolatedVehicleTypeAsync();
        await _data.CreateZoneAsync(ZoneAudience.Mixed, vt, 2);

        var result = await CheckInAsync(sp, GateTestData.UniqueNormalizedPlate(), vt);

        Assert.True(result.Success, result.Message);
    }

    // ---- F3: loại xe -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task F3_unknown_plate_without_a_vehicle_type_is_rejected_instead_of_defaulting_to_the_first_type()
    {
        _db.RequireAvailable();
        var (sp, _) = await OperatorAsync(openShift: true);
        using var scope = sp;
        var plate = GateTestData.UniqueNormalizedPlate();

        var result = await CheckInAsync(sp, plate, 0);

        Assert.False(result.Success);
        Assert.Equal(CheckInRejectReason.VehicleTypeRequired, result.RejectReason);
        Assert.Equal(0, await _data.SessionCountForPlateAsync(plate));
    }

    [Fact]
    public async Task F3_registered_vehicle_is_forced_to_its_own_type_and_the_result_says_so()
    {
        _db.RequireAvailable();
        var (sp, _) = await OperatorAsync(openShift: true);
        using var scope = sp;
        var registeredType = await _data.CreateIsolatedVehicleTypeAsync();
        var chosenType = await _data.CreateIsolatedVehicleTypeAsync();
        await _data.CreateZoneAsync(ZoneAudience.Mixed, registeredType, 2);
        await _data.CreateZoneAsync(ZoneAudience.Mixed, chosenType, 2);
        var owner = await _data.CreateResidentAsync(registeredType);

        var result = await CheckInAsync(sp, owner.NormalizedPlate, chosenType);

        Assert.True(result.Success, result.Message);
        Assert.Equal(registeredType, result.Session!.VehicleTypeId);
        Assert.True(result.VehicleTypeForced);
        Assert.NotNull(result.ForcedVehicleTypeName);
        Assert.Contains(result.ForcedVehicleTypeName!, result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task F3_registered_vehicle_with_no_type_chosen_takes_its_registered_type()
    {
        _db.RequireAvailable();
        var (sp, _) = await OperatorAsync(openShift: true);
        using var scope = sp;
        var registeredType = await _data.CreateIsolatedVehicleTypeAsync();
        await _data.CreateZoneAsync(ZoneAudience.Mixed, registeredType, 2);
        var owner = await _data.CreateResidentAsync(registeredType);

        var result = await CheckInAsync(sp, owner.NormalizedPlate, 0);

        Assert.True(result.Success, result.Message);
        Assert.Equal(registeredType, result.Session!.VehicleTypeId);
        Assert.False(result.VehicleTypeForced);
    }

    [Fact]
    public async Task F3_monthly_ticket_forces_the_ticket_type_instead_of_treating_the_plate_as_a_visitor()
    {
        _db.RequireAvailable();
        var (sp, _) = await OperatorAsync(openShift: true);
        using var scope = sp;
        var ticketType = await _data.CreateIsolatedVehicleTypeAsync();
        var chosenType = await _data.CreateIsolatedVehicleTypeAsync();
        await _data.CreateZoneAsync(ZoneAudience.Mixed, ticketType, 2);
        await _data.CreateZoneAsync(ZoneAudience.Mixed, chosenType, 2);
        var owner = await _data.CreateExternalAsync(ticketType, withTicket: true);

        var result = await CheckInAsync(sp, owner.NormalizedPlate, chosenType);

        Assert.True(result.Success, result.Message);
        Assert.Equal(ticketType, result.Session!.VehicleTypeId);
        Assert.True(result.IsMonthlyTicket);
        Assert.True(result.VehicleTypeForced);
    }

    // ---- F4: loại xe chưa có khu ----------------------------------------------------------------------------------

    [Fact]
    public async Task F4_vehicle_type_with_no_zone_is_rejected_with_a_clear_message()
    {
        _db.RequireAvailable();
        var (sp, _) = await OperatorAsync(openShift: true);
        using var scope = sp;
        var vt = await _data.CreateIsolatedVehicleTypeAsync();
        var plate = GateTestData.UniqueNormalizedPlate();

        var result = await CheckInAsync(sp, plate, vt);

        Assert.False(result.Success);
        Assert.Equal(CheckInRejectReason.NoZoneForVehicleType, result.RejectReason);
        Assert.Contains("chưa có khu đỗ", result.Message, StringComparison.Ordinal);
        Assert.Equal(0, await _data.SessionCountForPlateAsync(plate));
    }

    [Fact]
    public async Task F4_the_seeded_bicycle_type_has_a_zone_so_it_can_check_in()
    {
        _db.RequireAvailable();
        var (sp, userId) = await OperatorAsync(openShift: true);
        using var scope = sp;

        var result = await CheckInAsync(sp, GateTestData.UniqueNormalizedPlate(), VehicleTypeIds.Bicycle);

        Assert.True(result.Success, result.Message);
        Assert.NotNull(result.Session!.SlotId);
        Assert.StartsWith("C-", result.AssignedSlotCode, StringComparison.Ordinal);
        await FreeAsync(sp, result.Session.LicensePlate, userId);
    }

    // ---- Xe đạp không biển ----------------------------------------------------------------------------------------

    private static async Task FreeAsync(IServiceProvider sp, string plate, int userId)
    {
        var calc = await Gate(sp).CalculateCheckOutAsync(plate);
        Assert.True(calc.Success, calc.Message);
        var done = await Gate(sp).CompleteCheckOutAsync(new GateCheckOutRequest
        {
            SessionId = calc.ActiveSession!.SessionId,
            ActorUserId = userId,
            PaymentMethod = calc.TotalFee > 0 ? PaymentMethod.Cash : PaymentMethod.Free
        });
        Assert.True(done.Success, done.Message);
    }

    [Fact]
    public async Task Bicycle_without_a_plate_gets_a_unique_identifier_keeps_the_note_and_checks_out_by_identifier()
    {
        _db.RequireAvailable();
        var (sp, userId) = await OperatorAsync(openShift: true);
        using var scope = sp;

        var first = await CheckInAsync(sp, string.Empty, VehicleTypeIds.Bicycle, "  Xe đạp địa hình màu đỏ  ");
        var second = await CheckInAsync(sp, "   ", VehicleTypeIds.Bicycle, "Xe đạp điện màu trắng");

        Assert.True(first.Success, first.Message);
        Assert.True(second.Success, second.Message);
        var idA = first.Session!.LicensePlate;
        var idB = second.Session!.LicensePlate;
        Assert.Matches(@"^XD-\d{6}-\d{4}$", idA);
        Assert.Matches(@"^XD-\d{6}-\d{4}$", idB);
        Assert.NotEqual(idA, idB);
        Assert.True(first.Session.SessionId > 0);

        await using (var ctx = _db.CreateContext())
        {
            var stored = await ctx.ParkingSessions.AsNoTracking().SingleAsync(s => s.SessionId == first.Session.SessionId);
            Assert.Equal("Xe đạp địa hình màu đỏ", stored.VehicleNote);
            Assert.Equal(idA, stored.LicensePlate);
        }

        // Check-out tìm theo mã định danh (kể cả khi gõ thường/có dấu gạch)
        var calc = await Gate(sp).CalculateCheckOutAsync(idA.ToLowerInvariant());
        Assert.True(calc.Success, calc.Message);
        Assert.Equal(first.Session.SessionId, calc.ActiveSession!.SessionId);

        await FreeAsync(sp, idA, userId);
        await FreeAsync(sp, idB, userId);
    }

    [Fact]
    public async Task Bicycle_without_a_plate_and_without_a_note_is_rejected()
    {
        _db.RequireAvailable();
        var (sp, _) = await OperatorAsync(openShift: true);
        using var scope = sp;

        var result = await CheckInAsync(sp, string.Empty, VehicleTypeIds.Bicycle, "   ");

        Assert.False(result.Success);
        Assert.Equal(CheckInRejectReason.VehicleNoteRequired, result.RejectReason);
    }

    [Fact]
    public async Task Other_vehicle_types_still_need_a_plate()
    {
        _db.RequireAvailable();
        var (sp, _) = await OperatorAsync(openShift: true);
        using var scope = sp;
        var motorbike = await _data.MotorbikeTypeIdAsync();

        var result = await CheckInAsync(sp, string.Empty, motorbike, "ghi chú không thay được biển số");

        Assert.False(result.Success);
        Assert.Equal(CheckInRejectReason.EmptyPlate, result.RejectReason);
    }

    // ---- Giá chốt lúc xe vào --------------------------------------------------------------------------------------

    private async Task<int> AddVersionAsync(int vehicleTypeId, int number, decimal block, decimal daily)
    {
        await using var ctx = _db.CreateContext();
        var version = new PricingPolicyVersion
        {
            VehicleTypeId = vehicleTypeId,
            VersionNumber = number,
            Block4hPrice = block,
            DailyPrice = daily,
            Monthly1Price = 100_000m,
            Monthly3Price = 285_000m,
            Monthly6Price = 540_000m
        };
        ctx.PricingPolicyVersions.Add(version);
        await ctx.SaveChangesAsync();
        return version.VersionId;
    }

    [Fact]
    public async Task Pricing_changed_after_check_in_is_ignored_for_that_vehicle_but_applies_to_later_vehicles()
    {
        _db.RequireAvailable();
        var (sp, userId) = await OperatorAsync(openShift: true);
        using var scope = sp;
        var vt = await _data.CreateIsolatedVehicleTypeAsync(block4hPrice: 7_000m, dailyPrice: 31_000m);
        await _data.CreateZoneAsync(ZoneAudience.Mixed, vt, 4);
        var v1 = await AddVersionAsync(vt, 1, 7_000m, 31_000m);

        var early = await CheckInAsync(sp, GateTestData.UniqueNormalizedPlate(), vt);
        Assert.True(early.Success, early.Message);
        await _data.SetSessionCheckInAsync(early.Session!.SessionId, DateTime.UtcNow.AddHours(-3));

        // Đổi giá khi xe đang gửi
        await _db.ExecuteAsync("UPDATE \"PricingRules\" SET \"Block4hPrice\" = 10000, \"DailyPrice\" = 40000 WHERE \"VehicleTypeId\" = @vt", ("vt", vt));
        var v2 = await AddVersionAsync(vt, 2, 10_000m, 40_000m);

        var late = await CheckInAsync(sp, GateTestData.UniqueNormalizedPlate(), vt);
        Assert.True(late.Success, late.Message);
        await _data.SetSessionCheckInAsync(late.Session!.SessionId, DateTime.UtcNow.AddHours(-3));

        await using (var ctx = _db.CreateContext())
        {
            Assert.Equal(v1, (await ctx.ParkingSessions.AsNoTracking().SingleAsync(s => s.SessionId == early.Session.SessionId)).PricingPolicyVersionId);
            Assert.Equal(v2, (await ctx.ParkingSessions.AsNoTracking().SingleAsync(s => s.SessionId == late.Session.SessionId)).PricingPolicyVersionId);
        }

        var earlyCalc = await Gate(sp).CalculateCheckOutAsync(early.Session.LicensePlate);
        var lateCalc = await Gate(sp).CalculateCheckOutAsync(late.Session.LicensePlate);
        Assert.Equal(7_000m, earlyCalc.TotalFee);
        Assert.Equal(10_000m, lateCalc.TotalFee);

        var done = await Gate(sp).CompleteCheckOutAsync(new GateCheckOutRequest
        {
            SessionId = early.Session.SessionId,
            ActorUserId = userId,
            PaymentMethod = PaymentMethod.Cash
        });
        Assert.True(done.Success, done.Message);
        Assert.Equal(7_000m, done.CompletedSession!.TotalFee);
        Assert.Equal(v1, done.CompletedSession.PricingPolicyVersionId);
    }

    [Fact]
    public async Task Session_without_a_snapshot_version_is_priced_with_the_current_rule_as_before()
    {
        _db.RequireAvailable();
        var (sp, _) = await OperatorAsync(openShift: true);
        using var scope = sp;
        var vt = await _data.CreateIsolatedVehicleTypeAsync(block4hPrice: 7_000m, dailyPrice: 31_000m);
        await _data.CreateZoneAsync(ZoneAudience.Mixed, vt, 2);
        var entry = await CheckInAsync(sp, GateTestData.UniqueNormalizedPlate(), vt);
        Assert.True(entry.Success, entry.Message);
        Assert.Null(entry.Session!.PricingPolicyVersionId);
        await _data.SetSessionCheckInAsync(entry.Session.SessionId, DateTime.UtcNow.AddHours(-3));
        await _db.ExecuteAsync("UPDATE \"PricingRules\" SET \"Block4hPrice\" = 9000 WHERE \"VehicleTypeId\" = @vt", ("vt", vt));

        var calc = await Gate(sp).CalculateCheckOutAsync(entry.Session.LicensePlate);

        Assert.Equal(9_000m, calc.TotalFee);
    }
}

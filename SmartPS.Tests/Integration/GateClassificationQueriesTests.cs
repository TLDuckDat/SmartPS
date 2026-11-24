using SmartPS.Models.GateControl;
using SmartPS.Models.Parking;
using SmartPS.Services.GateControl;

namespace SmartPS.Tests.Integration;

/// <summary>Truy vấn chỉ-đọc của luồng phân loại ở cổng: danh sách đen, phiên đang gửi, phân loại đầu-cuối.</summary>
[Collection(DatabaseCollection.Name)]
[Trait("Category", "Integration")]
public class GateClassificationQueriesTests : IClassFixture<SqlServerDatabaseFixture>
{
    private readonly SqlServerDatabaseFixture _db;
    private readonly GateTestData _data;

    public GateClassificationQueriesTests(SqlServerDatabaseFixture db)
    {
        _db = db;
        _data = new GateTestData(db);
    }

    private async Task<int> AddSessionAsync(string rawPlate, int vehicleTypeId, SessionStatus status)
    {
        await using var ctx = _db.CreateContext();
        var session = new ParkingSession
        {
            TicketCode = "T" + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant(),
            LicensePlate = rawPlate,
            VehicleTypeId = vehicleTypeId,
            Status = status,
            CheckInTime = DateTime.UtcNow.AddHours(-1),
            CheckOutTime = status == SessionStatus.Active ? null : DateTime.UtcNow
        };
        ctx.ParkingSessions.Add(session);
        await ctx.SaveChangesAsync();
        return session.SessionId;
    }

    [Fact]
    public async Task Blacklist_matches_raw_stored_plate_by_normalized_form()
    {
        _db.RequireAvailable();
        var plate = GateTestData.UniqueNormalizedPlate();
        await _data.AddBlacklistAsync(GateTestData.Decorate(plate), "Nợ phí");

        await using var ctx = _db.CreateContext();
        var match = await GateClassificationQueries.FindActiveBlacklistAsync(ctx, plate);

        Assert.NotNull(match);
        Assert.Equal(plate, match!.NormalizedPlate);
        Assert.Equal("Nợ phí", match.Reason);
    }

    [Fact]
    public async Task Blacklist_ignores_inactive_entries_and_unknown_plates()
    {
        _db.RequireAvailable();
        var plate = GateTestData.UniqueNormalizedPlate();
        await _data.AddBlacklistAsync(GateTestData.Raw(plate), "cũ", isActive: false);

        await using var ctx = _db.CreateContext();
        Assert.Null(await GateClassificationQueries.FindActiveBlacklistAsync(ctx, plate));
        Assert.Null(await GateClassificationQueries.FindActiveBlacklistAsync(ctx, GateTestData.UniqueNormalizedPlate()));
    }

    [Fact]
    public async Task Blacklist_returns_the_newest_active_entry_when_several_match()
    {
        _db.RequireAvailable();
        var plate = GateTestData.UniqueNormalizedPlate();
        await _data.AddBlacklistAsync(GateTestData.Raw(plate), "lý do cũ");
        await Task.Delay(30);
        await _data.AddBlacklistAsync(GateTestData.Decorate(plate), "lý do mới");

        await using var ctx = _db.CreateContext();
        var match = await GateClassificationQueries.FindActiveBlacklistAsync(ctx, plate);

        Assert.Equal("lý do mới", match!.Reason);
    }

    [Fact]
    public async Task Reactivated_blacklist_entry_blocks_again()
    {
        _db.RequireAvailable();
        var plate = GateTestData.UniqueNormalizedPlate();
        var id = await _data.AddBlacklistAsync(GateTestData.Raw(plate), "r", isActive: false);

        await using (var ctx = _db.CreateContext())
        {
            Assert.Null(await GateClassificationQueries.FindActiveBlacklistAsync(ctx, plate));
        }

        await _data.SetBlacklistActiveAsync(id, true);
        await using (var ctx = _db.CreateContext())
        {
            Assert.NotNull(await GateClassificationQueries.FindActiveBlacklistAsync(ctx, plate));
        }
    }

    [Fact]
    public async Task HasActiveSession_is_true_only_for_active_sessions_of_the_same_normalized_plate()
    {
        _db.RequireAvailable();
        var vt = await _data.CreateIsolatedVehicleTypeAsync();
        var active = GateTestData.UniqueNormalizedPlate();
        var completed = GateTestData.UniqueNormalizedPlate();
        await AddSessionAsync(GateTestData.Decorate(active), vt, SessionStatus.Active);
        await AddSessionAsync(GateTestData.Raw(completed), vt, SessionStatus.Completed);

        await using var ctx = _db.CreateContext();
        Assert.True(await GateClassificationQueries.HasActiveSessionAsync(ctx, active));
        Assert.False(await GateClassificationQueries.HasActiveSessionAsync(ctx, completed));
        Assert.False(await GateClassificationQueries.HasActiveSessionAsync(ctx, GateTestData.UniqueNormalizedPlate()));
    }

    [Fact]
    public async Task Classify_unknown_plate_is_visitor()
    {
        _db.RequireAvailable();
        var plate = GateTestData.UniqueNormalizedPlate();
        var vt = await _data.CreateIsolatedVehicleTypeAsync();

        await using var ctx = _db.CreateContext();
        var result = await GateClassificationQueries.ClassifyAsync(ctx, new PlateOwnershipReader(), null, plate, vt, DateTime.UtcNow);

        Assert.Equal(VehicleCategory.Visitor, result.Category);
        Assert.Null(result.Owner is { HasOwner: true } ? result.Owner : null);
    }

    [Fact]
    public async Task Classify_blacklist_wins_over_resident_with_valid_ticket()
    {
        _db.RequireAvailable();
        var vt = await _data.CreateIsolatedVehicleTypeAsync();
        var owner = await _data.CreateResidentAsync(vt, withTicket: true);
        await _data.AddBlacklistAsync(owner.RawPlate, "vi phạm");

        await using var ctx = _db.CreateContext();
        var blacklist = await GateClassificationQueries.FindActiveBlacklistAsync(ctx, owner.NormalizedPlate);
        var result = await GateClassificationQueries.ClassifyAsync(ctx, new PlateOwnershipReader(), blacklist, owner.NormalizedPlate, vt, DateTime.UtcNow);

        Assert.Equal(VehicleCategory.Blacklisted, result.Category);
        Assert.True(result.IsBlacklisted);
    }

    [Fact]
    public async Task Classify_resident_with_active_household()
    {
        _db.RequireAvailable();
        var vt = await _data.CreateIsolatedVehicleTypeAsync();
        var owner = await _data.CreateResidentAsync(vt);

        await using var ctx = _db.CreateContext();
        var result = await GateClassificationQueries.ClassifyAsync(ctx, new PlateOwnershipReader(), null, owner.NormalizedPlate, vt, DateTime.UtcNow);

        Assert.True(result.IsResident);
    }

    [Fact]
    public async Task Classify_external_with_valid_ticket_is_monthly_pass_and_expired_ticket_is_visitor()
    {
        _db.RequireAvailable();
        var vt = await _data.CreateIsolatedVehicleTypeAsync();
        var owner = await _data.CreateExternalAsync(vt, withTicket: true);

        await using (var ctx = _db.CreateContext())
        {
            var pass = await GateClassificationQueries.ClassifyAsync(ctx, new PlateOwnershipReader(), null, owner.NormalizedPlate, vt, DateTime.UtcNow);
            Assert.True(pass.IsMonthlyPass);
            Assert.False(pass.IsResident);
        }

        await using (var ctx = _db.CreateContext())
        {
            var later = await GateClassificationQueries.ClassifyAsync(ctx, new PlateOwnershipReader(), null, owner.NormalizedPlate, vt, DateTime.UtcNow.AddYears(5));
            Assert.False(later.IsMonthlyPass);
            Assert.Equal(VehicleCategory.Visitor, later.Category);
        }
    }
}

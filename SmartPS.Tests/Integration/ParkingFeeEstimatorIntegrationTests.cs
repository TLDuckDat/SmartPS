using SmartPS.Models.Parking;
using SmartPS.Services.GateControl;
using SmartPS.Services.Pricing;

namespace SmartPS.Tests.Integration;

[Collection(DatabaseCollection.Name)]
[Trait("Category", "Integration")]
public class ParkingFeeEstimatorIntegrationTests : IClassFixture<SqlServerDatabaseFixture>
{
    private readonly SqlServerDatabaseFixture _db;
    private readonly GateTestData _data;

    public ParkingFeeEstimatorIntegrationTests(SqlServerDatabaseFixture db)
    {
        _db = db;
        _data = new GateTestData(db);
    }

    private ParkingFeeEstimator Estimator() => new(_db.Factory, new StandardParkingFeeCalculator());

    private async Task<ParkingSession> AddSessionAsync(string rawPlate, int vehicleTypeId, SessionStatus status = SessionStatus.Active, bool monthly = false)
    {
        await using var ctx = _db.CreateContext();
        var session = new ParkingSession
        {
            TicketCode = "T" + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant(),
            LicensePlate = rawPlate,
            VehicleTypeId = vehicleTypeId,
            Status = status,
            IsMonthlyPass = monthly,
            CheckInTime = DateTime.UtcNow.AddHours(-5)
        };
        ctx.ParkingSessions.Add(session);
        await ctx.SaveChangesAsync();
        return session;
    }

    [Fact]
    public async Task Active_session_gets_the_current_pricing_rule_of_its_vehicle_type()
    {
        _db.RequireAvailable();
        var vt = await _data.CreateIsolatedVehicleTypeAsync(block4hPrice: 7_000m, dailyPrice: 40_000m);
        var session = await AddSessionAsync(GateTestData.Raw(GateTestData.UniqueNormalizedPlate()), vt);

        var contexts = await Estimator().ResolveContextsAsync(new[] { session });

        var context = Assert.Single(contexts).Value;
        Assert.Equal(7_000m, context.Policy.Block4hPrice);
        Assert.Equal(40_000m, context.Policy.DailyPrice);
        Assert.Null(context.MonthlyPass);
        Assert.False(context.IsOverQuota);

        // 5 giờ gửi = 2 khung 4 giờ
        Assert.Equal(14_000m, Estimator().Estimate(session, context, DateTime.UtcNow));
    }

    [Fact]
    public async Task Non_active_sessions_are_left_out()
    {
        _db.RequireAvailable();
        var vt = await _data.CreateIsolatedVehicleTypeAsync();
        var active = await AddSessionAsync(GateTestData.Raw(GateTestData.UniqueNormalizedPlate()), vt);
        var done = await AddSessionAsync(GateTestData.Raw(GateTestData.UniqueNormalizedPlate()), vt, SessionStatus.Completed);

        var contexts = await Estimator().ResolveContextsAsync(new[] { active, done });

        Assert.Equal(new[] { active.SessionId }, contexts.Keys.ToArray());
    }

    [Fact]
    public async Task Monthly_session_with_valid_ticket_is_estimated_as_free()
    {
        _db.RequireAvailable();
        var vt = await _data.CreateIsolatedVehicleTypeAsync();
        var owner = await _data.CreateExternalAsync(vt, withTicket: true);
        var session = await AddSessionAsync(owner.RawPlate, vt, monthly: true);

        var contexts = await Estimator().ResolveContextsAsync(new[] { session });
        var context = contexts[session.SessionId];

        Assert.NotNull(context.MonthlyPass);
        Assert.Equal(0m, Estimator().Estimate(session, context, DateTime.UtcNow));
    }

    [Fact]
    public async Task Cancelled_token_aborts_resolution()
    {
        _db.RequireAvailable();
        var vt = await _data.CreateIsolatedVehicleTypeAsync();
        var session = await AddSessionAsync(GateTestData.Raw(GateTestData.UniqueNormalizedPlate()), vt);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Estimator().ResolveContextsAsync(new[] { session }, cts.Token));
    }
}

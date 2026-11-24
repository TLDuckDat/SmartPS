using Microsoft.EntityFrameworkCore;
using SmartPS.Data;
using SmartPS.Models.Parking;
using SmartPS.Services.GateControl;
using SmartPS.Services.Pricing;

namespace SmartPS.Tests.Unit;

/// <summary>Phí tạm tính: dùng đúng bộ tính cước của lúc xe ra, không truy cập CSDL khi tính.</summary>
public class ParkingFeeEstimatorTests
{
    private sealed class ThrowingFactory : IDbContextFactory<SmartPsDbContext>
    {
        public SmartPsDbContext CreateDbContext() => throw new InvalidOperationException("database must not be used");
    }

    private static readonly DateTime Entry = new(2026, 11, 10, 3, 0, 0, DateTimeKind.Utc);

    private static readonly PricingPolicy Policy = new()
    {
        VehicleTypeId = 1,
        Block4hPrice = 5000m,
        DailyPrice = 25000m,
        GracePeriodMinutes = 15,
        OvernightSurcharge = 0m,
        OverQuotaDailyPrice = 30000m
    };

    private static ParkingFeeEstimator NewEstimator() => new(new ThrowingFactory(), new StandardParkingFeeCalculator());

    private static ParkingSession Session() => new()
    {
        SessionId = 1,
        LicensePlate = "51F12345",
        VehicleTypeId = 1,
        CheckInTime = Entry,
        Status = SessionStatus.Active
    };

    [Fact]
    public void Constructor_rejects_null_dependencies()
    {
        Assert.Throws<ArgumentNullException>(() => new ParkingFeeEstimator(null!, new StandardParkingFeeCalculator()));
        Assert.Throws<ArgumentNullException>(() => new ParkingFeeEstimator(new ThrowingFactory(), null!));
    }

    [Fact]
    public void Estimate_is_zero_inside_grace_period()
    {
        var fee = NewEstimator().Estimate(Session(), new PricingContext(Policy, null, false), Entry.AddMinutes(10));
        Assert.Equal(0m, fee);
    }

    [Fact]
    public void Estimate_charges_one_block_just_after_grace_and_more_over_time()
    {
        var estimator = NewEstimator();
        var context = new PricingContext(Policy, null, false);
        Assert.Equal(5000m, estimator.Estimate(Session(), context, Entry.AddMinutes(16)));
        Assert.Equal(10000m, estimator.Estimate(Session(), context, Entry.AddHours(4).AddMinutes(1)));
    }

    [Fact]
    public void Estimate_is_free_for_a_valid_monthly_pass()
    {
        var pass = new MonthlyPassInfo(Entry.AddDays(-5), Entry.AddDays(20), MonthlyTicketStatus.Active);
        var fee = NewEstimator().Estimate(Session(), new PricingContext(Policy, pass, false), Entry.AddHours(6));
        Assert.Equal(0m, fee);
    }

    [Fact]
    public void Estimate_uses_over_quota_daily_price_when_vehicle_is_over_quota()
    {
        var normal = NewEstimator().Estimate(Session(), new PricingContext(Policy, null, false), Entry.AddHours(8));
        var over = NewEstimator().Estimate(Session(), new PricingContext(Policy, null, true), Entry.AddHours(8));
        Assert.True(over > normal, $"over-quota {over} should exceed normal {normal}");
    }

    [Fact]
    public void Estimate_rejects_null_arguments()
    {
        var estimator = NewEstimator();
        var context = new PricingContext(Policy, null, false);
        Assert.Throws<ArgumentNullException>(() => estimator.Estimate(null!, context, Entry));
        Assert.Throws<ArgumentNullException>(() => estimator.Estimate(Session(), null!, Entry));
    }

    [Fact]
    public async Task ResolveContexts_rejects_null_and_skips_database_when_nothing_is_active()
    {
        var estimator = NewEstimator();
        await Assert.ThrowsAsync<ArgumentNullException>(() => estimator.ResolveContextsAsync(null!));

        var finished = new ParkingSession { SessionId = 5, Status = SessionStatus.Completed };
        var unsaved = new ParkingSession { SessionId = 0, Status = SessionStatus.Active };
        var result = await estimator.ResolveContextsAsync(new[] { finished, unsaved });
        Assert.Empty(result);
    }
}

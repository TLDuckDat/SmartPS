using Microsoft.EntityFrameworkCore;
using SmartPS.Models.Parking;
using SmartPS.Models.Shifts;
using SmartPS.Services.Common;
using SmartPS.Services.Shifts;

namespace SmartPS.Tests.Integration;

/// <summary>Sổ cái ca: tìm ca đang mở, ghi phí gửi xe đúng một lần cho mỗi phiên, sinh mã giao dịch liên tục.</summary>
[Collection(DatabaseCollection.Name)]
[Trait("Category", "Integration")]
public class ShiftAccountingTests : IClassFixture<SqlServerDatabaseFixture>
{
    private readonly SqlServerDatabaseFixture _db;
    private readonly GateTestData _data;

    public ShiftAccountingTests(SqlServerDatabaseFixture db)
    {
        _db = db;
        _data = new GateTestData(db);
    }

    private async Task<Shift> AddShiftAsync(int userId, ShiftStatus status = ShiftStatus.Active)
    {
        await using var ctx = _db.CreateContext();
        var shift = new Shift { OpenedByUserId = userId, BeginningCash = 0m, Status = status, OpenedAt = DateTime.UtcNow };
        ctx.Shifts.Add(shift);
        await ctx.SaveChangesAsync();
        return shift;
    }

    private async Task<int> AddSessionAsync()
    {
        var vt = await _data.CreateIsolatedVehicleTypeAsync();
        await using var ctx = _db.CreateContext();
        var session = new ParkingSession
        {
            TicketCode = "T" + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant(),
            LicensePlate = GateTestData.UniqueNormalizedPlate(),
            VehicleTypeId = vt,
            CheckInTime = DateTime.UtcNow.AddHours(-1)
        };
        ctx.ParkingSessions.Add(session);
        await ctx.SaveChangesAsync();
        return session.SessionId;
    }

    [Fact]
    public async Task FindActiveShift_returns_null_for_non_positive_actor()
    {
        _db.RequireAvailable();
        await using var ctx = _db.CreateContext();
        Assert.Null(await ShiftAccounting.FindActiveShiftAsync(ctx, 0, CancellationToken.None));
        Assert.Null(await ShiftAccounting.FindActiveShiftAsync(ctx, -3, CancellationToken.None));
    }

    [Fact]
    public async Task FindActiveShift_returns_only_the_actors_active_shift()
    {
        _db.RequireAvailable();
        var a = await TestUsers.CreateAsync(_db.Factory, "Operator");
        var b = await TestUsers.CreateAsync(_db.Factory, "Operator");
        var locked = await AddShiftAsync(a.UserId, ShiftStatus.Locked);
        var active = await AddShiftAsync(a.UserId);

        await using var ctx = _db.CreateContext();
        var found = await ShiftAccounting.FindActiveShiftAsync(ctx, a.UserId, CancellationToken.None);

        Assert.Equal(active.ShiftId, found!.ShiftId);
        Assert.NotEqual(locked.ShiftId, found.ShiftId);
        Assert.Null(await ShiftAccounting.FindActiveShiftAsync(ctx, b.UserId, CancellationToken.None));
    }

    [Fact]
    public async Task FindActiveShift_ignores_locked_and_reviewed_shifts()
    {
        _db.RequireAvailable();
        var user = await TestUsers.CreateAsync(_db.Factory, "Operator");
        await AddShiftAsync(user.UserId, ShiftStatus.Locked);
        await AddShiftAsync(user.UserId, ShiftStatus.Reviewed);

        await using var ctx = _db.CreateContext();
        Assert.Null(await ShiftAccounting.FindActiveShiftAsync(ctx, user.UserId, CancellationToken.None));
    }

    [Fact]
    public async Task AddParkingFee_records_amount_method_reference_and_a_new_code()
    {
        _db.RequireAvailable();
        var user = await TestUsers.CreateAsync(_db.Factory, "Operator");
        var shift = await AddShiftAsync(user.UserId);
        var sessionId = await AddSessionAsync();

        await using (var ctx = _db.CreateContext())
        {
            await ShiftAccounting.AddParkingFeeAsync(ctx, shift, user.UserId, sessionId, PaymentMethod.Cash, 15_000m, "REF-1", CancellationToken.None);
            await ctx.SaveChangesAsync();
        }

        await using var read = _db.CreateContext();
        var tx = await read.FinancialTransactions.SingleAsync(t => t.ParkingSessionId == sessionId);
        Assert.Equal(FinancialTransactionType.ParkingFee, tx.Type);
        Assert.Equal(PaymentMethod.Cash, tx.PaymentMethod);
        Assert.Equal(15_000m, tx.Amount);
        Assert.Equal("REF-1", tx.ReferenceCode);
        Assert.Equal(shift.ShiftId, tx.ShiftId);
        Assert.Equal(user.UserId, tx.CreatedByUserId);
        Assert.StartsWith(DocumentCodes.DailyPrefix(DocumentCodes.FinancialTransaction, DateTime.UtcNow), tx.TransactionCode);
    }

    [Fact]
    public async Task AddParkingFee_for_free_payment_is_stored_as_zero_whatever_the_amount()
    {
        _db.RequireAvailable();
        var user = await TestUsers.CreateAsync(_db.Factory, "Operator");
        var shift = await AddShiftAsync(user.UserId);
        var sessionId = await AddSessionAsync();

        await using (var ctx = _db.CreateContext())
        {
            await ShiftAccounting.AddParkingFeeAsync(ctx, shift, user.UserId, sessionId, PaymentMethod.Free, 99_000m, null, CancellationToken.None);
            await ctx.SaveChangesAsync();
        }

        await using var read = _db.CreateContext();
        Assert.Equal(0m, await read.FinancialTransactions.Where(t => t.ParkingSessionId == sessionId).Select(t => t.Amount).SingleAsync());
    }

    [Fact]
    public async Task AddParkingFee_refuses_to_charge_the_same_session_twice()
    {
        _db.RequireAvailable();
        var user = await TestUsers.CreateAsync(_db.Factory, "Operator");
        var shift = await AddShiftAsync(user.UserId);
        var sessionId = await AddSessionAsync();

        await using (var ctx = _db.CreateContext())
        {
            await ShiftAccounting.AddParkingFeeAsync(ctx, shift, user.UserId, sessionId, PaymentMethod.Cash, 5_000m, null, CancellationToken.None);
            await ctx.SaveChangesAsync();
        }

        await using var again = _db.CreateContext();
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ShiftAccounting.AddParkingFeeAsync(again, shift, user.UserId, sessionId, PaymentMethod.VietQR, 5_000m, null, CancellationToken.None));
        Assert.Equal("Phiên gửi xe này đã có giao dịch thu phí.", ex.Message);
        Assert.Equal(1, await again.FinancialTransactions.CountAsync(t => t.ParkingSessionId == sessionId));
    }

    [Fact]
    public async Task NewCode_counts_saved_and_pending_transactions_so_codes_never_repeat()
    {
        _db.RequireAvailable();
        var user = await TestUsers.CreateAsync(_db.Factory, "Operator");
        var shift = await AddShiftAsync(user.UserId);
        var nowUtc = DateTime.UtcNow;
        var prefix = DocumentCodes.DailyPrefix(DocumentCodes.FinancialTransaction, nowUtc);

        await using var ctx = _db.CreateContext();
        var first = await ShiftAccounting.NewCodeAsync(ctx, nowUtc, CancellationToken.None);
        Assert.StartsWith(prefix, first);
        var firstNumber = int.Parse(first[prefix.Length..]);

        ctx.FinancialTransactions.Add(new FinancialTransaction
        {
            TransactionCode = first, ShiftId = shift.ShiftId, CreatedByUserId = user.UserId,
            Type = FinancialTransactionType.Adjustment, PaymentMethod = PaymentMethod.Cash, Amount = 1m
        });
        var second = await ShiftAccounting.NewCodeAsync(ctx, nowUtc, CancellationToken.None);
        Assert.Equal(DocumentCodes.Format(prefix, firstNumber + 1, 4), second);

        await ctx.SaveChangesAsync();
        await using var other = _db.CreateContext();
        Assert.Equal(second, await ShiftAccounting.NewCodeAsync(other, nowUtc, CancellationToken.None));
    }

    [Fact]
    public async Task NewCode_uses_the_vietnam_calendar_day()
    {
        _db.RequireAvailable();
        // 17:30 UTC ngày 10/11 đã là 00:30 ngày 11/11 giờ Việt Nam
        var utc = new DateTime(2031, 11, 10, 17, 30, 0, DateTimeKind.Utc);

        await using var ctx = _db.CreateContext();
        var code = await ShiftAccounting.NewCodeAsync(ctx, utc, CancellationToken.None);

        Assert.Equal("GD-311111-0001", code);
    }
}

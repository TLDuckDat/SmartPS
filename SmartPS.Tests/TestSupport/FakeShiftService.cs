using SmartPS.DTOs.Shifts;
using SmartPS.Models.Parking;
using SmartPS.Models.Shifts;
using SmartPS.Services.Shifts;

namespace SmartPS.Tests.TestSupport;

/// <summary>In-memory shift service for ViewModel tests. Every call completes synchronously and is recorded.</summary>
public sealed class FakeShiftService : IShiftService
{
    public sealed record ManualCall(
        int ShiftId, int UserId, FinancialTransactionType Type, PaymentMethod Method, decimal Amount, string? Reference, string? Note);

    public List<Shift> Shifts { get; } = new();

    public Dictionary<int, List<FinancialTransaction>> Transactions { get; } = new();

    public List<(int UserId, decimal Cash)> OpenCalls { get; } = new();
    public List<(int ShiftId, int ActorId, decimal Actual)> CloseCalls { get; } = new();
    public List<(int ShiftId, int ManagerId, string? Note)> ReviewCalls { get; } = new();
    public List<ManualCall> ManualCalls { get; } = new();
    public List<ShiftFilterRequest> HistoryRequests { get; } = new();

    public Exception? OpenFailure { get; set; }
    public Exception? CloseFailure { get; set; }
    public Exception? ReviewFailure { get; set; }
    public Exception? ManualFailure { get; set; }
    public Exception? HistoryFailure { get; set; }
    public Exception? DashboardFailure { get; set; }

    private int _nextId = 1;

    public Shift AddShift(int userId, ShiftStatus status = ShiftStatus.Active, decimal beginningCash = 100_000m, decimal? actual = null, decimal? expected = null)
    {
        var shift = new Shift
        {
            ShiftId = _nextId++,
            OpenedByUserId = userId,
            BeginningCash = beginningCash,
            Status = status,
            ActualCash = actual,
            ExpectedCash = expected,
            Difference = actual is null || expected is null ? null : actual - expected,
            OpenedAt = DateTime.UtcNow.AddHours(-2)
        };
        Shifts.Add(shift);
        Transactions[shift.ShiftId] = new List<FinancialTransaction>();
        return shift;
    }

    public FinancialTransaction AddTransaction(Shift shift, FinancialTransactionType type, PaymentMethod method, decimal amount)
    {
        var tx = new FinancialTransaction
        {
            TransactionId = Transactions.Values.Sum(l => l.Count) + 1,
            TransactionCode = $"GD-{shift.ShiftId}-{Transactions[shift.ShiftId].Count + 1:D4}",
            ShiftId = shift.ShiftId,
            Type = type,
            PaymentMethod = method,
            Amount = amount,
            CreatedByUserId = shift.OpenedByUserId
        };
        Transactions[shift.ShiftId].Add(tx);
        return tx;
    }

    public Task<Shift?> GetActiveShiftAsync(int userId, CancellationToken cancellationToken = default)
        => Task.FromResult(Shifts.FirstOrDefault(s => s.OpenedByUserId == userId && s.Status == ShiftStatus.Active));

    public Task<Shift> OpenShiftAsync(int userId, decimal beginningCash, CancellationToken cancellationToken = default)
    {
        OpenCalls.Add((userId, beginningCash));
        if (OpenFailure is not null) return Task.FromException<Shift>(OpenFailure);
        return Task.FromResult(AddShift(userId, ShiftStatus.Active, beginningCash));
    }

    public Task<ShiftDashboardData> GetShiftDashboardAsync(int shiftId, CancellationToken cancellationToken = default)
    {
        if (DashboardFailure is not null) return Task.FromException<ShiftDashboardData>(DashboardFailure);
        var shift = Shifts.Single(s => s.ShiftId == shiftId);
        return Task.FromResult(ShiftFinancialCalculator.BuildDashboard(shift, Transactions[shiftId]));
    }

    public Task<Shift> CloseShiftAsync(int shiftId, int actorUserId, decimal actualCash, CancellationToken cancellationToken = default)
    {
        CloseCalls.Add((shiftId, actorUserId, actualCash));
        if (CloseFailure is not null) return Task.FromException<Shift>(CloseFailure);
        var shift = Shifts.Single(s => s.ShiftId == shiftId);
        var expected = ShiftFinancialCalculator.BuildDashboard(shift, Transactions[shiftId]).ExpectedCash;
        shift.Status = ShiftStatus.Locked;
        shift.ExpectedCash = expected;
        shift.ActualCash = actualCash;
        shift.Difference = actualCash - expected;
        shift.ClosedAt = DateTime.UtcNow;
        return Task.FromResult(shift);
    }

    public Task<List<Shift>> GetShiftHistoryAsync(ShiftFilterRequest filter, CancellationToken cancellationToken = default)
    {
        HistoryRequests.Add(filter);
        if (HistoryFailure is not null) return Task.FromException<List<Shift>>(HistoryFailure);
        var query = Shifts.AsEnumerable();
        if (filter.UserId is int uid) query = query.Where(s => s.OpenedByUserId == uid);
        if (filter.Status is ShiftStatus st) query = query.Where(s => s.Status == st);
        if (filter.OpenedFromUtc is DateTime from) query = query.Where(s => s.OpenedAt >= from);
        if (filter.OpenedToUtc is DateTime to) query = query.Where(s => s.OpenedAt < to);
        return Task.FromResult(query.OrderByDescending(s => s.OpenedAt).Take(filter.Limit).ToList());
    }

    public Task<Shift?> GetShiftDetailAsync(int shiftId, CancellationToken cancellationToken = default)
        => Task.FromResult(Shifts.FirstOrDefault(s => s.ShiftId == shiftId));

    public Task<List<FinancialTransaction>> GetTransactionsAsync(FinancialTransactionFilterRequest? filter = null, CancellationToken cancellationToken = default)
        => Task.FromResult(Transactions.Values.SelectMany(l => l).ToList());

    public Task<FinancialTransaction> CreateManualTransactionAsync(
        int shiftId, int createdByUserId, FinancialTransactionType type, PaymentMethod paymentMethod,
        decimal amount, string? referenceCode, string? note, CancellationToken cancellationToken = default)
    {
        ManualCalls.Add(new ManualCall(shiftId, createdByUserId, type, paymentMethod, amount, referenceCode, note));
        if (ManualFailure is not null) return Task.FromException<FinancialTransaction>(ManualFailure);
        var shift = Shifts.Single(s => s.ShiftId == shiftId);
        var tx = AddTransaction(shift, type, paymentMethod, amount);
        tx.Note = note;
        tx.ReferenceCode = referenceCode;
        return Task.FromResult(tx);
    }

    public Task<Shift> ReviewShiftAsync(int shiftId, int managerUserId, string? note, CancellationToken cancellationToken = default)
    {
        ReviewCalls.Add((shiftId, managerUserId, note));
        if (ReviewFailure is not null) return Task.FromException<Shift>(ReviewFailure);
        var shift = Shifts.Single(s => s.ShiftId == shiftId);
        shift.Status = ShiftStatus.Reviewed;
        shift.ManagerNote = note;
        return Task.FromResult(shift);
    }
}

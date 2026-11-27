using SmartPS.DTOs.Parking;
using SmartPS.Models.GateControl;
using SmartPS.Models.Parking;
using SmartPS.Services.GateControl;

namespace SmartPS.Tests.TestSupport;

/// <summary>
/// Read-side gate service for ViewModel tests (slots, sessions, vehicle types). The check-in / check-out members are not
/// used by those ViewModels and throw <see cref="NotSupportedException"/>.
/// </summary>
public sealed class FakeGateControlService : IGateControlService
{
    public List<ParkingSlot> Slots { get; } = new();
    public List<ParkingSession> ActiveSessions { get; } = new();
    public List<ParkingSession> History { get; } = new();
    public List<VehicleType> VehicleTypes { get; } = new();

    public List<ParkingSessionHistoryFilterRequest> HistoryRequests { get; } = new();
    public int SlotLoads { get; private set; }

    /// <summary>When set, every read throws it (to prove the ViewModel survives a failing service).</summary>
    public Exception? Failure { get; set; }

    public event EventHandler<ParkingSession>? SessionCompleted;

    public void NotifySessionCompleted(ParkingSession session) => SessionCompleted?.Invoke(this, session);

    private Task<T> Result<T>(T value) => Failure is null ? Task.FromResult(value) : Task.FromException<T>(Failure);

    public Task<List<VehicleType>> GetVehicleTypesAsync(CancellationToken cancellationToken = default)
        => Result(VehicleTypes.ToList());

    public Task<List<ParkingSlot>> GetAllSlotsAsync(CancellationToken cancellationToken = default)
    {
        SlotLoads++;
        return Result(Slots.ToList());
    }

    public Task<List<ParkingSession>> GetActiveSessionsAsync(CancellationToken cancellationToken = default)
        => Result(ActiveSessions.ToList());

    public Task<List<ParkingSession>> GetAllSessionsHistoryAsync(CancellationToken cancellationToken = default)
        => Result(History.ToList());

    public Task<List<ParkingSession>> GetSessionsHistoryAsync(ParkingSessionHistoryFilterRequest filter, CancellationToken cancellationToken = default)
    {
        HistoryRequests.Add(filter);
        return Result(History.ToList());
    }

    public Task<ParkingSlot?> SuggestAvailableSlotAsync(int vehicleTypeId, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    public Task<ParkingSlot?> SuggestAvailableSlotAsync(int vehicleTypeId, VehicleCategory category, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    public Task<VehicleClassification> ClassifyVehicleAsync(string licensePlate, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    public Task<MonthlyTicket?> FindActiveMonthlyTicketAsync(string licensePlate, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    public Task<Vehicle?> FindVehicleOwnerAsync(string licensePlate, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    public Task<BlacklistedVehicle?> CheckBlacklistAsync(string licensePlate, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    /// <summary>Check-in requests received (set <see cref="CheckInResult"/> to script the answer).</summary>
    public List<GateCheckInRequest> CheckInRequests { get; } = new();

    public GateCheckInResult? CheckInResult { get; set; }

    public Task<GateCheckInResult> ProcessCheckInAsync(GateCheckInRequest request, CancellationToken cancellationToken = default)
    {
        if (CheckInResult is null) throw new NotSupportedException();
        CheckInRequests.Add(request);
        return Task.FromResult(CheckInResult);
    }

    public Task<GateCheckOutCalculationResult> CalculateCheckOutAsync(string licensePlate, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    public Task<GateCheckOutResult> CompleteCheckOutAsync(GateCheckOutRequest request, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();
}

using SmartPS.Models.Parking;
using SmartPS.Services.Common;
using SmartPS.Services.ParkingZones;

namespace SmartPS.Tests.TestSupport;

/// <summary>In-memory zone service for ViewModel tests; results can be forced and every write is recorded.</summary>
public sealed class FakeParkingZoneService : IParkingZoneService
{
    public List<ParkingZoneInfo> Zones { get; } = new();

    public List<(int ZoneId, ZoneAudience Audience)> AudienceCalls { get; } = new();
    public List<CreateZoneRequest> CreateZoneCalls { get; } = new();
    public List<AddSlotsRequest> AddSlotsCalls { get; } = new();
    public List<(int SlotId, bool Maintenance)> MaintenanceCalls { get; } = new();
    public List<int> DeleteCalls { get; } = new();

    /// <summary>Result returned by every write call unless a more specific one is set.</summary>
    public OperationResult WriteResult { get; set; } = OperationResult.Ok();

    public IReadOnlyList<string> AddedSlotCodes { get; set; } = new[] { "X-01" };

    /// <summary>Created zones get appended to <see cref="Zones"/> so a reload sees them.</summary>
    public bool AppendCreatedZones { get; set; } = true;

    public Task<IReadOnlyList<ParkingZoneInfo>> GetZonesAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<ParkingZoneInfo>>(Zones.ToList());

    public Task<OperationResult> UpdateAudienceAsync(int zoneId, ZoneAudience audience, CancellationToken cancellationToken = default)
    {
        AudienceCalls.Add((zoneId, audience));
        return Task.FromResult(WriteResult);
    }

    public Task<OperationResult> CreateZoneAsync(CreateZoneRequest request, CancellationToken cancellationToken = default)
    {
        CreateZoneCalls.Add(request);
        if (WriteResult.Success && AppendCreatedZones)
        {
            Zones.Add(new ParkingZoneInfo(Zones.Select(z => z.ZoneId).DefaultIfEmpty(0).Max() + 1,
                request.ZoneCode, request.ZoneName, request.Audience, request.VehicleTypeId, 0));
        }

        return Task.FromResult(WriteResult);
    }

    public Task<AddSlotsResult> AddSlotsAsync(AddSlotsRequest request, CancellationToken cancellationToken = default)
    {
        AddSlotsCalls.Add(request);
        return Task.FromResult(new AddSlotsResult(WriteResult, WriteResult.Success ? AddedSlotCodes : Array.Empty<string>()));
    }

    public Task<OperationResult> SetSlotMaintenanceAsync(int slotId, bool maintenance, string? reason, CancellationToken cancellationToken = default)
    {
        MaintenanceCalls.Add((slotId, maintenance));
        return Task.FromResult(WriteResult);
    }

    public Task<OperationResult> DeleteSlotAsync(int slotId, CancellationToken cancellationToken = default)
    {
        DeleteCalls.Add(slotId);
        return Task.FromResult(WriteResult);
    }
}

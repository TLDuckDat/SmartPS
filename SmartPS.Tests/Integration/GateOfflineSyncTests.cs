using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SmartPS.Constants;
using SmartPS.Data;
using SmartPS.Models.GateControl;
using SmartPS.Models.Parking;
using SmartPS.Services.GateControl;

namespace SmartPS.Tests.Integration;

/// <summary>
/// Offline fix: an offline check-in uses a NEGATIVE session id (never equal to a real, positive id), is synchronised into the
/// database once when the connection returns (idempotent, no duplicate), and check-out never lands on another session.
/// </summary>
[Collection(DatabaseCollection.Name)]
[Trait("Category", "Integration")]
public class GateOfflineSyncTests : IClassFixture<SqlServerDatabaseFixture>
{
    private readonly SqlServerDatabaseFixture _db;
    private readonly GateTestData _data;

    public GateOfflineSyncTests(SqlServerDatabaseFixture db)
    {
        _db = db;
        _data = new GateTestData(db);
    }

    private sealed class SwitchableFactory : IDbContextFactory<SmartPsDbContext>
    {
        private readonly SqlServerDatabaseFixture _fixture;

        public SwitchableFactory(SqlServerDatabaseFixture fixture) => _fixture = fixture;

        public bool Down { get; set; }

        public SmartPsDbContext CreateDbContext()
            => Down ? throw SqlExceptionFactory.Create(53, "server not reachable") : _fixture.CreateContext();
    }

    private async Task<(ServiceProvider Sp, SwitchableFactory Factory, int UserId, int VehicleTypeId)> StartAsync()
    {
        // Phiên ngoại tuyến còn sót của các test khác không được lẫn vào đây
        Directory.CreateDirectory(GateStorageFiles.StorageDirectory);
        File.Delete(GateStorageFiles.OfflineSessionsPath);
        var op = await TestUsers.CreateAsync(_db.Factory, "Operator");
        var factory = new SwitchableFactory(_db);
        var sp = IntegrationServices.Create(_db, s => s.AddSingleton<IDbContextFactory<SmartPsDbContext>>(factory));
        await sp.LoginWithShiftAsync(op.Username);
        var vt = await _data.CreateIsolatedVehicleTypeAsync();
        await _data.CreateZoneAsync(ZoneAudience.Mixed, vt, 3);
        return (sp, factory, op.UserId, vt);
    }

    private static IGateControlService Gate(IServiceProvider sp) => sp.GetRequiredService<IGateControlService>();

    private static Task<GateCheckInResult> CheckInAsync(IServiceProvider sp, string plate, int vt)
        => Gate(sp).ProcessCheckInAsync(new GateCheckInRequest { LicensePlate = plate, VehicleTypeId = vt });

    [Fact]
    public async Task Offline_check_in_gets_a_negative_id_and_is_synced_into_the_database_exactly_once()
    {
        _db.RequireAvailable();
        var (sp, factory, userId, vt) = await StartAsync();
        using var scope = sp;
        var plate = GateTestData.UniqueNormalizedPlate();

        factory.Down = true;
        var offline = await CheckInAsync(sp, plate, vt);

        Assert.True(offline.Success, offline.Message);
        Assert.True(offline.Session!.SessionId < 0, "offline ids must never look like real (positive) ids");
        Assert.Equal(0, await _data.SessionCountForPlateAsync(plate));

        factory.Down = false;
        var idBefore = await AuditDb.MaxIdAsync(_db.Factory);
        var active = await Gate(sp).GetActiveSessionsAsync();

        var synced = Assert.Single(active, s => s.LicensePlate == plate);
        Assert.True(synced.SessionId > 0);
        Assert.Equal(1, await _data.SessionCountForPlateAsync(plate, activeOnly: true));

        // Idempotent: reading again or checking in another plate does not duplicate it
        await Gate(sp).GetActiveSessionsAsync();
        await Gate(sp).GetActiveSessionsAsync();
        Assert.Equal(1, await _data.SessionCountForPlateAsync(plate, activeOnly: true));
        Assert.Single(await AuditDb.RowsAfterAsync(_db.Factory, idBefore, AuditActions.ParkingCheckIn));

        // The synced vehicle can be checked out by its real id
        var calc = await Gate(sp).CalculateCheckOutAsync(plate);
        Assert.True(calc.Success, calc.Message);
        Assert.Equal(synced.SessionId, calc.ActiveSession!.SessionId);
        var done = await Gate(sp).CompleteCheckOutAsync(new GateCheckOutRequest
        {
            SessionId = synced.SessionId,
            ActorUserId = userId,
            PaymentMethod = calc.TotalFee > 0 ? PaymentMethod.Cash : PaymentMethod.Free
        });
        Assert.True(done.Success, done.Message);
    }

    [Fact]
    public async Task Offline_ids_never_collide_with_each_other_or_with_database_ids()
    {
        _db.RequireAvailable();
        var (sp, factory, _, vt) = await StartAsync();
        using var scope = sp;

        factory.Down = true;
        var a = await CheckInAsync(sp, GateTestData.UniqueNormalizedPlate(), vt);
        var b = await CheckInAsync(sp, GateTestData.UniqueNormalizedPlate(), vt);

        Assert.True(a.Success && b.Success);
        Assert.True(a.Session!.SessionId < 0 && b.Session!.SessionId < 0);
        Assert.NotEqual(a.Session.SessionId, b.Session.SessionId);
    }

    [Fact]
    public async Task A_vehicle_already_inside_in_the_database_is_not_duplicated_by_the_sync()
    {
        _db.RequireAvailable();
        var (sp, factory, _, vt) = await StartAsync();
        using var scope = sp;
        var plate = GateTestData.UniqueNormalizedPlate();

        factory.Down = true;
        var offline = await CheckInAsync(sp, plate, vt);
        Assert.True(offline.Success, offline.Message);

        // The same plate gets a real session through another workstation while this one was offline
        await _db.ExecuteAsync(
            "INSERT INTO \"ParkingSessions\" (\"TicketCode\",\"LicensePlate\",\"VehicleTypeId\",\"CheckInTime\",\"Status\",\"IsMonthlyPass\",\"CustomerType\",\"TotalFee\",\"PaymentMethod\") " +
            "VALUES (@t,@p,@vt,SYSUTCDATETIME(),0,0,1,0,0)",
            ("t", "VL-OFFSYNC-" + Guid.NewGuid().ToString("N")[..6]), ("p", plate), ("vt", vt));

        factory.Down = false;
        var active = await Gate(sp).GetActiveSessionsAsync();

        Assert.Single(active, s => s.LicensePlate == plate);
        Assert.Equal(1, await _data.SessionCountForPlateAsync(plate, activeOnly: true));
        Assert.DoesNotContain(active, s => s.SessionId < 0);
    }

    [Fact]
    public async Task While_the_database_stays_down_the_offline_session_is_kept_for_a_later_sync()
    {
        _db.RequireAvailable();
        var (sp, factory, _, vt) = await StartAsync();
        using var scope = sp;
        var plate = GateTestData.UniqueNormalizedPlate();

        factory.Down = true;
        Assert.True((await CheckInAsync(sp, plate, vt)).Success);
        var stillDown = await Gate(sp).GetActiveSessionsAsync();

        var kept = Assert.Single(stillDown, s => s.LicensePlate == plate);
        Assert.True(kept.SessionId < 0);

        factory.Down = false;
        Assert.Single(await Gate(sp).GetActiveSessionsAsync(), s => s.LicensePlate == plate && s.SessionId > 0);
    }

    // ---- Phiên "độc" (poison pill) ------------------------------------------------------------------------------------

    /// <summary>Khi CSDL tắt, danh sách active là chính các đối tượng bộ nhớ: làm hỏng khoá ngoại của một phiên.</summary>
    private static async Task<ParkingSession> PoisonAsync(IServiceProvider sp, string plate)
    {
        var mem = (await Gate(sp).GetActiveSessionsAsync()).Single(s => s.LicensePlate == plate);
        mem.CreatedByUserId = int.MaxValue; // người dùng không tồn tại: vi phạm khoá ngoại khi đồng bộ
        return mem;
    }

    [Fact]
    public async Task A_poison_session_does_not_block_valid_sessions_queued_behind_it()
    {
        _db.RequireAvailable();
        var (sp, factory, _, vt) = await StartAsync();
        using var scope = sp;
        var poisonPlate = GateTestData.UniqueNormalizedPlate();
        var goodPlate = GateTestData.UniqueNormalizedPlate();

        factory.Down = true;
        Assert.True((await CheckInAsync(sp, poisonPlate, vt)).Success);
        Assert.True((await CheckInAsync(sp, goodPlate, vt)).Success);
        await PoisonAsync(sp, poisonPlate);

        factory.Down = false;
        var active = await Gate(sp).GetActiveSessionsAsync();

        Assert.Single(active, s => s.LicensePlate == goodPlate && s.SessionId > 0);
        Assert.Equal(1, await _data.SessionCountForPlateAsync(goodPlate, activeOnly: true));
        Assert.Equal(0, await _data.SessionCountForPlateAsync(poisonPlate));
    }

    [Fact]
    public async Task A_poison_session_is_abandoned_after_the_maximum_attempts_and_not_retried()
    {
        _db.RequireAvailable();
        var (sp, factory, _, vt) = await StartAsync();
        using var scope = sp;
        var plate = GateTestData.UniqueNormalizedPlate();

        factory.Down = true;
        Assert.True((await CheckInAsync(sp, plate, vt)).Success);
        await PoisonAsync(sp, plate);
        factory.Down = false;

        for (var i = 0; i < GateControlService.MaxOfflineSyncAttempts; i++)
        {
            await Gate(sp).GetActiveSessionsAsync();
        }

        // Đã bỏ qua: nếu người dùng "sống lại" thì vẫn không được thử lại nữa
        var kept = ((GateControlService)Gate(sp));
        var memSession = Assert.Single(await GetMemoryActiveAsync(sp, factory), s => s.LicensePlate == plate);
        memSession.CreatedByUserId = null;
        await kept.SyncOfflineSessionsAsync(CancellationToken.None);

        Assert.True(memSession.SessionId < 0, "an abandoned session must not be retried");
        Assert.Equal(0, await _data.SessionCountForPlateAsync(plate));
    }

    private static async Task<List<ParkingSession>> GetMemoryActiveAsync(IServiceProvider sp, SwitchableFactory factory)
    {
        factory.Down = true;
        try { return await Gate(sp).GetActiveSessionsAsync(); }
        finally { factory.Down = false; }
    }

    [Fact]
    public async Task A_poison_session_below_the_limit_is_still_retried_and_can_recover()
    {
        _db.RequireAvailable();
        var (sp, factory, _, vt) = await StartAsync();
        using var scope = sp;
        var plate = GateTestData.UniqueNormalizedPlate();

        factory.Down = true;
        Assert.True((await CheckInAsync(sp, plate, vt)).Success);
        var mem = await PoisonAsync(sp, plate);
        factory.Down = false;

        await Gate(sp).GetActiveSessionsAsync(); // lần 1 thất bại
        mem.CreatedByUserId = null;              // sự cố được khắc phục
        await Gate(sp).GetActiveSessionsAsync();

        Assert.True(mem.SessionId > 0);
        Assert.Equal(1, await _data.SessionCountForPlateAsync(plate, activeOnly: true));
    }

    [Fact]
    public async Task The_duplicate_plate_branch_frees_the_memory_slot_and_rewrites_the_offline_file()
    {
        _db.RequireAvailable();
        var (sp, factory, _, _) = await StartAsync();
        const int vt = 1; // ô bộ nhớ dự phòng chỉ có cho loại xe mặc định 1/2/3
        using var scope = sp;
        var plate = GateTestData.UniqueNormalizedPlate();

        factory.Down = true;
        var offline = await CheckInAsync(sp, plate, vt);
        Assert.True(offline.Success, offline.Message);
        var slotId = offline.Session!.SlotId;
        Assert.NotNull(slotId);
        Assert.Contains(plate, File.ReadAllText(GateStorageFiles.OfflineSessionsPath));

        await _db.ExecuteAsync(
            "INSERT INTO \"ParkingSessions\" (\"TicketCode\",\"LicensePlate\",\"VehicleTypeId\",\"CheckInTime\",\"Status\",\"IsMonthlyPass\",\"CustomerType\",\"TotalFee\",\"PaymentMethod\") " +
            "VALUES (@t,@p,@vt,SYSUTCDATETIME(),0,0,1,0,0)",
            ("t", "VL-OFFDUP-" + Guid.NewGuid().ToString("N")[..6]), ("p", plate), ("vt", vt));

        factory.Down = false;
        await Gate(sp).GetActiveSessionsAsync();

        Assert.DoesNotContain(plate, File.ReadAllText(GateStorageFiles.OfflineSessionsPath));
        var slots = (List<ParkingSlot>)typeof(GateControlService)
            .GetField("_memorySlots", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(Gate(sp))!;
        var memSlot = slots.Single(x => x.SlotId == slotId);
        Assert.Equal(SlotStatus.Available, memSlot.Status);
        Assert.Null(memSlot.CurrentLicensePlate);
    }

    [Fact]
    public async Task The_sync_audit_keeps_the_original_creator_of_the_offline_session()
    {
        _db.RequireAvailable();
        var (sp, factory, userId, vt) = await StartAsync();
        using var scope = sp;
        var plate = GateTestData.UniqueNormalizedPlate();

        factory.Down = true;
        Assert.True((await CheckInAsync(sp, plate, vt)).Success);
        factory.Down = false;
        var before = await AuditDb.MaxIdAsync(_db.Factory);
        await Gate(sp).GetActiveSessionsAsync();

        var row = Assert.Single(await AuditDb.RowsAfterAsync(_db.Factory, before, AuditActions.ParkingCheckIn));
        Assert.Contains("originalCreatedByUserId", row.Details);
        Assert.Contains("\"originalCreatedByUserId\":" + userId, row.Details);
    }
}

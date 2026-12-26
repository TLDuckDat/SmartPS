using SmartPS.Services.Common;

namespace SmartPS.Services.Settings;

/// <summary>Tham số vận hành chỉnh được trên màn Cài đặt hệ thống (bảng ParkingSettings).</summary>
public sealed record TypeQuota(int Id, string Name, int Monthly, int External);
public sealed record OperationalSettings(int OverstayThresholdHours, int MaxVehiclesPerHousehold,
    int ExternalMaxTickets = 1, int ExtraPricePercent = 150, int ExternalPricePercent = 200,
    string? TicketPortalUrl = null, IReadOnlyList<TypeQuota>? Quotas = null)
{
    public const int MinOverstayHours = 1;
    public const int MaxOverstayHours = 720;
    public const int MinVehiclesPerHousehold = 1;
    public const int MaxVehiclesPerHouseholdLimit = 20;
}

/// <summary>Tình trạng kết nối CSDL; không chứa mật khẩu.</summary>
public sealed record DatabaseStatus(
    bool IsOnline,
    string Server,
    string Database,
    string? ServerVersion,
    int AppliedMigrations,
    int PendingMigrations,
    string? LastMigration,
    string? Error);

public interface ISystemSettingsService
{
    Task<OperationalSettings> GetOperationalSettingsAsync(CancellationToken cancellationToken = default);

    /// <summary>Lưu tham số vận hành (quyền Settings.Manage), ghi nhật ký SETTINGS_UPDATE.</summary>
    Task<OperationResult> UpdateOperationalSettingsAsync(OperationalSettings settings, CancellationToken cancellationToken = default);

    Task<DatabaseStatus> GetDatabaseStatusAsync(CancellationToken cancellationToken = default);
}

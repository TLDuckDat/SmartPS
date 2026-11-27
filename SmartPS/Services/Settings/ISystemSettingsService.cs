using SmartPS.Services.Common;

namespace SmartPS.Services.Settings;

/// <summary>
/// Tham số vận hành chỉnh được trên màn Tình trạng hệ thống (bảng ParkingSettings).
/// Số xe tối đa mỗi hộ chỉ sửa ở Bảng giá (IPricingService), không còn ở đây.
/// </summary>
public sealed record OperationalSettings(int OverstayThresholdHours)
{
    public const int MinOverstayHours = 1;
    public const int MaxOverstayHours = 720;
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

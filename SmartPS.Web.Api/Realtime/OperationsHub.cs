using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using SmartPS.Web.Api.Security;

namespace SmartPS.Web.Api.Realtime;

/// <summary>Cấu hình "Realtime": bật/tắt SignalR change monitor và chỉnh chu kỳ kiểm tra watermark DB.</summary>
public sealed class RealtimeOptions
{
    public const string SectionName = "Realtime";

    public bool Enabled { get; set; } = true;

    /// <summary>Chu kỳ kiểm tra biến động DB khi đang có ít nhất một nhân viên mở Web Admin (giây).</summary>
    public int PollIntervalSeconds { get; set; } = 2;
}

/// <summary>Tên sự kiện SignalR gửi xuống khu quản trị web.</summary>
internal static class OperationsHubEvents
{
    public const string ParkingUpdated = "ParkingUpdated";
    public const string RegistrationsUpdated = "RegistrationsUpdated";
}

/// <summary>Theo dõi số kết nối đang mở tới <see cref="OperationsHub"/> để tránh truy vấn DB khi không có ai xem web.</summary>
internal sealed class OperationsHubTracker
{
    private int _activeConnections;

    public int ActiveConnections => Volatile.Read(ref _activeConnections);

    public void Connected() => Interlocked.Increment(ref _activeConnections);

    public void Disconnected()
    {
        // Bảo vệ không âm trong trường hợp hiếm gặp
        int current;
        do
        {
            current = Volatile.Read(ref _activeConnections);
            if (current <= 0)
            {
                return;
            }
        }
        while (Interlocked.CompareExchange(ref _activeConnections, current - 1, current) != current);
    }
}

/// <summary>
/// SignalR Hub cho khu quản trị vận hành (/hubs/operations).
/// Chỉ nhân viên đã đăng nhập đầy đủ với quyền WebAdminPortal (cookie Staff, SameSite=Strict) mới được kết nối;
/// Hub chỉ phát tín hiệu thông báo thay đổi, còn dữ liệu chi tiết vẫn đi qua REST API có kiểm quyền chuẩn Permissions.*.
/// </summary>
[Authorize(Policy = Policies.AdminPortal)]
internal sealed class OperationsHub(OperationsHubTracker tracker) : Hub
{
    public override Task OnConnectedAsync()
    {
        tracker.Connected();
        return base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        tracker.Disconnected();
        return base.OnDisconnectedAsync(exception);
    }
}

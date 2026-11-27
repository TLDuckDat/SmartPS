namespace SmartPS.ViewModels;

/// <summary>
/// Màn hình đang có công việc dang dở không được bỏ ngang (ví dụ thanh toán QR đang chờ). Khi <see cref="HasPendingWork"/>
/// là true, cửa sổ chính chặn đăng xuất, thoát ứng dụng và đóng thẻ của màn hình đó.
/// </summary>
public interface IPendingWorkGuard
{
    bool HasPendingWork { get; }
}

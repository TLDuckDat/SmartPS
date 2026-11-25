using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartPS.Data;
using SmartPS.Models.Portal;
using SmartPS.Web.Application.Common.Paging;
using SmartPS.Web.Application.Common.Results;

namespace SmartPS.Web.Application.Features.Portal;

/// <summary>Một thông báo; giao diện dịch theo <see cref="Type"/> và dùng <see cref="Data"/> làm tham số.</summary>
public sealed record NotificationItem(
    long NotificationId, NotificationType Type, IReadOnlyDictionary<string, string>? Data, DateTime CreatedAt, bool IsRead);

public sealed record NotificationPage(PagedResult<NotificationItem> Page, int UnreadCount);

public sealed record MyNotificationsQuery(int? Page, int? PageSize);

/// <summary>
/// Thông báo trong cổng khách. Ghi cùng giao dịch với thay đổi gây ra nó (gọi <see cref="Add"/> trước SaveChanges);
/// đọc/đánh dấu luôn lọc theo tài khoản của phiên (SEC-21).
/// </summary>
public sealed class PortalNotifications(IDbContextFactory<SmartPsDbContext> dbFactory, TimeProvider clock)
{
    /// <summary>Kích thước trang tối đa khi đọc thông báo.</summary>
    public const int MaxPageSize = 50;

    public static void Add(
        SmartPsDbContext db, int accountId, NotificationType type, DateTime now, IReadOnlyDictionary<string, string>? data = null)
    {
        ArgumentNullException.ThrowIfNull(db);
        db.CustomerNotifications.Add(new CustomerNotification
        {
            CustomerAccountId = accountId,
            Type = type,
            Data = data is null ? null : JsonSerializer.Serialize(data),
            CreatedAt = now,
        });
    }

    /// <summary>Thông báo về một đơn đăng ký cho người gửi đơn.</summary>
    public static void AddRegistration(SmartPsDbContext db, RegistrationRequest request, NotificationType type, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(request);
        Add(db, request.CustomerAccountId, type, now, new Dictionary<string, string> { ["requestCode"] = request.RequestCode });
    }

    public async Task<NotificationPage> GetAsync(int accountId, MyNotificationsQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        var page = Math.Max(query.Page ?? 1, 1);
        var size = Math.Clamp(query.PageSize ?? 20, 1, MaxPageSize);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var mine = db.CustomerNotifications.AsNoTracking().Where(n => n.CustomerAccountId == accountId);
        var total = await mine.CountAsync(ct);
        var unread = await mine.CountAsync(n => n.ReadAt == null, ct);
        var rows = await mine
            .OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.NotificationId)
            .Skip((page - 1) * size).Take(size)
            .Select(n => new { n.NotificationId, n.Type, n.Data, n.CreatedAt, n.ReadAt })
            .ToListAsync(ct);

        var items = rows.Select(n => new NotificationItem(
            n.NotificationId, n.Type,
            n.Data is null ? null : JsonSerializer.Deserialize<Dictionary<string, string>>(n.Data),
            n.CreatedAt, n.ReadAt is not null)).ToList();
        return new NotificationPage(new PagedResult<NotificationItem>(items, page, size, total), unread);
    }

    /// <summary>Đánh dấu đã đọc một thông báo (hoặc tất cả khi <paramref name="notificationId"/> null).</summary>
    public async Task<Result> MarkReadAsync(int accountId, long? notificationId, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var targets = db.CustomerNotifications.Where(n => n.CustomerAccountId == accountId && n.ReadAt == null);
        if (notificationId is { } id)
        {
            targets = targets.Where(n => n.NotificationId == id);
        }

        var changed = await targets.ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, now), ct);
        if (changed == 0 && notificationId is { } single
            && !await db.CustomerNotifications.AnyAsync(n => n.NotificationId == single && n.CustomerAccountId == accountId, ct))
        {
            return Error.NotFound("Notification.NotFound", "The notification does not exist.");
        }

        return Result.Success();
    }
}

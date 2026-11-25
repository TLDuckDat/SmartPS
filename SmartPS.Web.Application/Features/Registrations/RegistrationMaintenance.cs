using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SmartPS.Constants;
using SmartPS.Data;
using SmartPS.Models.Parking;
using SmartPS.Models.Portal;
using SmartPS.Services.Audit;
using SmartPS.Services.Common;
using SmartPS.Web.Application.Abstractions;
using SmartPS.Web.Application.Features.Auth.Customer;
using SmartPS.Web.Application.Features.Portal;

namespace SmartPS.Web.Application.Features.Registrations;

/// <summary>
/// Việc định kỳ của cổng khách (ADR-008, PLAN 4.9). Mỗi bước idempotent nên chạy lại (hoặc chạy trễ sau khi server
/// khởi động lại) không gây gửi trùng hay xử lý hai lần.
/// </summary>
public sealed class RegistrationMaintenance(
    IDbContextFactory<SmartPsDbContext> dbFactory, IAuditService audit, IEmailSender email, TimeProvider clock)
{
    /// <summary>Nhắc gia hạn khi vé còn đúng số ngày này (giờ Việt Nam).</summary>
    public static readonly IReadOnlyList<int> ReminderDays = [7, 3, 0];

    public static readonly TimeSpan VerificationCodeRetention = TimeSpan.FromDays(7);
    public static readonly TimeSpan NotificationRetention = TimeSpan.FromDays(180);
    public static readonly TimeSpan UnverifiedAccountRetention = TimeSpan.FromDays(7);
    /// <summary>CCCD trong đơn không thành (từ chối/huỷ/hết hạn) chỉ giữ 30 ngày (SEC-84).</summary>
    public static readonly TimeSpan ClosedRequestIdentityRetention = TimeSpan.FromDays(30);

    /// <summary>Thời gian chờ thêm cho giao dịch online đang mở khi hết hạn giữ chỗ.</summary>
    public static readonly TimeSpan OnlinePaymentGrace = TimeSpan.FromHours(1);

    /// <summary>Đơn đã duyệt mà quá hạn thanh toán (Q8 – 24 giờ) chuyển sang Expired.</summary>
    public async Task<int> ExpireOverdueAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        // Đơn có giao dịch online đang chờ được thêm 1 giờ để ngân hàng kịp báo về (MarkPaidOnline vẫn nhận)
        var onlineGrace = now - OnlinePaymentGrace;
        var overdue = await db.RegistrationRequests.Include(r => r.CustomerAccount)
            .Where(r => r.Status == RegistrationStatus.AwaitingPayment && r.ExpiresAt <= now
                && (r.ExpiresAt <= onlineGrace
                    || !db.TicketPayments.Any(p => p.RequestId == r.RequestId && p.Status == Models.Payment.PaymentStatus.Pending)))
            .ToListAsync(ct);
        if (overdue.Count == 0)
        {
            return 0;
        }

        await using (var tx = await audit.BeginAuditedTransactionAsync(db, IsolationLevel.ReadCommitted, ct))
        {
            var overdueIds = overdue.Select(r => r.RequestId).ToList();
            await db.TicketPayments.Where(p => overdueIds.Contains(p.RequestId) && p.Status == Models.Payment.PaymentStatus.Pending)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, Models.Payment.PaymentStatus.Expired).SetProperty(p => p.UpdatedAt, now), ct);
            foreach (var request in overdue.Where(r => r.Expire(now) is null))
            {
                PortalNotifications.AddRegistration(db, request, NotificationType.RegistrationExpired, now);
                await audit.AppendAsync(db, RegistrationAudit.Entry(AuditActions.RegistrationExpired, request, RegistrationAudit.System), ct);
            }

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        foreach (var account in overdue.Select(r => (r.RequestCode, r.CustomerAccount!)).Where(x => x.Item2.NotifyByEmail))
        {
            await email.SendAsync(CustomerEmails.RegistrationUpdate(account.Item2.Email, account.RequestCode, "Expired", account.Item2.PreferredLanguage), ct);
        }

        return overdue.Count;
    }

    /// <summary>Nhắc vé sắp hết hạn cho khách có tài khoản web; mỗi vé mỗi mốc chỉ nhắc một lần.</summary>
    public async Task<int> RemindExpiringTicketsAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var today = VietnamTime.FromUtc(now).Date;
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var horizon = now.AddDays(ReminderDays.Max() + 1);
        var candidates = await db.MonthlyTickets.AsNoTracking()
            .Where(t => t.Status == MonthlyTicketStatus.Active && t.EndDate > now && t.EndDate <= horizon)
            .Join(db.CustomerAccounts.Where(a => a.Status == CustomerAccountStatus.Active),
                t => t.CustomerId, a => a.CustomerId, (t, a) => new { t.TicketCode, t.EndDate, Account = a })
            .ToListAsync(ct);

        var sent = 0;
        foreach (var item in candidates)
        {
            var endLocal = VietnamTime.FromUtc(item.EndDate).Date;
            var daysLeft = (endLocal - today).Days;
            if (!ReminderDays.Contains(daysLeft))
            {
                continue;
            }

            var endText = endLocal.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var marker = $"\"ticketCode\":\"{item.TicketCode}\",\"endDate\":\"{endText}\",\"daysLeft\":\"{daysLeft}\"";
            if (await db.CustomerNotifications.AnyAsync(n => n.CustomerAccountId == item.Account.CustomerAccountId
                    && n.Type == NotificationType.TicketExpiring && n.Data!.Contains(marker), ct))
            {
                continue;
            }

            PortalNotifications.Add(db, item.Account.CustomerAccountId, NotificationType.TicketExpiring, now,
                new Dictionary<string, string> { ["ticketCode"] = item.TicketCode, ["endDate"] = endText, ["daysLeft"] = daysLeft.ToString(CultureInfo.InvariantCulture) });
            await db.SaveChangesAsync(ct);
            if (item.Account.NotifyByEmail)
            {
                await email.SendAsync(CustomerEmails.TicketExpiring(item.Account.Email, item.TicketCode, endText, item.Account.PreferredLanguage), ct);
            }

            sent++;
        }

        return sent;
    }

    /// <summary>Dọn dữ liệu hết thời hạn lưu trữ (SEC-84): mã OTP, thông báo cũ, tài khoản chưa xác minh, CCCD của đơn không thành.</summary>
    public async Task CleanupAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var codesBefore = now - VerificationCodeRetention;
        await db.VerificationCodes.Where(v => v.CreatedAt < codesBefore).ExecuteDeleteAsync(ct);

        var notificationsBefore = now - NotificationRetention;
        await db.CustomerNotifications.Where(n => n.CreatedAt < notificationsBefore).ExecuteDeleteAsync(ct);

        var unverifiedBefore = now - UnverifiedAccountRetention;
        await db.CustomerAccounts
            .Where(a => a.Status == CustomerAccountStatus.PendingVerification && a.CreatedAt < unverifiedBefore
                && !db.RegistrationRequests.Any(r => r.CustomerAccountId == a.CustomerAccountId))
            .ExecuteDeleteAsync(ct);

        var closedBefore = now - ClosedRequestIdentityRetention;
        await db.RegistrationRequests
            .Where(r => (r.Status == RegistrationStatus.Rejected || r.Status == RegistrationStatus.Cancelled || r.Status == RegistrationStatus.Expired)
                && r.UpdatedAt < closedBefore && r.IdentityCardEncrypted != null)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.IdentityCardEncrypted, (byte[]?)null)
                .SetProperty(r => r.IdentityCardHash, (byte[]?)null), ct);
    }
}

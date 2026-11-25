using Microsoft.Extensions.Options;
using SmartPS.Services.Common;
using SmartPS.Web.Application.Features.Registrations;

namespace SmartPS.Web.Api.Jobs;

/// <summary>Cấu hình "Jobs": tắt được (vd khi chạy test) và chỉnh chu kỳ.</summary>
public sealed class JobOptions
{
    public const string SectionName = "Jobs";

    public bool Enabled { get; set; } = true;

    public TimeSpan Interval { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Giờ Việt Nam gửi nhắc gia hạn mỗi ngày.</summary>
    public int ReminderHour { get; set; } = 8;

    /// <summary>Giữ file đính kèm bao nhiêu ngày sau khi đơn đóng (SEC-84, Web.AttachmentRetentionDays).</summary>
    public int AttachmentRetentionDays { get; set; } = 90;
}

/// <summary>
/// Job nền của cổng khách (ADR-008: một instance nên chạy trong tiến trình API): mỗi chu kỳ chuyển đơn quá hạn thanh toán
/// sang Expired; mỗi giờ dọn dữ liệu hết hạn lưu trữ; từ 08:00 giờ VN gửi nhắc gia hạn (mỗi vé mỗi mốc một lần).
/// Lỗi của một lượt được ghi log và không làm dừng job.
/// </summary>
internal sealed partial class PortalJobs(
    IServiceScopeFactory scopes, IOptions<JobOptions> options, TimeProvider clock, ILogger<PortalJobs> logger) : BackgroundService
{
    private DateTime _lastCleanupUtc = DateTime.MinValue;
    private DateOnly _lastReminderDay;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        using var timer = new PeriodicTimer(options.Value.Interval, clock);
        do
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogJobFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task RunOnceAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var maintenance = scope.ServiceProvider.GetRequiredService<RegistrationMaintenance>();
        var now = clock.GetUtcNow().UtcDateTime;

        var reconciled = await scope.ServiceProvider.GetRequiredService<OnlineTicketPayments>().ReconcilePendingAsync(ct);
        if (reconciled > 0)
        {
            LogReconciled(logger, reconciled);
        }

        var expired = await maintenance.ExpireOverdueAsync(ct);
        if (expired > 0)
        {
            LogExpired(logger, expired);
        }

        if (now - _lastCleanupUtc >= TimeSpan.FromHours(1))
        {
            await maintenance.CleanupAsync(ct);
            await scope.ServiceProvider.GetRequiredService<RegistrationAttachments>()
                .PurgeClosedAsync(TimeSpan.FromDays(options.Value.AttachmentRetentionDays), ct);
            _lastCleanupUtc = now;
        }

        var local = VietnamTime.FromUtc(now);
        var today = DateOnly.FromDateTime(local);
        if (local.Hour >= options.Value.ReminderHour && _lastReminderDay != today)
        {
            var sent = await maintenance.RemindExpiringTicketsAsync(ct);
            _lastReminderDay = today;
            LogReminders(logger, sent);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Portal background job failed.")]
    private static partial void LogJobFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Count} online applications expired before payment.")]
    private static partial void LogExpired(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Count} online monthly pass payments settled by reconciliation.")]
    private static partial void LogReconciled(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Sent {Count} monthly pass renewal reminders.")]
    private static partial void LogReminders(ILogger logger, int count);
}

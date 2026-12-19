using System.ComponentModel.DataAnnotations;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;
using SmartPS.Data;
using SmartPS.Models.Portal;
using SmartPS.Web.Application.Abstractions;
using SmartPS.Web.Application.Common.Security;

namespace SmartPS.Web.Infrastructure.Messaging;

public enum EmailMode
{
    /// <summary>Ghi file .eml (phát triển/test) – không gửi ra ngoài.</summary>
    File,
    Smtp,
}

/// <summary>Cấu hình "Email" trong appsettings; mật khẩu SMTP để ở secrets (SEC-60).</summary>
public sealed class EmailOptions
{
    public const string SectionName = "Email";

    public EmailMode Mode { get; set; } = EmailMode.File;

    [Required]
    [EmailAddress]
    public string FromAddress { get; set; } = "no-reply@2dtech.id.vn";

    public string FromName { get; set; } = "SmartPS";

    public string? Host { get; set; }

    [Range(1, 65535)]
    public int Port { get; set; } = 587;

    public string? Username { get; set; }

    public string? Password { get; set; }

    /// <summary>Thư mục ghi .eml khi Mode = File (mặc định %ProgramData%\SmartPS\dev-mail).</summary>
    public string? PickupDirectory { get; set; }

    /// <summary>Tối đa số email gửi mỗi ngày (chống lạm dụng làm hỏng uy tín domain – SEC-19).</summary>
    [Range(1, 100_000)]
    public int DailyLimit { get; set; } = 300;
}

/// <summary>Phần chung: kiểm hạn mức ngày, ghi nhật ký gửi (địa chỉ đã che, không có nội dung).</summary>
internal abstract partial class EmailSenderBase(
    IDbContextFactory<SmartPsDbContext> dbFactory, IOptions<EmailOptions> options, TimeProvider clock, ILogger logger) : IEmailSender
{
    protected EmailOptions Options { get; } = options.Value;

    /// <summary>
    /// Email là kênh phụ: lỗi hạ tầng (DB/SMTP/timeout) chỉ ghi log và trả false, không làm hỏng
    /// nghiệp vụ đã lưu (vd. đơn đăng ký đã ghi nhưng API trả 500 vì gửi mail lỗi).
    /// Chỉ hủy do chính người gọi (cancellationToken) mới được ném tiếp.
    /// </summary>
    public async Task<bool> SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        try
        {
            return await SendCoreAsync(message, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogDeliveryFailed(logger, ex, message.TemplateKey);
            return false;
        }
    }

    private async Task<bool> SendCoreAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow().UtcDateTime;

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var sentToday = await db.OutboundMessages.CountAsync(
            m => m.Status == OutboundMessageStatus.Sent && m.CreatedAt > now.AddDays(-1), cancellationToken);

        OutboundMessageStatus status;
        string? error = null;
        if (sentToday >= Options.DailyLimit)
        {
            status = OutboundMessageStatus.Skipped;
            error = "DailyLimit";
            LogDailyLimit(logger, Options.DailyLimit);
        }
        else
        {
            try
            {
                await DeliverAsync(Compose(message), cancellationToken);
                status = OutboundMessageStatus.Sent;
            }
            catch (Exception ex) when (ex is IOException or SmtpCommandException or SmtpProtocolException or AuthenticationException
                                           or SslHandshakeException or System.Net.Sockets.SocketException)
            {
                status = OutboundMessageStatus.Failed;
                error = ex.GetType().Name;
                LogDeliveryFailed(logger, ex, message.TemplateKey);
            }
        }

        db.OutboundMessages.Add(new OutboundMessage
        {
            TemplateKey = message.TemplateKey,
            TargetMasked = ContactRules.MaskEmail(message.To),
            Status = status,
            Error = error,
            CreatedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken);
        return status == OutboundMessageStatus.Sent;
    }

    protected abstract Task DeliverAsync(MimeMessage message, CancellationToken cancellationToken);

    private MimeMessage Compose(EmailMessage message)
    {
        var mime = new MimeMessage();
        mime.From.Add(new MailboxAddress(Options.FromName, Options.FromAddress));
        mime.To.Add(MailboxAddress.Parse(message.To));
        mime.Subject = message.Subject;
        var body = new BodyBuilder { TextBody = message.TextBody, HtmlBody = message.HtmlBody };
        mime.Body = body.ToMessageBody();
        return mime;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Daily email limit {Limit} reached; message skipped.")]
    private static partial void LogDailyLimit(ILogger logger, int limit);

    [LoggerMessage(Level = LogLevel.Error, Message = "Email delivery failed for template {TemplateKey}.")]
    private static partial void LogDeliveryFailed(ILogger logger, Exception exception, string templateKey);
}

/// <summary>Gửi qua máy chủ SMTP (Brevo/SES...) bằng STARTTLS (cổng 587) hoặc SSL (cổng 465).</summary>
internal sealed class SmtpEmailSender(
    IDbContextFactory<SmartPsDbContext> dbFactory, IOptions<EmailOptions> options, TimeProvider clock, ILogger<SmtpEmailSender> logger)
    : EmailSenderBase(dbFactory, options, clock, logger)
{
    protected override async Task DeliverAsync(MimeMessage message, CancellationToken cancellationToken)
    {
        var host = Options.Host ?? throw new InvalidOperationException("Email:Host is not configured.");
        using var client = new SmtpClient();
        var security = Options.Port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;
        await client.ConnectAsync(host, Options.Port, security, cancellationToken);
        if (!string.IsNullOrEmpty(Options.Username))
        {
            await client.AuthenticateAsync(Options.Username, Options.Password ?? string.Empty, cancellationToken);
        }

        await client.SendAsync(message, cancellationToken);
        await client.DisconnectAsync(quit: true, cancellationToken);
    }
}

/// <summary>Phát triển/test: ghi email thành file .eml để đọc mã OTP mà không cần máy chủ thư.</summary>
internal sealed class FileEmailSender(
    IDbContextFactory<SmartPsDbContext> dbFactory, IOptions<EmailOptions> options, TimeProvider clock, ILogger<FileEmailSender> logger)
    : EmailSenderBase(dbFactory, options, clock, logger)
{
    public string Directory => string.IsNullOrWhiteSpace(Options.PickupDirectory)
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SmartPS", "dev-mail")
        : Options.PickupDirectory;

    protected override async Task DeliverAsync(MimeMessage message, CancellationToken cancellationToken)
    {
        System.IO.Directory.CreateDirectory(Directory);
        var path = Path.Combine(Directory, $"{DateTime.UtcNow:yyyyMMddHHmmssfff}-{Guid.NewGuid():N}.eml");
        await message.WriteToAsync(path, cancellationToken);
    }
}

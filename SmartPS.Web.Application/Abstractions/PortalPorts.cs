using SmartPS.Models.Portal;

namespace SmartPS.Web.Application.Abstractions;

/// <summary>Thư gửi khách (OTP, thông báo). <see cref="TemplateKey"/> ghi vào nhật ký gửi – không ghi nội dung.</summary>
/// <summary>Email gửi đi; <paramref name="HtmlBody"/> (tuỳ chọn) gửi kèm bản văn bản thuần dạng multipart/alternative.</summary>
public sealed record EmailMessage(string To, string Subject, string TextBody, string TemplateKey, string? HtmlBody = null);

/// <summary>Cờ <c>Payments:OnlineEnabled</c> (Q22): tắt khi chưa có PayOS – khách chỉ chọn được thanh toán tại quầy.</summary>
public interface IPaymentAvailability
{
    bool OnlineEnabled { get; }
}

/// <summary>Gửi email (SMTP thật hoặc ghi file khi phát triển – ADR-015).</summary>
public interface IEmailSender
{
    /// <returns>true khi đã giao cho máy chủ thư (hoặc đã ghi file ở môi trường phát triển).</returns>
    Task<bool> SendAsync(EmailMessage message, CancellationToken cancellationToken);
}

/// <summary>Kiểm tra captcha (Cloudflare Turnstile) phía server – SECURITY.md §4.6.</summary>
public interface ICaptchaVerifier
{
    /// <summary>true khi token hợp lệ (hoặc captcha đang tắt ở môi trường phát triển/test).</summary>
    Task<bool> VerifyAsync(string? token, string? remoteIp, CancellationToken cancellationToken);
}

/// <summary>Băm mã OTP bằng HMAC với khoá bí mật của server – DB không bao giờ chứa mã gốc (SEC-19).</summary>
public interface IOtpCodeHasher
{
    byte[] Hash(string target, VerificationPurpose purpose, string code);
}

/// <summary>Thông tin về request hiện tại mà use case cần (IP đã qua Cloudflare) – không lộ HttpContext.</summary>
public interface IRequestContext
{
    string? ClientIp { get; }
}

/// <summary>Dữ liệu in trên biên nhận thanh toán vé tháng online (thời gian đã đổi sang giờ Việt Nam).</summary>
public sealed record RegistrationReceipt(
    string ReceiptNumber,
    string RequestCode,
    string TicketCode,
    string CustomerName,
    string LicensePlate,
    string VehicleTypeName,
    string Type,
    int DurationMonths,
    DateTime? ValidUntilLocal,
    decimal Amount,
    string PaymentMethod,
    DateTime PaidAtLocal,
    string? CollectedBy);

/// <summary>Dựng biên nhận PDF (QuestPDF ở Infrastructure); ngôn ngữ là vi/en/ja.</summary>
public interface IReceiptRenderer
{
    byte[] Render(RegistrationReceipt receipt, string language);
}

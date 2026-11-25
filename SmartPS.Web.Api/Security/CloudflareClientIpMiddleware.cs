using System.Net;
using Microsoft.Extensions.Options;

namespace SmartPS.Web.Api.Security;

/// <summary>
/// Sau Cloudflare Tunnel mọi kết nối đến từ cloudflared trên 127.0.0.1; IP thật của người dùng nằm trong header
/// CF-Connecting-IP. Header chỉ được tin vì Kestrel chỉ lắng nghe localhost (ADR-011). Request không đi qua Cloudflare
/// (thiếu header) bị từ chối, trừ health check gọi tại máy chủ.
/// </summary>
internal sealed class CloudflareClientIpMiddleware(RequestDelegate next, IOptions<WebSecurityOptions> options)
{
    private const string Header = "CF-Connecting-IP";

    public Task InvokeAsync(HttpContext context)
    {
        if (!options.Value.BehindCloudflare)
        {
            return next(context);
        }

        var remote = context.Connection.RemoteIpAddress;
        var fromLoopback = remote is not null && IPAddress.IsLoopback(remote);

        if (fromLoopback && IPAddress.TryParse(context.Request.Headers[Header].ToString(), out var clientIp))
        {
            context.Connection.RemoteIpAddress = clientIp;

            // Trình duyệt luôn nói chuyện với Cloudflare qua HTTPS ("Always Use HTTPS"); đoạn cloudflared → Kestrel là
            // http nội bộ. Đánh dấu request là https để cookie Secure và antiforgery (bắt buộc SSL) hoạt động đúng.
            context.Request.Scheme = Uri.UriSchemeHttps;
            return next(context);
        }

        if (fromLoopback && context.Request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase))
        {
            return next(context);
        }

        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    }
}

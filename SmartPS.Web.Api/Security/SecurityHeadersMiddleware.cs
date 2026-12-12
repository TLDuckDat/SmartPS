namespace SmartPS.Web.Api.Security;

/// <summary>
/// Header bảo mật cho mọi response (SEC-34, SEC-35). CSP cho phép Turnstile của Cloudflare; style inline được phép vì
/// Angular Material sinh style động (script inline vẫn bị chặn). Trang Scalar chỉ có ở Development nên được bỏ CSP.
/// </summary>
internal sealed class SecurityHeadersMiddleware(RequestDelegate next, IHostEnvironment environment)
{
    private const string ContentSecurityPolicy =
        "default-src 'self'; " +
        "script-src 'self' https://challenges.cloudflare.com; " +
        "style-src 'self' 'unsafe-inline'; " +
        "img-src 'self' data: blob:; " +
        "font-src 'self'; " +
        "connect-src 'self' ws: wss:; " +
        "frame-src https://challenges.cloudflare.com; " +
        "frame-ancestors 'none'; " +
        "form-action 'self'; " +
        "base-uri 'self'; " +
        "object-src 'none'";

    public Task InvokeAsync(HttpContext context)
    {
        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;
            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=()";
            headers["Cross-Origin-Opener-Policy"] = "same-origin";
            headers["Cross-Origin-Resource-Policy"] = "same-origin";

            var isScalar = context.Request.Path.StartsWithSegments("/scalar", StringComparison.OrdinalIgnoreCase);
            if (!(environment.IsDevelopment() && isScalar))
            {
                headers.ContentSecurityPolicy = ContentSecurityPolicy;
            }

            if (!environment.IsDevelopment())
            {
                // Cloudflare kết thúc TLS; app vẫn gửi HSTS để trình duyệt luôn dùng HTTPS
                headers.StrictTransportSecurity = "max-age=31536000; includeSubDomains";
            }

            if (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
                || context.Request.Path.StartsWithSegments("/hubs", StringComparison.OrdinalIgnoreCase))
            {
                // Dữ liệu cá nhân/nghiệp vụ không được lưu cache ở trình duyệt hay proxy
                headers.CacheControl = "no-store";
            }
            else if (string.IsNullOrEmpty(headers.CacheControl)
                     && context.Response.ContentType?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) == true)
            {
                // HTML (gồm cả index.html của SPA fallback) luôn kiểm tra bản mới sau mỗi lần deploy
                headers.CacheControl = "no-cache";
            }

            return Task.CompletedTask;
        });

        return next(context);
    }
}

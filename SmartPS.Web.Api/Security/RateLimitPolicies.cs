using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace SmartPS.Web.Api.Security;

/// <summary>
/// Giới hạn tần suất theo IP (SECURITY.md §4.6): một giới hạn chung cho mọi request và giới hạn chặt cho các bước
/// đăng nhập để chống dò mật khẩu/mã xác thực. Vượt giới hạn trả 429 kèm Retry-After.
/// </summary>
internal static class RateLimitPolicies
{
    public const string Auth = "auth";

    /// <summary>Thao tác nặng (xuất báo cáo, kiểm tra toàn vẹn nhật ký): theo tài khoản, 5 lần/phút.</summary>
    public const string Export = "export";

    /// <summary>Gửi email OTP (đăng ký, quên mật khẩu): theo IP mỗi giờ.</summary>
    public const string Otp = "otp";

    /// <summary>Tra cứu công khai (có captcha): theo IP mỗi phút.</summary>
    public const string PublicLookup = "public-lookup";

    /// <summary>Bảng giá, chỗ trống: theo IP mỗi phút.</summary>
    public const string PublicRead = "public-read";

    /// <summary>Hỏi chatbot: theo IP mỗi phút.</summary>
    public const string Chat = "chat";

    /// <summary>Gửi đơn, tải ảnh giấy tờ, tạo thanh toán ở cổng khách: theo tài khoản mỗi phút.</summary>
    public const string PortalWrite = "portal-write";

    /// <summary>Thao tác quản lý phiên đã đăng nhập (đăng xuất mọi thiết bị): theo tài khoản mỗi phút, tách khỏi bucket Auth theo IP.</summary>
    public const string SessionAction = "session-action";

    public static IServiceCollection AddSmartPsRateLimiting(this IServiceCollection services, WebSecurityOptions options)
    {
        services.AddRateLimiter(limiter =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            limiter.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                RateLimitPartition.GetFixedWindowLimiter(ClientKey(context), _ => PerMinute(options.GlobalPermitPerMinute)));

            limiter.AddPolicy(Auth, context =>
                RateLimitPartition.GetFixedWindowLimiter(ClientKey(context), _ => PerMinute(options.LoginPermitPerMinute)));

            limiter.AddPolicy(Otp, context =>
                RateLimitPartition.GetFixedWindowLimiter(ClientKey(context), _ => PerWindow(options.OtpPermitPerHour, TimeSpan.FromHours(1))));

            limiter.AddPolicy(PublicLookup, context =>
                RateLimitPartition.GetFixedWindowLimiter(ClientKey(context), _ => PerMinute(options.PublicLookupPermitPerMinute)));

            limiter.AddPolicy(PublicRead, context =>
                RateLimitPartition.GetFixedWindowLimiter(ClientKey(context), _ => PerMinute(options.PublicReadPermitPerMinute)));

            limiter.AddPolicy(Chat, context =>
                RateLimitPartition.GetFixedWindowLimiter(ClientKey(context), _ => PerMinute(options.ChatPermitPerMinute)));

            limiter.AddPolicy(Export, context =>
                RateLimitPartition.GetFixedWindowLimiter(UserKey(context), _ => PerMinute(options.ExportPermitPerMinute)));

            limiter.AddPolicy(PortalWrite, context =>
                RateLimitPartition.GetFixedWindowLimiter(UserKey(context), _ => PerMinute(options.PortalWritePermitPerMinute)));

            limiter.AddPolicy(SessionAction, context =>
                RateLimitPartition.GetFixedWindowLimiter(UserKey(context), _ => PerMinute(options.SessionActionPermitPerMinute)));

            limiter.OnRejected = async (context, ct) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter =
                        ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                }

                await TypedResults.Problem(
                        statusCode: StatusCodes.Status429TooManyRequests,
                        title: "Too many requests. Please wait and try again.",
                        extensions: new Dictionary<string, object?> { ["code"] = "Security.RateLimited" })
                    .ExecuteAsync(context.HttpContext);
            };
        });

        return services;
    }

    /// <summary>IP thật (đã được CloudflareClientIpMiddleware thay khi chạy sau Cloudflare).</summary>
    private static string ClientKey(HttpContext context) => context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    /// <summary>Tài khoản đang đăng nhập (endpoint dùng policy này luôn yêu cầu đăng nhập); dự phòng theo IP.</summary>
    private static string UserKey(HttpContext context)
        => context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value is { } id ? "user:" + id : ClientKey(context);

    private static FixedWindowRateLimiterOptions PerMinute(int permits) => PerWindow(permits, TimeSpan.FromMinutes(1));

    private static FixedWindowRateLimiterOptions PerWindow(int permits, TimeSpan window) => new()
    {
        PermitLimit = permits,
        Window = window,
        QueueLimit = 0,
        AutoReplenishment = true,
    };
}

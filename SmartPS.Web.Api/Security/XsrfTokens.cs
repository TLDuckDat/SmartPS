using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;

namespace SmartPS.Web.Api.Security;

/// <summary>
/// Chống CSRF cho SPA (SEC-30): token request đặt trong cookie <see cref="AuthSchemes.XsrfCookie"/> (Angular đọc được),
/// Angular gửi lại qua header <see cref="AuthSchemes.XsrfHeader"/>; mọi lệnh ghi được kiểm tra bởi
/// <see cref="AntiforgeryValidationFilter"/>.
/// </summary>
internal sealed class XsrfTokens(IAntiforgery antiforgery)
{
    public void Issue(HttpContext context)
    {
        var tokens = antiforgery.GetAndStoreTokens(context);
        context.Response.Cookies.Append(AuthSchemes.XsrfCookie, tokens.RequestToken!, new CookieOptions
        {
            HttpOnly = false,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            Path = "/",
            IsEssential = true,
        });
    }
}

/// <summary>Kiểm tra token antiforgery cho POST/PUT/PATCH/DELETE; GET/HEAD/OPTIONS không được đổi trạng thái.</summary>
internal sealed class AntiforgeryValidationFilter(IAntiforgery antiforgery) : IEndpointFilter
{
    /// <summary>Cùng thứ tự ưu tiên với GET /auth/session (sau phiên nhân viên mặc định).</summary>
    private static readonly string[] s_fallbackSchemes = [AuthSchemes.StaffPending, AuthSchemes.Customer];

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        if (HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method) || HttpMethods.IsOptions(http.Request.Method))
        {
            return await next(context);
        }

        // Endpoint ẩn danh (đăng nhập, đăng ký…) không xác thực scheme nào, nhưng /auth/session cấp token theo phiên nó
        // nhận ra (tạm của nhân viên hoặc khách) – kiểm theo đúng danh tính đó rồi trả lại User cũ cho handler.
        var original = http.User;
        try
        {
            if (original.Identity?.IsAuthenticated != true)
            {
                foreach (var scheme in s_fallbackSchemes)
                {
                    if (await http.AuthenticateAsync(scheme) is { Succeeded: true } result)
                    {
                        http.User = result.Principal;
                        break;
                    }
                }
            }

            await antiforgery.ValidateRequestAsync(http);
        }
        catch (AntiforgeryValidationException)
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "The request could not be verified. Reload the page and try again.",
                extensions: new Dictionary<string, object?> { ["code"] = "Security.AntiforgeryFailed" });
        }
        finally
        {
            http.User = original;
        }

        return await next(context);
    }
}

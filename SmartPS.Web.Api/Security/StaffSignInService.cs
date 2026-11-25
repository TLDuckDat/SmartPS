using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Caching.Memory;
using SmartPS.Web.Application.Features.Auth.Staff;

namespace SmartPS.Web.Api.Security;

/// <summary>Cấp/huỷ cookie đăng nhập theo kết quả từng bước và làm mới token XSRF theo danh tính mới (SEC-06, SEC-32).</summary>
internal sealed class StaffSignInService(XsrfTokens xsrf, IMemoryCache cache)
{
    /// <summary>Phiên tạm cho bước tiếp theo, hoặc phiên đầy đủ khi đã hoàn tất mọi bước.</summary>
    public async Task ApplyAsync(HttpContext context, StaffSignInTicket ticket)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        cache.Remove(StaffSessionValidator.CacheKey(ticket.UserId));

        if (ticket.NextStage is { } stage)
        {
            var pending = Principal(ticket, AuthSchemes.StaffPending, stage);
            await context.SignOutAsync(AuthSchemes.Staff);
            await context.SignInAsync(AuthSchemes.StaffPending, pending);
            context.User = pending;
        }
        else
        {
            var staff = Principal(ticket, AuthSchemes.Staff, null);
            await context.SignOutAsync(AuthSchemes.StaffPending);
            await context.SignOutAsync(AuthSchemes.Customer);
            await context.SignInAsync(AuthSchemes.Staff, staff, new AuthenticationProperties { IsPersistent = false });
            context.User = staff;
        }

        xsrf.Issue(context);
    }

    public async Task SignOutAsync(HttpContext context)
    {
        await context.SignOutAsync(AuthSchemes.Staff);
        await context.SignOutAsync(AuthSchemes.StaffPending);
        await context.SignOutAsync(AuthSchemes.Customer);
        context.User = new ClaimsPrincipal(new ClaimsIdentity());
        xsrf.Issue(context);
    }

    private static ClaimsPrincipal Principal(StaffSignInTicket ticket, string scheme, StaffSignInStage? stage)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, ticket.UserId.ToString(CultureInfo.InvariantCulture)),
            new(ClaimTypes.Name, ticket.Username),
            new(SmartPsClaims.SecurityStamp, ticket.SecurityStamp),
        };

        if (stage is { } s)
        {
            claims.Add(new Claim(SmartPsClaims.Stage, s.ToString()));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims, scheme));
    }
}

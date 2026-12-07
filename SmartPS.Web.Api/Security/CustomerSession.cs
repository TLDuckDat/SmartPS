using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using SmartPS.Data;
using SmartPS.Models.Portal;
using SmartPS.Web.Application.Abstractions;
using SmartPS.Web.Application.Features.Auth.Customer;

namespace SmartPS.Web.Api.Security;

/// <summary>Đọc tài khoản khách từ phiên đăng nhập – nguồn duy nhất của <c>accountId</c> cho mọi truy vấn cổng khách (SEC-21).</summary>
internal static class CustomerPrincipal
{
    public static bool TryGetAccountId(ClaimsPrincipal user, out int accountId)
    {
        accountId = 0;
        return user.Identities.Any(i => i is { IsAuthenticated: true, AuthenticationType: AuthSchemes.Customer })
               && int.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), NumberStyles.None, CultureInfo.InvariantCulture, out accountId);
    }
}

/// <summary>
/// Kiểm tra lại phiên khách ở mỗi request: tài khoản còn hoạt động và SecurityStamp chưa đổi (đổi/đặt lại mật khẩu,
/// khoá tài khoản đều huỷ phiên cũ). Trạng thái được cache ngắn để không truy vấn DB ở mọi request.
/// </summary>
internal sealed class CustomerSessionValidator(IDbContextFactory<SmartPsDbContext> dbFactory, IMemoryCache cache)
{
    public static string CacheKey(int accountId) => $"customer-session:{accountId.ToString(CultureInfo.InvariantCulture)}";

    private sealed record AccountState(CustomerAccountStatus Status, string SecurityStamp);

    public async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        var principal = context.Principal;
        var stamp = principal?.FindFirstValue(SmartPsClaims.SecurityStamp);
        if (principal is null
            || !int.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), NumberStyles.None, CultureInfo.InvariantCulture, out var accountId)
            || string.IsNullOrEmpty(stamp))
        {
            await RejectAsync(context);
            return;
        }

        var state = await cache.GetOrCreateAsync(CacheKey(accountId), async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = StaffSessionValidator.CacheDuration;
            await using var db = await dbFactory.CreateDbContextAsync(context.HttpContext.RequestAborted);
            return await db.CustomerAccounts.AsNoTracking()
                .Where(a => a.CustomerAccountId == accountId)
                .Select(a => new AccountState(a.Status, a.SecurityStamp))
                .FirstOrDefaultAsync(context.HttpContext.RequestAborted);
        });

        if (state is null || state.Status != CustomerAccountStatus.Active || !string.Equals(state.SecurityStamp, stamp, StringComparison.Ordinal))
        {
            await RejectAsync(context);
        }
    }

    private static async Task RejectAsync(CookieValidatePrincipalContext context)
    {
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(AuthSchemes.Customer);
    }
}

/// <summary>Cấp/huỷ cookie phiên khách; một trình duyệt không đồng thời là nhân viên và khách (SEC-06).</summary>
internal sealed class CustomerSignInService(XsrfTokens xsrf, IMemoryCache cache)
{
    public async Task SignInAsync(HttpContext context, CustomerSignInTicket ticket, bool isPersistent = true)
    {
        ArgumentNullException.ThrowIfNull(ticket);
        cache.Remove(CustomerSessionValidator.CacheKey(ticket.AccountId));

        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, ticket.AccountId.ToString(CultureInfo.InvariantCulture)),
                new Claim(ClaimTypes.Email, ticket.Email),
                new Claim(SmartPsClaims.SecurityStamp, ticket.SecurityStamp),
            ],
            AuthSchemes.Customer));

        await context.SignOutAsync(AuthSchemes.Staff);
        await context.SignOutAsync(AuthSchemes.StaffPending);
        await context.SignInAsync(AuthSchemes.Customer, principal, new AuthenticationProperties { IsPersistent = isPersistent });
        context.User = principal;
        xsrf.Issue(context);
    }

    /// <summary>Huỷ cookie phiên khách của trình duyệt này và cấp token XSRF cho người ẩn danh.</summary>
    public async Task SignOutAsync(HttpContext context, int accountId)
    {
        cache.Remove(CustomerSessionValidator.CacheKey(accountId));
        await context.SignOutAsync(AuthSchemes.Customer);
        context.User = new ClaimsPrincipal(new ClaimsIdentity());
        xsrf.Issue(context);
    }
}

/// <summary>IP thật của request (đã được CloudflareClientIpMiddleware thay khi chạy sau Cloudflare).</summary>
internal sealed class HttpRequestContext(IHttpContextAccessor accessor) : IRequestContext
{
    public string? ClientIp => accessor.HttpContext?.Connection.RemoteIpAddress?.ToString();
}

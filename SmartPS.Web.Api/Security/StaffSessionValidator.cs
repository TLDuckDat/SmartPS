using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Caching.Memory;
using SmartPS.Web.Application.Features.Auth.Staff;

namespace SmartPS.Web.Api.Security;

/// <summary>
/// Kiểm tra lại phiên nhân viên ở mỗi request (SEC-04): tài khoản còn tồn tại, còn hoạt động, còn quyền web và
/// SecurityStamp chưa đổi (đổi mật khẩu, khoá, đổi quyền đều huỷ phiên cũ); phiên không quá 12 giờ kể từ khi đăng nhập.
/// Trạng thái tài khoản được cache ngắn (<see cref="CacheDuration"/>) để không truy vấn DB ở mọi request.
/// </summary>
internal sealed class StaffSessionValidator(StaffSessionReader reader, IMemoryCache cache, TimeProvider clock)
{
    public static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(30);

    private const string ItemKey = "SmartPS.StaffSession";

    public static StaffSessionState? FromItems(HttpContext context) => context.Items[ItemKey] as StaffSessionState;

    public static string CacheKey(int userId) => $"staff-session:{userId.ToString(CultureInfo.InvariantCulture)}";

    public async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        var principal = context.Principal;
        if (!TryReadIdentity(principal, out var userId, out var stamp) || IsTooOld(context.Properties))
        {
            await RejectAsync(context);
            return;
        }

        var state = await cache.GetOrCreateAsync(CacheKey(userId), entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheDuration;
            return reader.LoadAsync(userId, context.HttpContext.RequestAborted);
        });

        if (state is null || !state.HasWebAccess || !string.Equals(state.User.SecurityStamp, stamp, StringComparison.Ordinal))
        {
            await RejectAsync(context);
            return;
        }

        context.HttpContext.Items[ItemKey] = state;
    }

    public static bool TryReadIdentity(ClaimsPrincipal? principal, out int userId, out string stamp)
    {
        stamp = principal?.FindFirstValue(SmartPsClaims.SecurityStamp) ?? string.Empty;
        return int.TryParse(principal?.FindFirstValue(ClaimTypes.NameIdentifier), NumberStyles.None, CultureInfo.InvariantCulture, out userId)
               && stamp.Length > 0;
    }

    private bool IsTooOld(AuthenticationProperties properties)
        => properties.IssuedUtc is not { } issued || clock.GetUtcNow() - issued > AuthSchemes.StaffAbsoluteLifetime;

    private static async Task RejectAsync(CookieValidatePrincipalContext context)
    {
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(AuthSchemes.Staff);
    }
}

using SmartPS.Services.Authorization;

namespace SmartPS.Web.Api.Security;

/// <summary>
/// Đặt người dùng của request vào <see cref="ICurrentUserContext"/> (Scoped) để <c>IAuthorizationGuard</c> và nhật ký
/// kiểm toán của Core biết ai đang thao tác. Chỉ phiên đầy đủ (scheme Staff) mới được đặt; phiên tạm thì không.
/// </summary>
internal sealed class CurrentUserMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context, ICurrentUserContext currentUser)
    {
        if (context.User.Identity is { IsAuthenticated: true, AuthenticationType: AuthSchemes.Staff }
            && StaffSessionValidator.FromItems(context) is { } state)
        {
            currentUser.SetUser(state.User);
        }

        return next(context);
    }
}

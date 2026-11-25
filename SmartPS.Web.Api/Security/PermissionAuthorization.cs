using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using SmartPS.Services.Authorization;

namespace SmartPS.Web.Api.Security;

/// <summary>Yêu cầu một permission (dạng Module.Action); Admin hệ thống luôn đạt (giống desktop).</summary>
internal sealed record PermissionRequirement(string Permission) : IAuthorizationRequirement;

/// <summary>
/// Kiểm tra permission dựa trên <see cref="ICurrentUserContext"/> đã nạp từ DB cho request này
/// (quyền không nằm trong cookie để thay đổi trên màn hình Phân quyền có hiệu lực ngay).
/// </summary>
internal sealed class PermissionAuthorizationHandler(ICurrentUserContext currentUser) : AuthorizationHandler<PermissionRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        if (currentUser.User is not null
            && (currentUser.IsSystemAdmin || currentUser.Permissions.Contains(requirement.Permission)))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}

/// <summary>Sinh policy "perm:Module.Action" theo yêu cầu, các policy khác lấy từ cấu hình mặc định.</summary>
internal sealed class PermissionPolicyProvider(IOptions<AuthorizationOptions> options) : DefaultAuthorizationPolicyProvider(options)
{
    public override async Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (!policyName.StartsWith(Policies.PermissionPrefix, StringComparison.Ordinal))
        {
            return await base.GetPolicyAsync(policyName);
        }

        var permission = policyName[Policies.PermissionPrefix.Length..];
        return new AuthorizationPolicyBuilder(AuthSchemes.Staff)
            .RequireAuthenticatedUser()
            .AddRequirements(
                new PermissionRequirement(SmartPS.Constants.Permissions.WebAdminPortal),
                new PermissionRequirement(permission))
            .Build();
    }
}

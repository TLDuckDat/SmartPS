using Microsoft.AspNetCore.Http.HttpResults;
using SmartPS.Constants;
using SmartPS.Services.RolePermissions;
using SmartPS.Web.Api.Http;
using SmartPS.Web.Api.Security;
using SmartPS.Web.Application.Common.Results;
using SmartPS.Web.Application.Features.Admin.Customers;
using SmartPS.Web.Application.Features.Admin.Staff;

namespace SmartPS.Web.Api.Endpoints;

/// <summary>Nhân viên, vai trò &amp; quyền, MFA (PLAN 5.4–5.6). Mỗi endpoint có policy theo quyền + guard của service lõi.</summary>
internal static class StaffAdminEndpoints
{
    public sealed record RecoveryCodesResponse(IReadOnlyList<string> RecoveryCodes);

    public static RouteGroupBuilder MapStaffAdminEndpoints(this RouteGroupBuilder api)
    {
        var admin = api.MapGroup("/admin").RequireAuthorization(Policies.AdminPortal).WithTags("Admin");

        admin.MapGet("/users", (StaffAdministration s, CancellationToken ct) => s.ListAsync(ct))
            .WithName("ListStaff").RequireAuthorization(Policies.Permission(Permissions.UserView));

        admin.MapPost("/users", (CreateStaffCommand c, RequestValidator v, StaffAdministration s, CancellationToken ct)
                => Run(v, c, () => s.CreateAsync(c, ct), ct))
            .WithName("CreateStaff").RequireAuthorization(Policies.Permission(Permissions.UserCreate));

        admin.MapPut("/users/{userId:int}", (int userId, UpdateStaffCommand c, RequestValidator v, StaffAdministration s, CancellationToken ct)
                => Run(v, c, () => s.UpdateAsync(userId, c, ct), ct))
            .WithName("UpdateStaff").RequireAuthorization(Policies.Permission(Permissions.UserEdit));

        admin.MapPost("/users/{userId:int}/reset-password", (int userId, ResetStaffPasswordCommand c, RequestValidator v,
                StaffAdministration s, CancellationToken ct) => Run(v, c, () => s.ResetPasswordAsync(userId, c, ct), ct))
            .WithName("ResetStaffPassword").RequireAuthorization(Policies.Permission(Permissions.UserEdit));

        admin.MapPost("/users/{userId:int}/unlock", async Task<Results<NoContent, ProblemHttpResult>> (int userId, StaffAdministration s, CancellationToken ct)
                => ToHttp(await s.UnlockAsync(userId, ct)))
            .WithName("UnlockStaff").RequireAuthorization(Policies.Permission(Permissions.UserEdit));

        admin.MapDelete("/users/{userId:int}", async Task<Results<NoContent, ProblemHttpResult>> (int userId, StaffAdministration s)
                => ToHttp(await s.DeleteAsync(userId)))
            .WithName("DeleteStaff").RequireAuthorization(Policies.Permission(Permissions.UserDelete));

        // Chỉ Admin (service kiểm), phải nhập lại mật khẩu + TOTP của chính mình
        admin.MapPost("/users/{userId:int}/reset-mfa", (int userId, ReauthenticateCommand c, RequestValidator v,
                StaffAdministration s, CancellationToken ct) => Run(v, c, () => s.ResetMfaAsync(userId, c, ct), ct))
            .WithName("ResetStaffMfa").RequireAuthorization(Policies.Permission(Permissions.UserEdit))
            .RequireRateLimiting(RateLimitPolicies.Auth);

        admin.MapGet("/roles/matrix", (StaffAdministration s, CancellationToken ct) => s.GetRoleMatrixAsync(ct))
            .WithName("GetRoleMatrix").RequireAuthorization(Policies.Permission(Permissions.RoleView));

        admin.MapPut("/roles/matrix", (SaveRoleGrantsCommand c, RequestValidator v, StaffAdministration s, CancellationToken ct)
                => Run(v, c, () => s.SaveRoleGrantsAsync(c, ct), ct))
            .WithName("SaveRoleMatrix").RequireAuthorization(Policies.Permission(Permissions.RoleManage));

        // Tự tạo lại mã khôi phục (mọi nhân viên có phiên đầy đủ)
        admin.MapPost("/me/recovery-codes", async Task<Results<Ok<RecoveryCodesResponse>, ProblemHttpResult>> (
                ReauthenticateCommand c, RequestValidator v, StaffAdministration s, CancellationToken ct) =>
            {
                if (await v.ValidateAsync(c, ct) is { } invalid)
                {
                    return invalid;
                }

                var result = await s.RegenerateRecoveryCodesAsync(c, ct);
                return result.IsSuccess ? TypedResults.Ok(new RecoveryCodesResponse(result.Value)) : result.Error.ToProblem();
            })
            .WithName("RegenerateRecoveryCodes").RequireRateLimiting(RateLimitPolicies.Auth);

        var accounts = Policies.Permission(Permissions.WebManageCustomerAccounts);
        admin.MapGet("/customer-accounts", ([AsParameters] SearchCustomerAccountsQuery query, CustomerAccountAdministration s, CancellationToken ct)
                => s.SearchAsync(query, ct))
            .WithName("SearchCustomerAccounts").RequireAuthorization(accounts);
        admin.MapPost("/customer-accounts/{accountId:int}/lock", (int accountId, AccountActionCommand c, RequestValidator v,
                CustomerAccountAdministration s, CancellationToken ct) => Run(v, c, () => s.LockAsync(accountId, c, ct), ct))
            .WithName("LockCustomerAccount").RequireAuthorization(accounts);
        admin.MapPost("/customer-accounts/{accountId:int}/unlock", (int accountId, AccountActionCommand c, RequestValidator v,
                CustomerAccountAdministration s, CancellationToken ct) => Run(v, c, () => s.UnlockAsync(accountId, c, ct), ct))
            .WithName("UnlockCustomerAccount").RequireAuthorization(accounts);
        admin.MapPost("/customer-accounts/{accountId:int}/unlink", (int accountId, AccountActionCommand c, RequestValidator v,
                CustomerAccountAdministration s, CancellationToken ct) => Run(v, c, () => s.UnlinkAsync(accountId, c, ct), ct))
            .WithName("UnlinkCustomerAccount").RequireAuthorization(accounts);
        admin.MapPost("/customer-accounts/{accountId:int}/erase", (int accountId, AccountActionCommand c, RequestValidator v,
                CustomerAccountAdministration s, CancellationToken ct) => Run(v, c, () => s.EraseAsync(accountId, c, ct), ct))
            .WithName("EraseCustomerAccount").RequireAuthorization(accounts);

        // POST (không phải GET) để lý do nằm trong body và không bị cache/ghi vào log truy cập
        admin.MapPost("/customers/{customerId:int}/identity-card", async Task<Results<Ok<IdentityCardView>, ProblemHttpResult>> (
                int customerId, AccountActionCommand c, RequestValidator v, CustomerAccountAdministration s, HttpContext context, CancellationToken ct) =>
            {
                if (await v.ValidateAsync(c, ct) is { } invalid)
                {
                    return invalid;
                }

                context.Response.Headers.CacheControl = "no-store";
                var result = await s.ViewIdentityCardAsync(customerId, c, ct);
                return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
            })
            .WithName("ViewCustomerIdentityCard").RequireAuthorization(Policies.Permission(Permissions.WebViewIdentityCard))
            .RequireRateLimiting(RateLimitPolicies.Export);

        return api;
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> Run<T>(
        RequestValidator validator, T command, Func<Task<Result>> action, CancellationToken ct)
        where T : notnull
        => await validator.ValidateAsync(command, ct) is { } invalid ? invalid : ToHttp(await action());

    private static Results<NoContent, ProblemHttpResult> ToHttp(Result result)
        => result.IsSuccess ? TypedResults.NoContent() : result.Error.ToProblem();
}

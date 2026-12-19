using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http.HttpResults;
using SmartPS.Web.Api.Http;
using SmartPS.Web.Api.Security;
using SmartPS.Web.Application.Features.Auth.Staff;
using SmartPS.Web.Application.Features.Portal;

namespace SmartPS.Web.Api.Endpoints;

/// <summary>Phiên đăng nhập và các bước đăng nhập nhân viên – /api/v1/auth (API-CONTRACT.md §2).</summary>
internal static class AuthEndpoints
{
    public enum SessionKind
    {
        Anonymous,
        Staff,
        StaffPending,
        Customer,
    }

    public sealed record SessionResponse(SessionKind Kind, StaffSignInStage? Stage, StaffProfile? Staff, PortalProfile? Customer = null);

    /// <summary>Bước tiếp theo; null = đã đăng nhập đầy đủ.</summary>
    public sealed record StageResponse(StaffSignInStage? Stage);

    public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

    public sealed record MfaCodeRequest(string Code);

    public sealed record MfaVerifyRequest(string? Code, string? RecoveryCode);

    public sealed record MfaRescanRequest(string RecoveryCode);

    public sealed record MfaEnabledResponse(IReadOnlyList<string> RecoveryCodes);

    public static RouteGroupBuilder MapAuthEndpoints(this RouteGroupBuilder api)
    {
        var auth = api.MapGroup("/auth").WithTags("Auth");

        auth.MapGet("/session", GetSessionAsync)
            .WithName("GetSession")
            .AllowAnonymous()
            .WithSummary("Current session; also issues the XSRF token cookie.");

        auth.MapPost("/logout", LogoutAsync)
            .WithName("Logout")
            .AllowAnonymous()
            .WithSummary("Sign out of every SmartPS session in this browser.");

        var staff = auth.MapGroup("/staff");

        staff.MapPost("/login", LoginAsync)
            .WithName("StaffLogin")
            .AllowAnonymous()
            .RequireRateLimiting(RateLimitPolicies.Auth)
            .WithSummary("Staff sign-in, step 1: username + password. Always continues with another step.");

        staff.MapPost("/password", ChangePasswordAsync)
            .WithName("ChangeStaffPassword")
            .RequireAuthorization(Policies.StaffPasswordChange)
            .RequireRateLimiting(RateLimitPolicies.Auth)
            .WithSummary("Change the staff password (required on the first web sign-in).");

        staff.MapPost("/mfa/setup", BeginMfaSetupAsync)
            .WithName("BeginStaffMfaSetup")
            .RequireAuthorization(Policies.PendingSetupMfa)
            .WithSummary("Create a new authenticator secret and QR code.");

        staff.MapPost("/mfa/enable", EnableMfaAsync)
            .WithName("EnableStaffMfa")
            .RequireAuthorization(Policies.PendingSetupMfa)
            .RequireRateLimiting(RateLimitPolicies.Auth)
            .WithSummary("Confirm the first authenticator code; returns one-time recovery codes.");

        staff.MapPost("/mfa/verify", VerifyMfaAsync)
            .WithName("VerifyStaffMfa")
            .RequireAuthorization(Policies.PendingVerifyMfa)
            .RequireRateLimiting(RateLimitPolicies.Auth)
            .WithSummary("Sign-in step 2: authenticator code or recovery code.");

        staff.MapPost("/mfa/rescan", RescanMfaAsync)
            .WithName("RescanStaffMfa")
            .RequireAuthorization(Policies.PendingVerifyMfa)
            .RequireRateLimiting(RateLimitPolicies.Auth)
            .WithSummary("Lost the authenticator: spend one recovery code to set up a new authenticator (new QR).");

        return api;
    }

    /// <remarks>
    /// Token XSRF gắn với danh tính của request, nên phải xác định phiên (đầy đủ / tạm / ẩn danh) trước rồi mới cấp token;
    /// nếu không, tải lại trang giữa các bước đăng nhập sẽ nhận token của người ẩn danh và bước tiếp theo bị từ chối.
    /// </remarks>
    private static async Task<Ok<SessionResponse>> GetSessionAsync(HttpContext context, XsrfTokens xsrf, PortalQueries portal, CancellationToken ct)
    {
        SessionResponse response;
        if (context.User.Identity is { IsAuthenticated: true, AuthenticationType: AuthSchemes.Staff }
            && StaffSessionValidator.FromItems(context) is { } state)
        {
            response = new SessionResponse(SessionKind.Staff, null, StaffSessionReader.ToProfile(state.User));
        }
        else if (await context.AuthenticateAsync(AuthSchemes.StaffPending) is { Succeeded: true } pending
                 && Enum.TryParse<StaffSignInStage>(pending.Principal.FindFirstValue(SmartPsClaims.Stage), out var stage))
        {
            context.User = pending.Principal;
            response = new SessionResponse(SessionKind.StaffPending, stage, null);
        }
        else if (await context.AuthenticateAsync(AuthSchemes.Customer) is { Succeeded: true } customer
                 && CustomerPrincipal.TryGetAccountId(customer.Principal, out var accountId)
                 && await portal.GetProfileAsync(accountId, ct) is { IsSuccess: true } profile)
        {
            context.User = customer.Principal;
            response = new SessionResponse(SessionKind.Customer, null, null, profile.Value);
        }
        else
        {
            response = new SessionResponse(SessionKind.Anonymous, null, null);
        }

        xsrf.Issue(context);
        return TypedResults.Ok(response);
    }

    private static async Task<Results<Ok<StageResponse>, ProblemHttpResult>> LoginAsync(
        StaffLoginCommand request, HttpContext context, RequestValidator validator, StaffLoginHandler handler,
        StaffSignInService signIn, CancellationToken ct)
    {
        if (await validator.ValidateAsync(request, ct) is { } invalid)
        {
            return invalid;
        }

        var result = await handler.HandleAsync(request, ct);
        if (!result.IsSuccess)
        {
            return result.Error.ToProblem();
        }

        await signIn.ApplyAsync(context, result.Value);
        return TypedResults.Ok(new StageResponse(result.Value.NextStage));
    }

    private static async Task<Results<Ok<StageResponse>, ProblemHttpResult>> ChangePasswordAsync(
        ChangePasswordRequest request, HttpContext context, RequestValidator validator, ChangeStaffPasswordHandler handler,
        StaffSignInService signIn, CancellationToken ct)
    {
        var pendingStage = context.User.FindFirstValue(SmartPsClaims.Stage);
        if (!StaffSessionValidator.TryReadIdentity(context.User, out var userId, out _))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized);
        }

        var command = new ChangeStaffPasswordCommand(userId, request.CurrentPassword, request.NewPassword, InSignInFlow: pendingStage is not null);
        if (await validator.ValidateAsync(command, ct) is { } invalid)
        {
            return invalid;
        }

        var result = await handler.HandleAsync(command, ct);
        if (!result.IsSuccess)
        {
            return result.Error.ToProblem();
        }

        await signIn.ApplyAsync(context, result.Value);
        return TypedResults.Ok(new StageResponse(result.Value.NextStage));
    }

    private static async Task<Results<Ok<StaffMfaSetup>, ProblemHttpResult>> BeginMfaSetupAsync(
        HttpContext context, BeginStaffMfaSetupHandler handler, CancellationToken ct)
    {
        if (!StaffSessionValidator.TryReadIdentity(context.User, out var userId, out _))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized);
        }

        var result = await handler.HandleAsync(userId, ct);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }

    private static async Task<Results<Ok<MfaEnabledResponse>, ProblemHttpResult>> EnableMfaAsync(
        MfaCodeRequest request, HttpContext context, RequestValidator validator, EnableStaffMfaHandler handler,
        StaffSignInService signIn, CancellationToken ct)
    {
        if (!StaffSessionValidator.TryReadIdentity(context.User, out var userId, out _))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized);
        }

        var command = new EnableStaffMfaCommand(userId, request.Code);
        if (await validator.ValidateAsync(command, ct) is { } invalid)
        {
            return invalid;
        }

        var result = await handler.HandleAsync(command, ct);
        if (!result.IsSuccess)
        {
            return result.Error.ToProblem();
        }

        await signIn.ApplyAsync(context, result.Value.Ticket);
        return TypedResults.Ok(new MfaEnabledResponse(result.Value.RecoveryCodes));
    }

    private static async Task<Results<Ok<StageResponse>, ProblemHttpResult>> VerifyMfaAsync(
        MfaVerifyRequest request, HttpContext context, RequestValidator validator, VerifyStaffMfaHandler handler,
        StaffSignInService signIn, CancellationToken ct)
    {
        if (!StaffSessionValidator.TryReadIdentity(context.User, out var userId, out _))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized);
        }

        var command = new VerifyStaffMfaCommand(userId, request.Code, request.RecoveryCode);
        if (await validator.ValidateAsync(command, ct) is { } invalid)
        {
            return invalid;
        }

        var result = await handler.HandleAsync(command, ct);
        if (!result.IsSuccess)
        {
            return result.Error.ToProblem();
        }

        await signIn.ApplyAsync(context, result.Value);
        return TypedResults.Ok(new StageResponse(null));
    }

    private static async Task<Results<Ok<StageResponse>, ProblemHttpResult>> RescanMfaAsync(
        MfaRescanRequest request, HttpContext context, RequestValidator validator, RescanStaffMfaHandler handler,
        StaffSignInService signIn, CancellationToken ct)
    {
        if (!StaffSessionValidator.TryReadIdentity(context.User, out var userId, out _))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized);
        }

        var command = new RescanStaffMfaCommand(userId, request.RecoveryCode ?? string.Empty);
        if (await validator.ValidateAsync(command, ct) is { } invalid)
        {
            return invalid;
        }

        var result = await handler.HandleAsync(command, ct);
        if (!result.IsSuccess)
        {
            return result.Error.ToProblem();
        }

        await signIn.ApplyAsync(context, result.Value);
        return TypedResults.Ok(new StageResponse(result.Value.NextStage));
    }

    private static async Task<NoContent> LogoutAsync(
        HttpContext context, StaffSignInService signIn, StaffLogoutHandler logout, CancellationToken ct)
    {
        if (context.User.Identity is { IsAuthenticated: true, AuthenticationType: AuthSchemes.Staff }
            && StaffSessionValidator.TryReadIdentity(context.User, out var userId, out _))
        {
            await logout.HandleAsync(userId, ct);
        }

        await signIn.SignOutAsync(context);
        return TypedResults.NoContent();
    }
}

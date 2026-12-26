using SmartPS.Services.GateControl;
using SmartPS.Services.Authorization;
using SmartPS.Constants;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;
using SmartPS.Services.Localization;
using SmartPS.Web.Api.Http;
using SmartPS.Web.Api.Security;
using SmartPS.Web.Application.Common.Paging;
using SmartPS.Web.Application.Common.Results;
using SmartPS.Web.Application.Features.Admin.Sessions;
using SmartPS.Web.Application.Features.Admin.Tickets;
using SmartPS.Web.Application.Features.Auth.Customer;
using SmartPS.Web.Application.Features.Portal;
using SmartPS.Web.Application.Features.Public;
using SmartPS.Web.Infrastructure.Security;

namespace SmartPS.Web.Api.Endpoints;

/// <summary>
/// Tài khoản khách (/api/v1/auth/customer), cổng khách (/api/v1/portal) và trang công khai (/api/v1/public) –
/// API-CONTRACT.md §2–§4. Mọi dữ liệu cổng khách lọc theo tài khoản của phiên đăng nhập (SEC-21).
/// </summary>
internal static class CustomerEndpoints
{
    public sealed record ReceiveTicket(string Code);
    public sealed record SecurityReview(string Reason);
    public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

    public sealed record LinkProfileRequest(LinkProofType ProofType, string Value);

    /// <summary>Tỷ giá để hiển thị số tiền quy đổi: số VND cho 1 USD và 1 JPY.</summary>
    public sealed record PublicExchangeRate(decimal VndPerUsd, decimal VndPerJpy, string Source, DateTimeOffset PublishedAt);

    public sealed record PublicConfig(string? CaptchaSiteKey, string PrivacyPolicyVersion, bool OnlinePaymentsEnabled, bool AllowPayAtCounter);

    public sealed record ChangeEmailRequest(string NewEmail, string CurrentPassword);

    public sealed record ConfirmEmailRequest(string NewEmail, string Code);

    public sealed record UpdatePreferencesRequest(string DisplayName, string ContactPhone, bool NotifyByEmail, string PreferredLanguage);

    public static RouteGroupBuilder MapCustomerEndpoints(this RouteGroupBuilder api)
    {
        MapAuth(api.MapGroup("/auth/customer").WithTags("Customer auth"));
        MapPortal(api.MapGroup("/portal").RequireAuthorization(Policies.Customer).WithTags("Portal"));
        MapPublic(api.MapGroup("/public").AllowAnonymous().WithTags("Public"));
        var security = api.MapGroup("/admin/exit-security").RequireAuthorization(Policies.AdminPortal,
            Policies.Permission(Permissions.IncidentManage)).WithTags("Admin");
        security.MapPost("/{id:int}/approve", async (int id, SecurityReview body, ExitSecurity service, ICurrentUserContext staff, CancellationToken ct) =>
        {
            return await ReviewExitAsync(id, ExitAction.Approve, body, service, staff, ct);
        }).WithName("ApproveExitException");
        security.MapPost("/{id:int}/unlock", async (int id, SecurityReview body, ExitSecurity service, ICurrentUserContext staff, CancellationToken ct) =>
        {
            return await ReviewExitAsync(id, ExitAction.Unlock, body, service, staff, ct);
        }).WithName("UnlockExit");
        return api;
    }

    private static async Task<Results<NoContent, Conflict>> ReviewExitAsync(int id, ExitAction action, SecurityReview body,
        ExitSecurity service, ICurrentUserContext staff, CancellationToken ct)
    {
        try
        {
            await service.ActAsync(staff.User!.UserId, id, action, body.Reason, ct);
            return TypedResults.NoContent();
        }
        catch (InvalidOperationException)
        {
            return TypedResults.Conflict();
        }
    }

    private static void MapAuth(RouteGroupBuilder auth)
    {
        auth.MapPost("/register", async Task<Results<Accepted, ProblemHttpResult>> (
                RegisterCustomerCommand request, RequestValidator validator, RegisterCustomerHandler handler, CancellationToken ct) =>
            {
                if (await validator.ValidateAsync(request, ct) is { } invalid)
                {
                    return invalid;
                }

                var result = await handler.HandleAsync(request, ct);
                return result.IsSuccess ? TypedResults.Accepted((string?)null) : result.Error.ToProblem();
            })
            .WithName("RegisterCustomer").AllowAnonymous().RequireRateLimiting(RateLimitPolicies.Otp)
            .WithSummary("Register with email; always answers 202 (no account enumeration).");

        auth.MapPost("/register/verify", async Task<Results<NoContent, ProblemHttpResult>> (
                VerifyCustomerEmailCommand request, HttpContext context, RequestValidator validator,
                VerifyCustomerEmailHandler handler, CustomerSignInService signIn, CancellationToken ct) =>
            {
                if (await validator.ValidateAsync(request, ct) is { } invalid)
                {
                    return invalid;
                }

                return await SignInAsync(context, signIn, await handler.HandleAsync(request, ct));
            })
            .WithName("VerifyCustomerEmail").AllowAnonymous().RequireRateLimiting(RateLimitPolicies.Auth);

        auth.MapPost("/login", async Task<Results<NoContent, ProblemHttpResult>> (
                CustomerLoginCommand request, HttpContext context, RequestValidator validator,
                CustomerLoginHandler handler, CustomerSignInService signIn, CancellationToken ct) =>
            {
                if (await validator.ValidateAsync(request, ct) is { } invalid)
                {
                    return invalid;
                }

                return await SignInAsync(context, signIn, await handler.HandleAsync(request, ct), request.RememberMe);
            })
            .WithName("CustomerLogin").AllowAnonymous().RequireRateLimiting(RateLimitPolicies.Auth);

        auth.MapPost("/forgot-password", async Task<Results<Accepted, ProblemHttpResult>> (
                ForgotCustomerPasswordCommand request, RequestValidator validator, ForgotCustomerPasswordHandler handler, CancellationToken ct) =>
            {
                if (await validator.ValidateAsync(request, ct) is { } invalid)
                {
                    return invalid;
                }

                var result = await handler.HandleAsync(request, ct);
                return result.IsSuccess ? TypedResults.Accepted((string?)null) : result.Error.ToProblem();
            })
            .WithName("ForgotCustomerPassword").AllowAnonymous().RequireRateLimiting(RateLimitPolicies.Otp);

        auth.MapPost("/verify-reset-code", async Task<Results<NoContent, ProblemHttpResult>> (
                VerifyResetCodeCommand request, RequestValidator validator, VerifyResetCodeHandler handler, CancellationToken ct) =>
            {
                if (await validator.ValidateAsync(request, ct) is { } invalid)
                {
                    return invalid;
                }

                var result = await handler.HandleAsync(request, ct);
                return result.IsSuccess ? TypedResults.NoContent() : result.Error.ToProblem();
            })
            .WithName("VerifyCustomerResetCode").AllowAnonymous().RequireRateLimiting(RateLimitPolicies.Auth);

        auth.MapPost("/reset-password", async Task<Results<NoContent, ProblemHttpResult>> (
                ResetCustomerPasswordCommand request, RequestValidator validator, ResetCustomerPasswordHandler handler, CancellationToken ct) =>
            {
                if (await validator.ValidateAsync(request, ct) is { } invalid)
                {
                    return invalid;
                }

                var result = await handler.HandleAsync(request, ct);
                return result.IsSuccess ? TypedResults.NoContent() : result.Error.ToProblem();
            })
            .WithName("ResetCustomerPassword").AllowAnonymous().RequireRateLimiting(RateLimitPolicies.Auth);

        auth.MapPost("/password", async Task<Results<NoContent, ProblemHttpResult>> (
                ChangePasswordRequest request, HttpContext context, ChangeCustomerPasswordHandler handler,
                CustomerSignInService signIn, CancellationToken ct) =>
            {
                if (!CustomerPrincipal.TryGetAccountId(context.User, out var accountId))
                {
                    return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized);
                }

                var command = new ChangeCustomerPasswordCommand(accountId, request.CurrentPassword, request.NewPassword);
                return await SignInAsync(context, signIn, await handler.HandleAsync(command, ct));
            })
            .WithName("ChangeCustomerPassword").RequireAuthorization(Policies.Customer).RequireRateLimiting(RateLimitPolicies.Auth);

        auth.MapPost("/link-profile", async Task<Results<NoContent, ProblemHttpResult>> (
                LinkProfileRequest request, HttpContext context, RequestValidator validator,
                LinkCustomerProfileHandler handler, CancellationToken ct) =>
            {
                if (!CustomerPrincipal.TryGetAccountId(context.User, out var accountId))
                {
                    return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized);
                }

                var command = new LinkCustomerProfileCommand(accountId, request.ProofType, request.Value);
                if (await validator.ValidateAsync(command, ct) is { } invalid)
                {
                    return invalid;
                }

                var result = await handler.HandleAsync(command, ct);
                return result.IsSuccess ? TypedResults.NoContent() : result.Error.ToProblem();
            })
            .WithName("LinkCustomerProfile").RequireAuthorization(Policies.Customer).RequireRateLimiting(RateLimitPolicies.Auth);

        auth.MapPost("/email", async Task<Results<Accepted, ProblemHttpResult>> (
                ChangeEmailRequest request, HttpContext context, RequestValidator validator,
                RequestEmailChangeHandler handler, CancellationToken ct) =>
            {
                if (!CustomerPrincipal.TryGetAccountId(context.User, out var accountId))
                {
                    return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized);
                }

                var command = new RequestEmailChangeCommand(accountId, request.NewEmail, request.CurrentPassword);
                if (await validator.ValidateAsync(command, ct) is { } invalid)
                {
                    return invalid;
                }

                var result = await handler.HandleAsync(command, ct);
                return result.IsSuccess ? TypedResults.Accepted((string?)null) : result.Error.ToProblem();
            })
            .WithName("RequestCustomerEmailChange").RequireAuthorization(Policies.Customer).RequireRateLimiting(RateLimitPolicies.Otp)
            .WithSummary("Change sign-in email, step 1: sends a code to the new address.");

        auth.MapPost("/email/confirm", async Task<Results<NoContent, ProblemHttpResult>> (
                ConfirmEmailRequest request, HttpContext context, RequestValidator validator,
                ConfirmEmailChangeHandler handler, CustomerSignInService signIn, CancellationToken ct) =>
            {
                if (!CustomerPrincipal.TryGetAccountId(context.User, out var accountId))
                {
                    return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized);
                }

                var command = new ConfirmEmailChangeCommand(accountId, request.NewEmail, request.Code);
                if (await validator.ValidateAsync(command, ct) is { } invalid)
                {
                    return invalid;
                }

                return await SignInAsync(context, signIn, await handler.HandleAsync(command, ct));
            })
            .WithName("ConfirmCustomerEmailChange").RequireAuthorization(Policies.Customer).RequireRateLimiting(RateLimitPolicies.Auth);

        auth.MapPost("/logout-all", async Task<Results<NoContent, ProblemHttpResult>> (
                HttpContext context, RevokeCustomerSessionsHandler handler, CustomerSignInService signIn, CancellationToken ct) =>
            {
                if (!CustomerPrincipal.TryGetAccountId(context.User, out var accountId))
                {
                    return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized);
                }

                var result = await handler.HandleAsync(accountId, ct);
                await signIn.SignOutAsync(context, accountId);
                return result.IsSuccess ? TypedResults.NoContent() : result.Error.ToProblem();
            })
            .WithName("CustomerLogoutAll").RequireAuthorization(Policies.Customer).RequireRateLimiting(RateLimitPolicies.SessionAction)
            .WithSummary("Sign out of every device, including this one.");
    }

    private static void MapPortal(RouteGroupBuilder portal)
    {
        portal.MapPost("/sessions/{id:int}/exit-qr", (HttpContext context, int id, ExitSecurity service, CancellationToken ct)
            => OwnerAction(context, id, service, false, ct)).WithName("GenerateExitQr").RequireRateLimiting(RateLimitPolicies.PortalWrite);
        portal.MapPost("/sessions/{id:int}/hold", (HttpContext context, int id, ExitSecurity service, CancellationToken ct)
            => OwnerAction(context, id, service, true, ct)).WithName("LockMyVehicle");
        portal.MapGet("/me", (HttpContext context, PortalQueries q, CancellationToken ct)
                => ForAccountAsync(context, accountId => q.GetProfileAsync(accountId, ct)))
            .WithName("GetPortalProfile");

        portal.MapGet("/dashboard", (HttpContext context, PortalQueries q, CancellationToken ct)
                => ForAccountAsync(context, accountId => q.GetDashboardAsync(accountId, ct)))
            .WithName("GetPortalDashboard");

        portal.MapGet("/availability", (PublicQueries q, CancellationToken ct) => q.GetAvailabilityAsync(ct))
            .WithName("GetPortalAvailability");

        portal.MapGet("/monthly-tickets", (HttpContext context, PortalQueries q, CancellationToken ct)
                => ForAccountAsync(context, async accountId => Result.Success(await q.GetTicketsAsync(accountId, ct))))
            .WithName("GetMyMonthlyTickets");

        portal.MapGet("/monthly-tickets/{ticketCode}/history", (string ticketCode, HttpContext context, PortalQueries q, CancellationToken ct)
                => ForAccountAsync(context, accountId => q.GetTicketHistoryAsync(accountId, ticketCode, ct)))
            .WithName("GetMyMonthlyTicketHistory");

        portal.MapGet("/vehicles", (HttpContext context, PortalQueries q, CancellationToken ct)
                => ForAccountAsync(context, async accountId => Result.Success(await q.GetVehiclesAsync(accountId, ct))))
            .WithName("GetMyVehicles");

        portal.MapGet("/parking-sessions", ([AsParameters] MySessionsQuery query, HttpContext context, PortalQueries q, CancellationToken ct)
                => ForAccountAsync(context, accountId => q.GetSessionsAsync(accountId, query, ct)))
            .WithName("GetMyParkingSessions");

        portal.MapPut("/me", async Task<Results<NoContent, ProblemHttpResult>> (
                UpdatePreferencesRequest request, HttpContext context, RequestValidator validator,
                UpdateCustomerPreferencesHandler handler, CancellationToken ct) =>
            {
                if (!CustomerPrincipal.TryGetAccountId(context.User, out var accountId))
                {
                    return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized);
                }

                var command = new UpdateCustomerPreferencesCommand(
                    accountId, request.DisplayName, request.ContactPhone, request.NotifyByEmail, request.PreferredLanguage);
                if (await validator.ValidateAsync(command, ct) is { } invalid)
                {
                    return invalid;
                }

                var result = await handler.HandleAsync(command, ct);
                return result.IsSuccess ? TypedResults.NoContent() : result.Error.ToProblem();
            })
            .WithName("UpdatePortalProfile");

        portal.MapGet("/notifications", ([AsParameters] MyNotificationsQuery query, HttpContext context,
                PortalNotifications notifications, CancellationToken ct)
                => ForAccountAsync(context, async accountId => Result.Success(await notifications.GetAsync(accountId, query, ct))))
            .WithName("GetMyNotifications");

        portal.MapPost("/notifications/{notificationId:long}/read", (
                long notificationId, HttpContext context, PortalNotifications notifications, CancellationToken ct)
                => MarkReadAsync(context, notifications, notificationId, ct))
            .WithName("MarkNotificationRead");

        portal.MapPost("/notifications/read-all", (HttpContext context, PortalNotifications notifications, CancellationToken ct)
                => MarkReadAsync(context, notifications, null, ct))
            .WithName("MarkAllNotificationsRead");
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> MarkReadAsync(
        HttpContext context, PortalNotifications notifications, long? notificationId, CancellationToken ct)
    {
        if (!CustomerPrincipal.TryGetAccountId(context.User, out var accountId))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized);
        }

        var result = await notifications.MarkReadAsync(accountId, notificationId, ct);
        return result.IsSuccess ? TypedResults.NoContent() : result.Error.ToProblem();
    }

    private static async Task<Results<Ok<ExitTicket>, NotFound>> OwnerAction(HttpContext context, int id,
        ExitSecurity service, bool hold, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!CustomerPrincipal.TryGetAccountId(context.User, out var account)) return TypedResults.NotFound();
        var ticket = await service.OwnerAsync(account, id, hold, ct);
        return ticket == null ? TypedResults.NotFound() : TypedResults.Ok(ticket);
    }

    private static void MapPublic(RouteGroupBuilder publicApi)
    {
        publicApi.MapPost("/receive-ticket", async Task<Results<Ok<ExitTicket>, NotFound>>
            (HttpContext context, ReceiveTicket request, ExitSecurity service, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            var ticket = await service.RedeemAsync(request.Code, ct);
            return ticket == null ? TypedResults.NotFound() : TypedResults.Ok(ticket);
        }).WithName("ReceiveParkingTicket").RequireRateLimiting(RateLimitPolicies.PublicRead);
        publicApi.MapGet("/config", async (IOptions<CaptchaOptions> captcha, SmartPS.Web.Application.Abstractions.IPaymentAvailability payments, PublicQueries q, CancellationToken ct)
                => TypedResults.Ok(new PublicConfig(captcha.Value.Enabled ? captcha.Value.SiteKey : null, "2026-11", payments.OnlineEnabled, await q.AllowPayAtCounterAsync(ct))))
            .WithName("GetPublicConfig").RequireRateLimiting(RateLimitPolicies.PublicRead);

        publicApi.MapGet("/pricing", (PublicQueries q, CancellationToken ct) => q.GetPricingAsync(ct))
            .WithName("GetPublicPricing").RequireRateLimiting(RateLimitPolicies.PublicRead)
            .CacheOutput(p => p.Expire(TimeSpan.FromMinutes(1)));

        // 204 khi máy chủ chưa lấy được tỷ giá lần nào: web hiển thị VND
        publicApi.MapGet("/exchange-rate", Results<Ok<PublicExchangeRate>, NoContent> () => CurrencyRates.Current is { } rate
                ? TypedResults.Ok(new PublicExchangeRate(rate.VndPerUsd, rate.VndPerJpy, rate.Source, rate.PublishedAt))
                : TypedResults.NoContent())
            .WithName("GetPublicExchangeRate").RequireRateLimiting(RateLimitPolicies.PublicRead);

        publicApi.MapPost("/lookup/session", async Task<Results<Ok<SessionLookupResult>, ProblemHttpResult>> (
                LookupSessionQuery request, RequestValidator validator, PublicQueries q, CancellationToken ct) =>
            {
                if (await validator.ValidateAsync(request, ct) is { } invalid)
                {
                    return invalid;
                }

                var result = await q.LookupSessionAsync(request, ct);
                return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
            })
            .WithName("LookupSession").RequireRateLimiting(RateLimitPolicies.PublicLookup);

        publicApi.MapPost("/lookup/monthly-ticket", async Task<Results<Ok<MonthlyTicketLookupResult>, ProblemHttpResult>> (
                LookupMonthlyTicketQuery request, RequestValidator validator, PublicQueries q, CancellationToken ct) =>
            {
                if (await validator.ValidateAsync(request, ct) is { } invalid)
                {
                    return invalid;
                }

                var result = await q.LookupMonthlyTicketAsync(request, ct);
                return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
            })
            .WithName("LookupMonthlyTicket").RequireRateLimiting(RateLimitPolicies.PublicLookup);
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> SignInAsync(
        HttpContext context, CustomerSignInService signIn, Result<CustomerSignInTicket> result, bool isPersistent = true)
    {
        if (!result.IsSuccess)
        {
            return result.Error.ToProblem();
        }

        await signIn.SignInAsync(context, result.Value, isPersistent);
        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<T>, ProblemHttpResult>> ForAccountAsync<T>(HttpContext context, Func<int, Task<Result<T>>> query)
    {
        if (!CustomerPrincipal.TryGetAccountId(context.User, out var accountId))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized);
        }

        var result = await query(accountId);
        return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
    }
}

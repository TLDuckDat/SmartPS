using Microsoft.AspNetCore.Http.HttpResults;
using SmartPS.Constants;
using SmartPS.Models.Parking;
using SmartPS.Models.Portal;
using SmartPS.Web.Api.Http;
using SmartPS.Web.Api.Security;
using SmartPS.Web.Application.Common.Paging;
using SmartPS.Web.Application.Common.Results;
using SmartPS.Web.Application.Features.Registrations;

namespace SmartPS.Web.Api.Endpoints;

/// <summary>
/// Đơn đăng ký/gia hạn vé tháng online (PLAN giai đoạn 4): khách gửi và theo dõi ở /portal/registrations,
/// nhân viên duyệt và thu tiền tại quầy ở /admin/registrations.
/// </summary>
internal static class RegistrationEndpoints
{
    public sealed record SubmitRegistrationRequest(
        RegistrationType Type,
        int DurationMonths,
        PaymentPreference PaymentPreference,
        int? VehicleId,
        string? LicensePlate,
        int? VehicleTypeId,
        string? TicketCode,
        string? FullName,
        string? IdentityCard,
        string? ApartmentCode,
        string? Note);

    public sealed record ResubmitRequest(string? Note);

    public sealed record ReviewRequest(ReviewDecision Decision, string? ReasonCode, string? Note, string RowVersion);

    public sealed record ConfirmPaymentRequest(string RowVersion, PaymentMethod? Method = null);

    public sealed record PendingCount(int Count);

    public static RouteGroupBuilder MapRegistrationEndpoints(this RouteGroupBuilder api)
    {
        MapPortal(api.MapGroup("/portal/registrations").RequireAuthorization(Policies.Customer).WithTags("Portal"));
        MapAdmin(api.MapGroup("/admin/registrations").RequireAuthorization(Policies.AdminPortal).WithTags("Admin"));
        return api;
    }

    private static void MapPortal(RouteGroupBuilder portal)
    {
        portal.MapGet("/", async Task<Results<Ok<IReadOnlyList<RegistrationSummary>>, ProblemHttpResult>> (
                HttpContext context, PortalRegistrations registrations, CancellationToken ct) =>
            {
                if (!CustomerPrincipal.TryGetAccountId(context.User, out var accountId))
                {
                    return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized);
                }

                return TypedResults.Ok(await registrations.ListAsync(accountId, ct));
            })
            .WithName("GetMyRegistrations");

        portal.MapGet("/{requestCode}", async Task<Results<Ok<RegistrationDetail>, ProblemHttpResult>> (
                string requestCode, HttpContext context, PortalRegistrations registrations, CancellationToken ct) =>
            {
                if (!CustomerPrincipal.TryGetAccountId(context.User, out var accountId))
                {
                    return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized);
                }

                var result = await registrations.GetAsync(accountId, requestCode, ct);
                return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
            })
            .WithName("GetMyRegistration");

        portal.MapPost("/", async Task<Results<Created<SubmittedRegistration>, ProblemHttpResult>> (
                SubmitRegistrationRequest request, HttpContext context, RequestValidator validator,
                SubmitRegistrationHandler handler, CancellationToken ct) =>
            {
                if (!CustomerPrincipal.TryGetAccountId(context.User, out var accountId))
                {
                    return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized);
                }

                var command = new SubmitRegistrationCommand(accountId, request.Type, request.DurationMonths, request.PaymentPreference,
                    request.VehicleId, request.LicensePlate, request.VehicleTypeId, request.TicketCode, request.FullName,
                    request.IdentityCard, request.ApartmentCode, request.Note);
                if (await validator.ValidateAsync(command, ct) is { } invalid)
                {
                    return invalid;
                }

                var result = await handler.HandleAsync(command, ct);
                return result.IsSuccess
                    ? TypedResults.Created($"/api/v1/portal/registrations/{result.Value.RequestCode}", result.Value)
                    : result.Error.ToProblem();
            })
            .WithName("SubmitRegistration").RequireRateLimiting(RateLimitPolicies.PortalWrite)
            .WithSummary("Submit an online monthly pass application; renewals may be approved automatically.");

        portal.MapPost("/{requestCode}/cancel", (string requestCode, HttpContext context, PortalRegistrations registrations, CancellationToken ct)
                => ForAccountAsync(context, accountId => registrations.CancelAsync(accountId, requestCode, ct)))
            .WithName("CancelMyRegistration");

        portal.MapPost("/{requestCode}/resubmit", (string requestCode, ResubmitRequest request, HttpContext context,
                PortalRegistrations registrations, CancellationToken ct)
                => ForAccountAsync(context, accountId => registrations.ResubmitAsync(accountId, requestCode, Truncate(request.Note), ct)))
            .WithName("ResubmitMyRegistration");

        portal.MapPost("/{requestCode}/pay", async Task<Results<Ok<OnlinePaymentInfo>, ProblemHttpResult>> (
                string requestCode, HttpContext context, OnlineTicketPayments payments, CancellationToken ct) =>
            {
                if (!CustomerPrincipal.TryGetAccountId(context.User, out var accountId))
                {
                    return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized);
                }

                var result = await payments.StartAsync(accountId, requestCode, ct);
                return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
            })
            .WithName("StartRegistrationPayment").RequireRateLimiting(RateLimitPolicies.PortalWrite)
            .WithSummary("Create (or reuse) a VietQR payment for an approved application; 404 while online payment is turned off.");

        portal.MapGet("/{requestCode}/payment", async Task<Results<Ok<OnlinePaymentInfo>, ProblemHttpResult>> (
                string requestCode, HttpContext context, OnlineTicketPayments payments, CancellationToken ct) =>
            {
                if (!CustomerPrincipal.TryGetAccountId(context.User, out var accountId))
                {
                    return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized);
                }

                var result = await payments.GetStatusAsync(accountId, requestCode, ct);
                return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
            })
            .WithName("GetRegistrationPayment").RequireRateLimiting(RateLimitPolicies.PublicRead);

        portal.MapGet("/{requestCode}/attachments", async Task<Results<Ok<IReadOnlyList<AttachmentItem>>, ProblemHttpResult>> (
                string requestCode, HttpContext context, RegistrationAttachments attachments, CancellationToken ct) =>
            {
                if (!CustomerPrincipal.TryGetAccountId(context.User, out var accountId))
                {
                    return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized);
                }

                return TypedResults.Ok(await attachments.ListForCustomerAsync(accountId, requestCode, ct));
            })
            .WithName("GetMyRegistrationAttachments");

        // IFormFile kéo theo kiểm tra antiforgery dựng sẵn của ASP.NET (cần UseAntiforgery); SmartPS kiểm bằng
        // AntiforgeryValidationFilter cho cả nhóm /api/v1 nên tắt cơ chế dựng sẵn để không kiểm hai lần.
        portal.MapPost("/{requestCode}/attachments", async Task<Results<Created<AttachmentItem>, ProblemHttpResult>> (
                string requestCode, IFormFile file, HttpContext context, RegistrationAttachments attachments, CancellationToken ct) =>
            {
                if (!CustomerPrincipal.TryGetAccountId(context.User, out var accountId))
                {
                    return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized);
                }

                if (file.Length > RegistrationAttachments.MaxFileBytes)
                {
                    return new Error("Attachment.TooLarge", "Each file must be at most 5 MB.", ErrorType.Validation).ToProblem();
                }

                using var buffer = new MemoryStream();
                await file.CopyToAsync(buffer, ct);
                var result = await attachments.UploadAsync(accountId, requestCode, AttachmentKind.VehicleRegistration, buffer.ToArray(), ct);
                return result.IsSuccess
                    ? TypedResults.Created($"/api/v1/portal/registrations/{requestCode}/attachments/{result.Value.AttachmentId}", result.Value)
                    : result.Error.ToProblem();
            })
            .WithName("UploadRegistrationAttachment").DisableAntiforgery()
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(6 * 1024 * 1024))
            .WithRequestTimeout(RequestTimeoutPolicies.Upload)
            .RequireRateLimiting(RateLimitPolicies.PortalWrite);

        portal.MapGet("/{requestCode}/attachments/{attachmentId:int}", async Task<Results<FileStreamHttpResult, ProblemHttpResult>> (
                string requestCode, int attachmentId, HttpContext context, RegistrationAttachments attachments, CancellationToken ct) =>
            {
                if (!CustomerPrincipal.TryGetAccountId(context.User, out var accountId))
                {
                    return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized);
                }

                var result = await attachments.OpenForCustomerAsync(accountId, requestCode, attachmentId, ct);
                return result.IsSuccess
                    ? TypedResults.Stream(result.Value.Content, result.Value.ContentType, result.Value.FileName)
                    : result.Error.ToProblem();
            })
            .WithName("GetMyRegistrationAttachment");

        portal.MapDelete("/{requestCode}/attachments/{attachmentId:int}", (string requestCode, int attachmentId, HttpContext context,
                RegistrationAttachments attachments, CancellationToken ct)
                => ForAccountAsync(context, accountId => attachments.DeleteAsync(accountId, requestCode, attachmentId, ct)))
            .WithName("DeleteMyRegistrationAttachment");

        portal.MapGet("/{requestCode}/receipt", async Task<Results<FileContentHttpResult, ProblemHttpResult>> (
                string requestCode, HttpContext context, RegistrationReceipts receipts, CancellationToken ct) =>
            {
                if (!CustomerPrincipal.TryGetAccountId(context.User, out var accountId))
                {
                    return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized);
                }

                var result = await receipts.ForCustomerAsync(accountId, requestCode, ct);
                return result.IsSuccess
                    ? TypedResults.File(result.Value.Content, "application/pdf", result.Value.FileName)
                    : result.Error.ToProblem();
            })
            .WithName("GetMyRegistrationReceipt").Produces(StatusCodes.Status200OK, contentType: "application/pdf");
    }

    private static void MapAdmin(RouteGroupBuilder admin)
    {
        var view = Policies.Permission(Permissions.RegistrationView);
        var review = Policies.Permission(Permissions.RegistrationReview);

        admin.MapGet("/", ([AsParameters] SearchRegistrationsQuery query, AdminRegistrations q, CancellationToken ct) => q.SearchAsync(query, ct))
            .WithName("SearchRegistrations").RequireAuthorization(view);

        admin.MapGet("/pending-count", async (AdminRegistrations q, CancellationToken ct) => TypedResults.Ok(new PendingCount(await q.CountPendingAsync(ct))))
            .WithName("CountPendingRegistrations").RequireAuthorization(view);

        admin.MapGet("/{requestCode}", async Task<Results<Ok<AdminRegistrationDetail>, ProblemHttpResult>> (
                string requestCode, AdminRegistrations q, CancellationToken ct) =>
            {
                var result = await q.GetAsync(requestCode, ct);
                return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
            })
            .WithName("GetRegistration").RequireAuthorization(view);

        admin.MapGet("/{requestCode}/attachments", (string requestCode, RegistrationAttachments attachments, CancellationToken ct)
                => attachments.ListForStaffAsync(requestCode, ct))
            .WithName("GetRegistrationAttachments").RequireAuthorization(view);

        admin.MapGet("/{requestCode}/attachments/{attachmentId:int}", async Task<Results<FileStreamHttpResult, ProblemHttpResult>> (
                string requestCode, int attachmentId, RegistrationAttachments attachments, CancellationToken ct) =>
            {
                var result = await attachments.OpenForStaffAsync(requestCode, attachmentId, ct);
                return result.IsSuccess
                    ? TypedResults.Stream(result.Value.Content, result.Value.ContentType, result.Value.FileName)
                    : result.Error.ToProblem();
            })
            .WithName("GetRegistrationAttachment").RequireAuthorization(view);

        admin.MapGet("/{requestCode}/receipt", async Task<Results<FileContentHttpResult, ProblemHttpResult>> (
                string requestCode, string? lang, RegistrationReceipts receipts, CancellationToken ct) =>
            {
                var result = await receipts.ForStaffAsync(requestCode, lang, ct);
                return result.IsSuccess
                    ? TypedResults.File(result.Value.Content, "application/pdf", result.Value.FileName)
                    : result.Error.ToProblem();
            })
            .WithName("GetRegistrationReceipt").RequireAuthorization(view).RequireRateLimiting(RateLimitPolicies.Export)
            .Produces(StatusCodes.Status200OK, contentType: "application/pdf");

        admin.MapPost("/{requestCode}/review", async Task<Results<Ok<RegistrationActionResult>, ProblemHttpResult>> (
                string requestCode, ReviewRequest request, RequestValidator validator, AdminRegistrations q, CancellationToken ct) =>
            {
                var command = new ReviewRegistrationCommand(requestCode, request.Decision, request.ReasonCode, request.Note, request.RowVersion);
                if (await validator.ValidateAsync(command, ct) is { } invalid)
                {
                    return invalid;
                }

                var result = await q.ReviewAsync(command, ct);
                return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
            })
            .WithName("ReviewRegistration").RequireAuthorization(review);

        admin.MapPost("/{requestCode}/qr", TicketQrEndpoints.RegistrationAsync)
            .WithName("QuoteRegistrationQr").RequireAuthorization(review);

        admin.MapPost("/{requestCode}/confirm-payment", async Task<Results<Ok<RegistrationActionResult>, ProblemHttpResult>> (
                string requestCode, ConfirmPaymentRequest request, RequestValidator validator, AdminRegistrations q, CancellationToken ct) =>
            {
                var command = new ConfirmCounterPaymentCommand(requestCode, request.RowVersion, request.Method);
                if (await validator.ValidateAsync(command, ct) is { } invalid)
                {
                    return invalid;
                }

                var result = await q.ConfirmCounterPaymentAsync(command, ct);
                return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
            })
            .WithName("ConfirmRegistrationPayment").RequireAuthorization(review)
            .WithSummary("Record a payment at the counter (cash by default, or bank transfer/QR) and issue/renew the ticket in one audited transaction.");
    }

    private static string? Truncate(string? note) => note is { Length: > 500 } ? note[..500] : note;

    private static async Task<Results<NoContent, ProblemHttpResult>> ForAccountAsync(HttpContext context, Func<int, Task<Result>> action)
    {
        if (!CustomerPrincipal.TryGetAccountId(context.User, out var accountId))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized);
        }

        var result = await action(accountId);
        return result.IsSuccess ? TypedResults.NoContent() : result.Error.ToProblem();
    }
}

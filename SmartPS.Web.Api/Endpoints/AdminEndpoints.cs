using Microsoft.AspNetCore.Http.HttpResults;
using SmartPS.Constants;
using SmartPS.Models.Reports;
using SmartPS.Services.Audit;
using SmartPS.Services.Authorization;
using SmartPS.Services.Incidents;
using SmartPS.Web.Api.Http;
using SmartPS.Web.Api.Security;
using SmartPS.Web.Application.Common.Paging;
using SmartPS.Web.Application.Features.Admin.Audit;
using SmartPS.Web.Application.Features.Admin.Blacklist;
using SmartPS.Web.Application.Features.Admin.Chatbot;
using SmartPS.Web.Application.Features.Admin.Customers;
using SmartPS.Web.Application.Features.Admin.Operations;
using SmartPS.Web.Application.Features.Admin.Reports;
using SmartPS.Web.Application.Features.Admin.Sessions;
using SmartPS.Web.Application.Features.Admin.Shifts;
using SmartPS.Web.Application.Features.Admin.Tickets;
using SmartPS.Web.Application.Features.Auth.Staff;

namespace SmartPS.Web.Api.Endpoints;

/// <summary>
/// Khu quản trị – /api/v1/admin (API-CONTRACT.md §5). Cả nhóm yêu cầu phiên nhân viên đầy đủ + Web.AdminPortal;
/// từng endpoint yêu cầu thêm permission tương ứng (policy) và handler còn gọi guard của Core (phòng thủ 2 lớp, SEC-22).
/// </summary>
internal static class AdminEndpoints
{
    public static RouteGroupBuilder MapAdminEndpoints(this RouteGroupBuilder api)
    {
        var admin = api.MapGroup("/admin")
            .RequireAuthorization(Policies.AdminPortal)
            .WithTags("Admin");

        admin.MapGet("/me", GetMe).WithName("GetMyStaffProfile")
            .WithSummary("Profile and permissions of the signed-in staff member.");

        admin.MapGet("/dashboard", (OperationsQueries q, CancellationToken ct) => q.GetDashboardAsync(ct))
            .WithName("GetDashboard").RequireAuthorization(Policies.Permission(Permissions.ParkingView));

        admin.MapGet("/parking-map", (OperationsQueries q, CancellationToken ct) => q.GetParkingMapAsync(ct))
            .WithName("GetParkingMap").RequireAuthorization(Policies.Permission(Permissions.ParkingView));

        admin.MapGet("/incidents", (OperationsQueries q, CancellationToken ct) => q.GetIncidentsAsync(ct))
            .WithName("GetIncidents").RequireAuthorization(Policies.Permission(Permissions.IncidentManage));

        MapCustomerEndpoints(admin);
        MapParkingEndpoints(admin);
        MapReportEndpoints(admin);
        MapAuditEndpoints(admin);
        MapChatbotLogEndpoints(admin);

        return api;
    }

    private static void MapCustomerEndpoints(RouteGroupBuilder admin)
    {
        var configure = Policies.Permission(Permissions.ParkingConfigure);

        admin.MapGet("/customers", ([AsParameters] SearchCustomersQuery query, CustomerQueries q, CancellationToken ct)
                => q.SearchAsync(query, ct))
            .WithName("SearchCustomers").RequireAuthorization(configure);

        admin.MapGet("/customers/{customerId:int}", async Task<Results<Ok<CustomerDetail>, ProblemHttpResult>> (
                int customerId, CustomerQueries q, CancellationToken ct) =>
            {
                var result = await q.GetAsync(customerId, ct);
                return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
            })
            .WithName("GetCustomer").RequireAuthorization(configure);

        admin.MapGet("/households", ([AsParameters] SearchHouseholdsQuery query, CustomerQueries q, CancellationToken ct)
                => q.SearchHouseholdsAsync(query, ct))
            .WithName("SearchHouseholds").RequireAuthorization(configure);

        admin.MapGet("/monthly-tickets", ([AsParameters] SearchTicketsQuery query, TicketQueries q, CancellationToken ct)
                => q.SearchAsync(query, ct))
            .WithName("SearchMonthlyTickets").RequireAuthorization(configure);

        admin.MapGet("/monthly-tickets/{ticketId:int}/history", async Task<Results<Ok<IReadOnlyList<TicketHistoryItem>>, ProblemHttpResult>> (
                int ticketId, TicketQueries q, CancellationToken ct) =>
            {
                var result = await q.GetHistoryAsync(ticketId, ct);
                return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
            })
            .WithName("GetMonthlyTicketHistory").RequireAuthorization(configure);

        admin.MapGet("/blacklist", ([AsParameters] SearchBlacklistQuery query, BlacklistQueries q, CancellationToken ct)
                => q.SearchAsync(query, ct))
            .WithName("SearchBlacklist").RequireAuthorization(configure);
    }

    private static void MapParkingEndpoints(RouteGroupBuilder admin)
    {
        admin.MapGet("/parking-sessions", async Task<Results<Ok<PagedResult<SessionListItem>>, ProblemHttpResult>> (
                [AsParameters] SearchSessionsQuery query, SessionQueries q, CancellationToken ct) =>
            {
                var result = await q.SearchAsync(query, ct);
                return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
            })
            .WithName("SearchParkingSessions").RequireAuthorization(Policies.Permission(Permissions.ParkingView));

        admin.MapGet("/parking-sessions/{sessionId:int}", async Task<Results<Ok<SessionDetail>, ProblemHttpResult>> (
                int sessionId, SessionQueries q, CancellationToken ct) =>
            {
                var result = await q.GetAsync(sessionId, ct);
                return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
            })
            .WithName("GetParkingSession").RequireAuthorization(Policies.Permission(Permissions.ParkingView));

        admin.MapGet("/shifts/mine/active", (SmartPS.Services.Customers.ITicketsService tickets, CancellationToken ct) =>
            tickets.HasActiveShiftAsync(ct)).WithName("HasActiveShift");

        admin.MapGet("/shifts", ([AsParameters] SearchShiftsQuery query, ShiftQueries q, CancellationToken ct) => q.SearchAsync(query, ct))
            .WithName("SearchShifts").RequireAuthorization(Policies.Permission(Permissions.ShiftView));
    }

    private static void MapReportEndpoints(RouteGroupBuilder admin)
    {
        admin.MapGet("/reports/options", (ReportQueries q, CancellationToken ct) => q.GetOptionsAsync(ct))
            .WithName("GetReportOptions").RequireAuthorization(Policies.Permission(Permissions.ReportView));

        admin.MapPost("/reports/monthly-tickets", async Task<Results<Ok<MonthlyTicketRevenue>, ProblemHttpResult>> (
                ReportQuery query, RequestValidator validator, ReportQueries q, CancellationToken ct) =>
            {
                if (await validator.ValidateAsync(query, ct) is { } invalid)
                {
                    return invalid;
                }

                var result = await q.GetMonthlyTicketRevenueAsync(query, ct);
                return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
            })
            .WithName("GetMonthlyTicketRevenue").RequireAuthorization(Policies.Permission(Permissions.ReportView));

        admin.MapPost("/reports/query", async Task<Results<Ok<ReportResult>, ProblemHttpResult>> (
                ReportQuery query, RequestValidator validator, ReportQueries q, CancellationToken ct) =>
            {
                if (await validator.ValidateAsync(query, ct) is { } invalid)
                {
                    return invalid;
                }

                var result = await q.RunAsync(query, ct);
                return result.IsSuccess ? TypedResults.Ok(result.Value) : result.Error.ToProblem();
            })
            .WithName("RunReport").RequireAuthorization(Policies.Permission(Permissions.ReportView));

        admin.MapPost("/reports/export", async Task<Results<FileContentHttpResult, ProblemHttpResult>> (
                ReportQuery query, RequestValidator validator, ReportQueries q, CancellationToken ct) =>
            {
                if (await validator.ValidateAsync(query, ct) is { } invalid)
                {
                    return invalid;
                }

                var result = await q.ExportAsync(query, ct);
                return result.IsSuccess
                    ? TypedResults.File(result.Value.Content, ReportFile.ContentType, result.Value.FileName)
                    : result.Error.ToProblem();
            })
            .WithName("ExportReport")
            .RequireAuthorization(Policies.Permission(Permissions.ReportExport))
            .RequireRateLimiting(RateLimitPolicies.Export);
    }

    private static void MapChatbotLogEndpoints(RouteGroupBuilder admin)
    {
        admin.MapGet("/chatbot-questions", async Task<Results<Ok<PagedResult<ChatQuestionItem>>, ProblemHttpResult>> (
                [AsParameters] ChatQuestionSearchQuery query, RequestValidator validator, ChatbotLogQueries q, CancellationToken ct) =>
            {
                if (await validator.ValidateAsync(query, ct) is { } invalid)
                {
                    return invalid;
                }

                return TypedResults.Ok(await q.SearchAsync(query, ct));
            })
            .WithName("SearchChatbotQuestions").RequireAuthorization(Policies.Permission(Permissions.AuditView))
            .WithSummary("Questions customers asked the chatbot (menu picks and typed text).");
    }

    private static void MapAuditEndpoints(RouteGroupBuilder admin)
    {
        admin.MapGet("/audit", async Task<Results<Ok<PagedResult<AuditEntryItem>>, ProblemHttpResult>> (
                [AsParameters] AuditSearchQuery query, RequestValidator validator, AuditQueries q, CancellationToken ct) =>
            {
                if (await validator.ValidateAsync(query, ct) is { } invalid)
                {
                    return invalid;
                }

                return TypedResults.Ok(await q.SearchAsync(query, ct));
            })
            .WithName("SearchAudit").RequireAuthorization(Policies.Permission(Permissions.AuditView));

        admin.MapPost("/audit/verify", (AuditQueries q, CancellationToken ct) => q.VerifyAsync(ct))
            .WithName("VerifyAudit")
            .RequireAuthorization(Policies.Permission(Permissions.AuditVerify))
            .RequireRateLimiting(RateLimitPolicies.Export);
    }

    private static Results<Ok<StaffProfile>, UnauthorizedHttpResult> GetMe(ICurrentUserContext currentUser)
        => currentUser.User is { } user
            ? TypedResults.Ok(StaffSessionReader.ToProfile(user))
            : TypedResults.Unauthorized();
}

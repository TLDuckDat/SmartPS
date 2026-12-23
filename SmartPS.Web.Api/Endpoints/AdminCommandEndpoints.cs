using Microsoft.AspNetCore.Http.HttpResults;
using SmartPS.Constants;
using SmartPS.Web.Api.Http;
using SmartPS.Web.Api.Security;
using SmartPS.Web.Application.Common.Results;
using SmartPS.Web.Application.Features.Admin.Commands;

namespace SmartPS.Web.Api.Endpoints;

/// <summary>
/// Thao tác ghi của khu quản trị (PLAN 5.1–5.2): vé tháng, khách hàng, hộ dân, xe, danh sách đen. Policy Parking.Configure
/// ở tầng HTTP + guard của service lõi (phòng thủ 2 lớp); mọi lệnh đi qua bộ lọc XSRF của nhóm /api/v1.
/// </summary>
internal static class AdminCommandEndpoints
{
    public static RouteGroupBuilder MapAdminCommandEndpoints(this RouteGroupBuilder api)
    {
        var admin = api.MapGroup("/admin")
            .RequireAuthorization(Policies.AdminPortal)
            .RequireAuthorization(Policies.Permission(Permissions.ParkingConfigure))
            .WithTags("Admin");

        admin.MapPost("/monthly-tickets/qr", TicketQrEndpoints.QuoteAsync).WithName("QuoteTicketQr");
        admin.MapPost("/monthly-tickets", (IssueTicketCommand c, RequestValidator v, AdminCommands q, CancellationToken ct)
            => Run(v, c, () => q.IssueTicketAsync(c, ct), ct)).WithName("IssueMonthlyTicket");
        admin.MapPost("/monthly-tickets/{ticketId:int}/renew", (int ticketId, RenewTicketCommand c, RequestValidator v, AdminCommands q, CancellationToken ct)
            => Run(v, c, () => q.RenewTicketAsync(ticketId, c, ct), ct)).WithName("RenewMonthlyTicket");
        admin.MapPost("/monthly-tickets/{ticketId:int}/change-plate", (int ticketId, ChangeTicketPlateCommand c, RequestValidator v, AdminCommands q, CancellationToken ct)
            => Run(v, c, () => q.ChangePlateAsync(ticketId, c, ct), ct)).WithName("ChangeMonthlyTicketPlate");
        admin.MapPost("/monthly-tickets/{ticketId:int}/toggle-lock", (int ticketId, ReasonCommand c, RequestValidator v, AdminCommands q, CancellationToken ct)
            => Run(v, c, () => q.ToggleLockAsync(ticketId, c, ct), ct)).WithName("ToggleMonthlyTicketLock");
        admin.MapPost("/monthly-tickets/{ticketId:int}/cancel", (int ticketId, ReasonCommand c, RequestValidator v, AdminCommands q, CancellationToken ct)
            => Run(v, c, () => q.CancelTicketAsync(ticketId, c, ct), ct)).WithName("CancelMonthlyTicket");

        admin.MapPost("/customers", (AddCustomerCommand c, RequestValidator v, AdminCommands q, CancellationToken ct)
            => Run(v, c, () => q.AddCustomerAsync(c, ct), ct)).WithName("AddCustomer");
        admin.MapDelete("/customers/{customerId:int}", (int customerId, AdminCommands q, CancellationToken ct)
            => Run(() => q.DeleteCustomerAsync(customerId, ct))).WithName("DeleteCustomer");
        admin.MapPost("/customers/{customerId:int}/vehicles", (int customerId, AddVehicleCommand c, RequestValidator v, AdminCommands q, CancellationToken ct)
            => Run(v, c, () => q.AddVehicleAsync(customerId, c, ct), ct)).WithName("AddVehicle");
        admin.MapDelete("/vehicles/{vehicleId:int}", (int vehicleId, AdminCommands q, CancellationToken ct)
            => Run(() => q.DeleteVehicleAsync(vehicleId, ct))).WithName("DeleteVehicle");

        admin.MapPost("/households", (AddHouseholdCommand c, RequestValidator v, AdminCommands q, CancellationToken ct)
            => Run(v, c, () => q.AddHouseholdAsync(c, ct), ct)).WithName("AddHousehold");
        admin.MapDelete("/households/{householdId:int}", (int householdId, AdminCommands q, CancellationToken ct)
            => Run(() => q.DeleteHouseholdAsync(householdId, ct))).WithName("DeleteHousehold");

        admin.MapPost("/blacklist", (AddBlacklistCommand c, RequestValidator v, AdminCommands q, CancellationToken ct)
            => Run(v, c, () => q.AddBlacklistAsync(c, ct), ct)).WithName("AddBlacklist");
        admin.MapPost("/blacklist/{blacklistId:int}/toggle", (int blacklistId, AdminCommands q, CancellationToken ct)
            => Run(() => q.ToggleBlacklistAsync(blacklistId, ct))).WithName("ToggleBlacklist");
        admin.MapDelete("/blacklist/{blacklistId:int}", (int blacklistId, AdminCommands q, CancellationToken ct)
            => Run(() => q.DeleteBlacklistAsync(blacklistId, ct))).WithName("DeleteBlacklist");

        MapOperations(api.MapGroup("/admin").RequireAuthorization(Policies.AdminPortal).WithTags("Admin"));
        return api;
    }

    /// <summary>Ca trực, sự cố, bảng giá, cài đặt (PLAN 5.3, 5.8) – mỗi endpoint một quyền riêng.</summary>
    private static void MapOperations(RouteGroupBuilder admin)
    {
        admin.MapPost("/shifts/{shiftId:int}/review", (int shiftId, ReviewShiftCommand c, RequestValidator v, OperationsAdministration q, CancellationToken ct)
                => Run(v, c, () => q.ReviewShiftAsync(shiftId, c, ct), ct))
            .WithName("ReviewShift").RequireAuthorization(Policies.Permission(Permissions.ShiftReview));
        admin.MapPost("/shifts/{shiftId:int}/adjust", (int shiftId, AdjustShiftCommand c, RequestValidator v, OperationsAdministration q, CancellationToken ct)
                => Run(v, c, () => q.AdjustShiftAsync(shiftId, c, ct), ct))
            .WithName("AdjustShift").RequireAuthorization(Policies.Permission(Permissions.ShiftAdjust));

        admin.MapPost("/incidents", (ReportIncidentCommand c, RequestValidator v, OperationsAdministration q, CancellationToken ct)
                => Run(v, c, () => q.ReportIncidentAsync(c, ct), ct))
            .WithName("ReportIncident").RequireAuthorization(Policies.Permission(Permissions.IncidentManage));
        admin.MapPost("/incidents/{incidentId:int}/resolve", (int incidentId, ResolveIncidentCommand c, RequestValidator v, OperationsAdministration q, CancellationToken ct)
                => Run(v, c, () => q.ResolveIncidentAsync(incidentId, c, ct), ct))
            .WithName("ResolveIncident").RequireAuthorization(Policies.Permission(Permissions.IncidentManage));

        admin.MapGet("/pricing", (OperationsAdministration q, CancellationToken ct) => q.GetPricingAsync(ct))
            .WithName("GetPricing").RequireAuthorization(Policies.Permission(Permissions.PricingManage));
        admin.MapPut("/pricing", (SmartPS.Services.Pricing.PricingConfiguration c, RequestValidator v, OperationsAdministration q, CancellationToken ct)
                => Run(v, c, () => q.SavePricingAsync(c, ct), ct))
            .WithName("SavePricing").RequireAuthorization(Policies.Permission(Permissions.PricingManage));

        admin.MapGet("/settings", (OperationsAdministration q, CancellationToken ct) => q.GetSettingsAsync(ct))
            .WithName("GetSettings").RequireAuthorization(Policies.Permission(Permissions.SettingsManage));
        admin.MapPut("/settings", (SystemSettingsView c, RequestValidator v, OperationsAdministration q, CancellationToken ct)
                => Run(v, c, () => q.SaveSettingsAsync(c, ct), ct))
            .WithName("SaveSettings").RequireAuthorization(Policies.Permission(Permissions.SettingsManage));
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> Run<T>(
        RequestValidator validator, T command, Func<Task<Result>> action, CancellationToken ct)
        where T : notnull
    {
        if (await validator.ValidateAsync(command, ct) is { } invalid)
        {
            return invalid;
        }

        return await Run(action);
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> Run(Func<Task<Result>> action)
    {
        var result = await action();
        return result.IsSuccess ? TypedResults.NoContent() : result.Error.ToProblem();
    }
}

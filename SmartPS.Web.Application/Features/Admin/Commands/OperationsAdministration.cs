using System.Globalization;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SmartPS.Constants;
using SmartPS.Data;
using SmartPS.Models.Audit;
using SmartPS.Models.Incidents;
using SmartPS.Models.Parking;
using SmartPS.Models.Shifts;
using SmartPS.Services.Audit;
using SmartPS.Services.Authorization;
using SmartPS.Services.Incidents;
using SmartPS.Services.Pricing;
using SmartPS.Services.Settings;
using SmartPS.Web.Application.Common.Results;

namespace SmartPS.Web.Application.Features.Admin.Commands;

public sealed record ReviewShiftCommand(string? Note);

public sealed record AdjustShiftCommand(AdjustmentDirection Direction, PaymentMethod PaymentMethod, decimal Amount, string? ReferenceCode, string Note);

public sealed record ReportIncidentCommand(IncidentType Type, string? LicensePlate, string Description);

public sealed record ResolveIncidentCommand(string ResolutionNotes);

/// <summary>Cấu hình cổng khách (DATA-MODEL §4) – Q7 tự duyệt gia hạn, Q8 giờ giữ chỗ, Q9 trả tại quầy.</summary>
public sealed record PortalSettings(bool AllowOnlineRegistration, bool AutoApproveRenewals, int PaymentHoldHours, bool AllowPayAtCounter);

public sealed record SystemSettingsView(OperationalSettings Operational, PortalSettings Portal);

public sealed class AdjustShiftValidator : AbstractValidator<AdjustShiftCommand>
{
    public AdjustShiftValidator()
    {
        RuleFor(x => x.Direction).IsInEnum();
        RuleFor(x => x.PaymentMethod).IsInEnum();
        RuleFor(x => x.Amount).GreaterThan(0).LessThanOrEqualTo(IPricingService.MaxPrice);
        RuleFor(x => x.ReferenceCode).MaximumLength(50);
        RuleFor(x => x.Note).NotEmpty().MaximumLength(500);
    }
}

public sealed class ReviewShiftValidator : AbstractValidator<ReviewShiftCommand>
{
    public ReviewShiftValidator() => RuleFor(x => x.Note).MaximumLength(500);
}

public sealed class ReportIncidentValidator : AbstractValidator<ReportIncidentCommand>
{
    public ReportIncidentValidator()
    {
        RuleFor(x => x.Type).IsInEnum();
        RuleFor(x => x.LicensePlate).MaximumLength(20);
        RuleFor(x => x.Description).NotEmpty().MaximumLength(1000);
    }
}

public sealed class ResolveIncidentValidator : AbstractValidator<ResolveIncidentCommand>
{
    public ResolveIncidentValidator() => RuleFor(x => x.ResolutionNotes).NotEmpty().MaximumLength(1000);
}

public sealed class PricingConfigurationValidator : AbstractValidator<PricingConfiguration>
{
    public PricingConfigurationValidator()
    {
        RuleFor(x => x.Rules).NotNull().Must(r => r.Count <= 20);
        RuleForEach(x => x.Rules).ChildRules(rule =>
        {
            rule.RuleFor(r => r.VehicleTypeId).GreaterThan(0);
            rule.RuleFor(r => r.Block4hPrice).InclusiveBetween(0, IPricingService.MaxPrice);
            rule.RuleFor(r => r.DailyPrice).InclusiveBetween(0, IPricingService.MaxPrice);
            rule.RuleFor(r => r.Monthly1Price).InclusiveBetween(0, IPricingService.MaxPrice);
            rule.RuleFor(r => r.Monthly3Price).InclusiveBetween(0, IPricingService.MaxPrice);
            rule.RuleFor(r => r.Monthly6Price).InclusiveBetween(0, IPricingService.MaxPrice);
            rule.RuleFor(r => r.OvernightSurcharge).InclusiveBetween(0, IPricingService.MaxPrice);
            rule.RuleFor(r => r.OverQuotaDailyPrice).InclusiveBetween(0, IPricingService.MaxPrice);
            rule.RuleFor(r => r.GracePeriodMinutes).InclusiveBetween(0, IPricingService.MaxGracePeriodMinutes);
            rule.RuleFor(r => r.Description).MaximumLength(200);
            rule.RuleFor(r => r.LoadedStamp).MaximumLength(500);
        });
        RuleFor(x => x.DefaultMaxVehiclesPerHousehold).InclusiveBetween(OperationalSettings.MinVehiclesPerHousehold, OperationalSettings.MaxVehiclesPerHouseholdLimit);
    }
}

public sealed class SystemSettingsValidator : AbstractValidator<SystemSettingsView>
{
    public SystemSettingsValidator()
    {
        RuleFor(x => x.Operational.OverstayThresholdHours).InclusiveBetween(OperationalSettings.MinOverstayHours, OperationalSettings.MaxOverstayHours);
        RuleFor(x => x.Operational.MaxVehiclesPerHousehold)
            .InclusiveBetween(OperationalSettings.MinVehiclesPerHousehold, OperationalSettings.MaxVehiclesPerHouseholdLimit);
        RuleFor(x => x.Portal.PaymentHoldHours).InclusiveBetween(1, 168);
    }
}

/// <summary>
/// Ca trực, sự cố, bảng giá và cài đặt (PLAN 5.3, 5.8) – gọi service lõi của desktop (cùng guard, quy tắc, nhật ký).
/// Cấu hình cổng khách lưu trên ParkingSettings, cần Settings.Manage và được ghi nhật ký SETTINGS_UPDATE.
/// </summary>
public sealed class OperationsAdministration(
    IDbContextFactory<SmartPsDbContext> dbFactory,
    SmartPS.Services.Shifts.IShiftService shifts,
    IIncidentService incidents,
    IPricingService pricing,
    ISystemSettingsService settings,
    IAuthorizationGuard guard,
    ICurrentUserContext currentUser,
    IAuditService audit)
{
    public Task<Result> ReviewShiftAsync(int shiftId, ReviewShiftCommand command, CancellationToken ct)
        => GuardedAsync(() => shifts.ReviewShiftAsync(shiftId, currentUser.User!.UserId, command.Note?.Trim(), ct));

    public Task<Result> AdjustShiftAsync(int shiftId, AdjustShiftCommand command, CancellationToken ct)
        => GuardedAsync(() => shifts.CreateManualTransactionAsync(shiftId, currentUser.User!.UserId, FinancialTransactionType.Adjustment,
            command.PaymentMethod, command.Direction == AdjustmentDirection.Decrease ? -command.Amount : command.Amount,
            command.ReferenceCode, command.Note.Trim(), ct));

    public async Task<Result> ReportIncidentAsync(ReportIncidentCommand command, CancellationToken ct)
        => (await incidents.ReportAsync(command.Type, string.IsNullOrWhiteSpace(command.LicensePlate) ? null : command.LicensePlate.Trim(),
            command.Description.Trim(), ct)).ToResult();

    public async Task<Result> ResolveIncidentAsync(int incidentId, ResolveIncidentCommand command, CancellationToken ct)
        => (await incidents.ResolveAsync(incidentId, command.ResolutionNotes.Trim(), ct)).ToResult();

    public Task<PricingConfiguration> GetPricingAsync(CancellationToken ct) => pricing.LoadPoliciesAsync(ct);

    public async Task<Result> SavePricingAsync(PricingConfiguration configuration, CancellationToken ct)
        => (await pricing.SavePoliciesAsync(configuration, ct)).ToResult();

    public async Task<SystemSettingsView> GetSettingsAsync(CancellationToken ct)
    {
        var operational = await settings.GetOperationalSettingsAsync(ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var row = await db.ParkingSettings.AsNoTracking().OrderBy(s => s.SettingsId).FirstOrDefaultAsync(ct) ?? new ParkingSettings();
        return new SystemSettingsView(operational,
            new PortalSettings(row.AllowOnlineRegistration, row.AutoApproveRenewals, row.PaymentHoldHours, row.AllowPayAtCounter));
    }

    public async Task<Result> SaveSettingsAsync(SystemSettingsView view, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(view);
        var operational = await settings.UpdateOperationalSettingsAsync(view.Operational, ct);
        if (!operational.Success)
        {
            return operational.ToResult();
        }

        await guard.DemandAsync(Permissions.SettingsManage, "ParkingSettings", cancellationToken: ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var row = await db.ParkingSettings.OrderBy(s => s.SettingsId).FirstOrDefaultAsync(ct);
        if (row is null)
        {
            row = new ParkingSettings();
            db.ParkingSettings.Add(row);
        }

        var before = new PortalSettings(row.AllowOnlineRegistration, row.AutoApproveRenewals, row.PaymentHoldHours, row.AllowPayAtCounter);
        row.AllowOnlineRegistration = view.Portal.AllowOnlineRegistration;
        row.AutoApproveRenewals = view.Portal.AutoApproveRenewals;
        row.PaymentHoldHours = view.Portal.PaymentHoldHours;
        row.AllowPayAtCounter = view.Portal.AllowPayAtCounter;
        await db.SaveChangesAsync(ct);
        if (before != view.Portal)
        {
            await audit.LogAsync(new AuditEntry(AuditActions.SettingsUpdate, AuditOutcome.Success, "ParkingSettings",
                row.SettingsId.ToString(CultureInfo.InvariantCulture), new { Portal = new { Before = before, After = view.Portal } }), ct);
        }

        return Result.Success();
    }

    private static async Task<Result> GuardedAsync<T>(Func<Task<T>> action)
    {
        try
        {
            await action();
            return Result.Success();
        }
        catch (KeyNotFoundException ex)
        {
            return Error.NotFound("Operation.NotFound", "The record does not exist.") with { Detail = ex.Message };
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return Error.Validation("Operation.Rejected", "The request was rejected by a business rule.") with { Detail = ex.Message };
        }
    }
}

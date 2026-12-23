using FluentValidation;
using SmartPS.Models.Parking;
using SmartPS.Services.Common;
using SmartPS.Services.Customers;
using SmartPS.Services.GateControl;
using SmartPS.Services.Security;
using SmartPS.Services.Settings;
using SmartPS.Web.Application.Common.Results;
using SmartPS.Web.Application.Common.Security;

namespace SmartPS.Web.Application.Features.Admin.Commands;

/// <summary>
/// <see cref="OperationResult"/> của service lõi → <see cref="Result"/>. <see cref="Error.Detail"/> mang thông điệp nghiệp vụ
/// đã bản địa hoá (vd "Phương tiện này đang có vé tháng còn hiệu lực") để giao diện hiển thị nguyên văn như desktop.
/// </summary>
public static class OperationResults
{
    public static Result ToResult(this OperationResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.Success
            ? Result.Success()
            : result.Error switch
            {
                OperationError.ShiftRequired => Error.Validation("Shift.Required", "Open your shift first."),
                OperationError.PermissionDenied => Error.Forbidden("Security.Forbidden", "You do not have permission to perform this action."),
                OperationError.NotFound => Error.NotFound("Operation.NotFound", "The record does not exist.") with { Detail = result.Message },
                OperationError.Validation => Error.Validation("Operation.Rejected", "The request was rejected by a business rule.") with { Detail = result.Message },
                _ => new Error("Operation.Failed", "The operation could not be completed.", ErrorType.Unexpected) { Detail = result.Message },
            };
    }
}

public sealed record IssueTicketCommand(int CustomerId, int VehicleId, int DurationMonths, PaymentMethod PaymentMethod, decimal? ConfirmedAmount = null);

public sealed record RenewTicketCommand(int AddedMonths, PaymentMethod PaymentMethod, decimal? ConfirmedAmount = null);

public sealed record ChangeTicketPlateCommand(int NewVehicleId, string Reason);

public sealed record ReasonCommand(string Reason);

public sealed record AddCustomerCommand(string FullName, string PhoneNumber, string? IdentityCard, int? HouseholdId, string? InitialPlate, int? InitialVehicleTypeId);

public sealed record AddHouseholdCommand(string ApartmentCode, int? MaxVehicles, string? Notes);

public sealed record AddVehicleCommand(string LicensePlate, int VehicleTypeId);

public sealed record AddBlacklistCommand(string LicensePlate, string Reason, string? Notes, int? CustomerId);

public sealed class IssueTicketValidator : AbstractValidator<IssueTicketCommand>
{
    public IssueTicketValidator()
    {
        RuleFor(x => x.CustomerId).GreaterThan(0);
        RuleFor(x => x.VehicleId).GreaterThan(0);
        RuleFor(x => x.DurationMonths).InclusiveBetween(1, 24);
        RuleFor(x => x.PaymentMethod).IsInEnum();
        RuleFor(x => x.ConfirmedAmount).NotNull().GreaterThan(0).When(x => x.PaymentMethod == PaymentMethod.VietQR);
    }
}

public sealed class RenewTicketValidator : AbstractValidator<RenewTicketCommand>
{
    public RenewTicketValidator()
    {
        RuleFor(x => x.AddedMonths).InclusiveBetween(1, 24);
        RuleFor(x => x.PaymentMethod).IsInEnum();
        RuleFor(x => x.ConfirmedAmount).NotNull().GreaterThan(0).When(x => x.PaymentMethod == PaymentMethod.VietQR);
    }
}

public sealed class ChangeTicketPlateValidator : AbstractValidator<ChangeTicketPlateCommand>
{
    public ChangeTicketPlateValidator()
    {
        RuleFor(x => x.NewVehicleId).GreaterThan(0);
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
    }
}

public sealed class ReasonValidator : AbstractValidator<ReasonCommand>
{
    public ReasonValidator() => RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
}

public sealed class AddCustomerValidator : AbstractValidator<AddCustomerCommand>
{
    public AddCustomerValidator()
    {
        RuleFor(x => x.FullName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.PhoneNumber).NotEmpty().MaximumLength(20).Must(ContactRules.IsVietnamMobile).WithErrorCode("Contact.InvalidPhone");
        RuleFor(x => x.IdentityCard).Must(v => IdentityCardProtector.Normalize(v!).Length == 12).WithErrorCode("Contact.InvalidIdentityCard")
            .When(x => !string.IsNullOrWhiteSpace(x.IdentityCard));
        RuleFor(x => x.HouseholdId).GreaterThan(0).When(x => x.HouseholdId.HasValue);
        RuleFor(x => x.InitialPlate).MaximumLength(LicensePlateNormalizer.MaxRawLength)
            .Must(p => LicensePlateNormalizer.IsValid(p)).WithErrorCode("Registration.InvalidPlate").When(x => !string.IsNullOrWhiteSpace(x.InitialPlate));
        RuleFor(x => x.InitialVehicleTypeId).NotNull().When(x => !string.IsNullOrWhiteSpace(x.InitialPlate));
    }
}

public sealed class AddHouseholdValidator : AbstractValidator<AddHouseholdCommand>
{
    public AddHouseholdValidator()
    {
        RuleFor(x => x.ApartmentCode).NotEmpty().MaximumLength(20);
        RuleFor(x => x.MaxVehicles).InclusiveBetween(OperationalSettings.MinVehiclesPerHousehold, OperationalSettings.MaxVehiclesPerHouseholdLimit).When(x => x.MaxVehicles.HasValue);
        RuleFor(x => x.Notes).MaximumLength(500);
    }
}

public sealed class AddVehicleValidator : AbstractValidator<AddVehicleCommand>
{
    public AddVehicleValidator()
    {
        RuleFor(x => x.LicensePlate).NotEmpty().MaximumLength(LicensePlateNormalizer.MaxRawLength)
            .Must(LicensePlateNormalizer.IsValid).WithErrorCode("Registration.InvalidPlate");
        RuleFor(x => x.VehicleTypeId).GreaterThan(0);
    }
}

public sealed class AddBlacklistValidator : AbstractValidator<AddBlacklistCommand>
{
    public AddBlacklistValidator()
    {
        RuleFor(x => x.LicensePlate).NotEmpty().MaximumLength(LicensePlateNormalizer.MaxRawLength)
            .Must(LicensePlateNormalizer.IsValid).WithErrorCode("Registration.InvalidPlate");
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Notes).MaximumLength(500);
        RuleFor(x => x.CustomerId).GreaterThan(0).When(x => x.CustomerId.HasValue);
    }
}

/// <summary>
/// Thao tác ghi của khu quản trị (PLAN 5.1–5.2) – gọi đúng service lõi mà desktop dùng nên cùng quy tắc nghiệp vụ,
/// cùng kiểm quyền (guard ghi ACCESS_DENIED) và cùng nhật ký kiểm toán; mã VT- cấp trong audited transaction của service.
/// </summary>
public sealed class AdminCommands(ITicketsService tickets, ICustomersService customers, IVehiclesService vehicles)
{
    public async Task<Result> IssueTicketAsync(IssueTicketCommand c, CancellationToken ct)
        => (await tickets.IssueTicketAsync(new IssueTicketRequest(c.CustomerId, c.VehicleId, c.DurationMonths, c.PaymentMethod, c.ConfirmedAmount), ct)).ToResult();

    public async Task<Result> RenewTicketAsync(int ticketId, RenewTicketCommand c, CancellationToken ct)
        => (await tickets.RenewTicketAsync(new RenewTicketRequest(ticketId, c.AddedMonths, c.PaymentMethod, c.ConfirmedAmount), ct)).ToResult();

    public async Task<Result> ChangePlateAsync(int ticketId, ChangeTicketPlateCommand c, CancellationToken ct)
        => (await tickets.ChangePlateAsync(new ChangePlateRequest(ticketId, c.NewVehicleId, c.Reason.Trim()), ct)).ToResult();

    public async Task<Result> ToggleLockAsync(int ticketId, ReasonCommand c, CancellationToken ct)
        => (await tickets.ToggleLockTicketAsync(ticketId, c.Reason.Trim(), ct)).ToResult();

    public async Task<Result> CancelTicketAsync(int ticketId, ReasonCommand c, CancellationToken ct)
        => (await tickets.CancelTicketAsync(ticketId, c.Reason.Trim(), ct)).ToResult();

    public async Task<Result> AddCustomerAsync(AddCustomerCommand c, CancellationToken ct)
        => (await customers.AddCustomerAsync(new CreateCustomerRequest(c.FullName.Trim(), ContactRules.NormalizePhone(c.PhoneNumber),
            string.IsNullOrWhiteSpace(c.IdentityCard) ? null : c.IdentityCard.Trim(), c.HouseholdId,
            string.IsNullOrWhiteSpace(c.InitialPlate) ? null : c.InitialPlate.Trim(), c.InitialVehicleTypeId), ct)).ToResult();

    public async Task<Result> DeleteCustomerAsync(int customerId, CancellationToken ct)
        => (await customers.DeleteCustomerAsync(customerId, ct)).ToResult();

    public async Task<Result> AddHouseholdAsync(AddHouseholdCommand c, CancellationToken ct)
        => (await customers.AddHouseholdAsync(new CreateHouseholdRequest(c.ApartmentCode.Trim().ToUpperInvariant(), c.MaxVehicles,
            string.IsNullOrWhiteSpace(c.Notes) ? null : c.Notes.Trim()), ct)).ToResult();

    public async Task<Result> DeleteHouseholdAsync(int householdId, CancellationToken ct)
        => (await customers.DeleteHouseholdAsync(householdId, ct)).ToResult();

    public async Task<Result> AddVehicleAsync(int customerId, AddVehicleCommand c, CancellationToken ct)
        => (await vehicles.AddVehicleAsync(new CreateVehicleRequest(customerId, c.LicensePlate.Trim(), c.VehicleTypeId), ct)).ToResult();

    public async Task<Result> DeleteVehicleAsync(int vehicleId, CancellationToken ct)
        => (await vehicles.DeleteVehicleAsync(vehicleId, ct)).ToResult();

    public async Task<Result> AddBlacklistAsync(AddBlacklistCommand c, CancellationToken ct)
        => (await customers.AddBlacklistAsync(c.LicensePlate.Trim(), c.Reason.Trim(), string.IsNullOrWhiteSpace(c.Notes) ? null : c.Notes.Trim(),
            c.CustomerId, ct)).ToResult();

    public async Task<Result> ToggleBlacklistAsync(int blacklistId, CancellationToken ct)
        => (await customers.ToggleBlacklistAsync(blacklistId, ct)).ToResult();

    public async Task<Result> DeleteBlacklistAsync(int blacklistId, CancellationToken ct)
        => (await customers.DeleteBlacklistAsync(blacklistId, ct)).ToResult();
}

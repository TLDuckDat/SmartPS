using System.Data;
using System.Globalization;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SmartPS.Constants;
using SmartPS.Data;
using SmartPS.Models.Audit;
using SmartPS.Models.Parking;
using SmartPS.Models.Portal;
using SmartPS.Services.Audit;
using SmartPS.Services.Common;
using SmartPS.Services.GateControl;
using SmartPS.Services.Security;
using SmartPS.Web.Application.Abstractions;
using SmartPS.Web.Application.Common.Results;
using SmartPS.Web.Application.Common.Security;
using SmartPS.Web.Application.Features.Auth.Customer;
using SmartPS.Web.Application.Features.Portal;

namespace SmartPS.Web.Application.Features.Registrations;

/// <summary>
/// Đơn khách gửi. Tuỳ <see cref="Type"/>: NewCustomer (tài khoản chưa liên kết – cần họ tên, CCCD đầy đủ, biển số, loại xe),
/// NewTicket (VehicleId của mình hoặc biển số + loại xe mới), Renew (TicketCode), ChangePlate (TicketCode + xe mới).
/// </summary>
public sealed record SubmitRegistrationCommand(
    int AccountId,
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

public sealed record RegistrationSummary(
    string RequestCode, RegistrationType Type, RegistrationStatus Status, string LicensePlate, string VehicleTypeName,
    int DurationMonths, decimal QuotedAmount, DateTime SubmittedAt, DateTime? ExpiresAt);

public sealed record RegistrationDetail(
    string RequestCode, RegistrationType Type, RegistrationStatus Status, string LicensePlate, string VehicleTypeName,
    int DurationMonths, decimal QuotedAmount, PaymentPreference PaymentPreference, string? ExistingTicketCode,
    string? ResultTicketCode, string? CustomerNote, string? ReviewNote, string? RejectReasonCode, bool AutoApproved,
    DateTime SubmittedAt, DateTime? ReviewedAt, DateTime? ExpiresAt, DateTime UpdatedAt);

public sealed record SubmittedRegistration(string RequestCode, RegistrationStatus Status);

public sealed class SubmitRegistrationValidator : AbstractValidator<SubmitRegistrationCommand>
{
    public SubmitRegistrationValidator()
    {
        RuleFor(x => x.Type).IsInEnum();
        RuleFor(x => x.PaymentPreference).IsInEnum();
        RuleFor(x => x.DurationMonths).Must(m => RegistrationRules.AllowedDurations.Contains(m))
            .When(x => x.Type != RegistrationType.ChangePlate);
        RuleFor(x => x.LicensePlate).MaximumLength(LicensePlateNormalizer.MaxRawLength)
            .Must(p => LicensePlateNormalizer.IsValid(p)).When(x => !string.IsNullOrWhiteSpace(x.LicensePlate))
            .WithErrorCode("Registration.InvalidPlate");
        RuleFor(x => x.TicketCode).MaximumLength(30);
        RuleFor(x => x.FullName).MaximumLength(100);
        RuleFor(x => x.ApartmentCode).MaximumLength(20);
        RuleFor(x => x.Note).MaximumLength(500);
        RuleFor(x => x.IdentityCard).MaximumLength(20);

        When(x => x.Type == RegistrationType.NewCustomer, () =>
        {
            RuleFor(x => x.FullName).NotEmpty();
            RuleFor(x => x.IdentityCard).NotEmpty()
                .Must(v => IdentityCardProtector.Normalize(v ?? string.Empty).Length == 12).WithErrorCode("Contact.InvalidIdentityCard");
            RuleFor(x => x.LicensePlate).NotEmpty();
            RuleFor(x => x.VehicleTypeId).NotNull();
        });
        When(x => x.Type is RegistrationType.Renew or RegistrationType.ChangePlate, () => RuleFor(x => x.TicketCode).NotEmpty());
        When(x => x.Type is RegistrationType.NewTicket or RegistrationType.ChangePlate, () =>
            RuleFor(x => x).Must(x => x.VehicleId is not null || (!string.IsNullOrWhiteSpace(x.LicensePlate) && x.VehicleTypeId is not null))
                .WithName("vehicle").WithErrorCode(RegistrationErrors.VehicleNotFound));
    }
}

/// <summary>Khách gửi đơn (PLAN 4.4): kiểm điều kiện, chốt giá, cấp mã DK- trong giao dịch có khoá nhật ký; gia hạn đủ điều kiện được tự duyệt (Q7).</summary>
public sealed class SubmitRegistrationHandler(
    IDbContextFactory<SmartPsDbContext> dbFactory,
    IdentityCardProtector protector,
    IPaymentAvailability payments,
    IAuditService audit,
    IEmailSender email,
    TimeProvider clock)
{
    public async Task<Result<SubmittedRegistration>> HandleAsync(SubmitRegistrationCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        var now = clock.GetUtcNow().UtcDateTime;
        await using var db = await dbFactory.CreateDbContextAsync(ct);

        var account = await db.CustomerAccounts.FirstOrDefaultAsync(
            a => a.CustomerAccountId == command.AccountId && a.Status == CustomerAccountStatus.Active, ct);
        if (account is null)
        {
            return Error.Unauthorized("Auth.SessionExpired", "The session is no longer valid.");
        }

        var settings = await RegistrationRules.SettingsAsync(db, ct);
        if (!settings.AllowOnlineRegistration)
        {
            return RegistrationErrors.Validation(RegistrationErrors.Disabled, "Online registration is turned off.");
        }

        // Đổi biển số không thu phí nên không phụ thuộc hình thức thanh toán đang bật/tắt
        if (command.Type != RegistrationType.ChangePlate
            && (command.PaymentPreference == PaymentPreference.Online && !payments.OnlineEnabled
                || command.PaymentPreference == PaymentPreference.AtCounter && !settings.AllowPayAtCounter))
        {
            return RegistrationErrors.Validation(RegistrationErrors.PayAtCounterDisabled, "This payment option is not available.");
        }

        var request = new RegistrationRequest
        {
            CustomerAccountId = account.CustomerAccountId,
            CustomerId = account.CustomerId,
            Type = command.Type,
            DurationMonths = command.Type == RegistrationType.ChangePlate ? 0 : command.DurationMonths,
            PaymentPreference = command.PaymentPreference,
            CustomerNote = Clean(command.Note),
            SubmittedAt = now,
            UpdatedAt = now,
        };

        if (await DescribeAsync(db, request, command, account, ct) is { } describeError)
        {
            return describeError;
        }

        if (await RegistrationRules.HasOtherOpenRequestAsync(db, request, ct))
        {
            return RegistrationErrors.Validation(RegistrationErrors.DuplicateOpen, "There is already an open application for this vehicle or ticket.");
        }

        if (request.Type != RegistrationType.ChangePlate)
        {
            var quote = await RegistrationRules.QuoteAsync(db, request.VehicleTypeId, request.DurationMonths, ct);
            if (quote is null)
            {
                return RegistrationErrors.Validation(RegistrationErrors.NoPrice, "No monthly price is configured for this vehicle type.");
            }

            (request.QuotedAmount, request.PricingPolicyVersionId) = quote.Value;
        }

        var autoApproved = false;
        await using (var tx = await audit.BeginAuditedTransactionAsync(db, IsolationLevel.ReadCommitted, ct))
        {
            request.RequestCode = await DocumentCodes.NextAsync(
                db.RegistrationRequests.Select(r => r.RequestCode), DocumentCodes.DailyPrefix(DocumentCodes.Registration, now), 4, ct);
            db.RegistrationRequests.Add(request);
            await db.SaveChangesAsync(ct);
            await audit.AppendAsync(db, RegistrationAudit.Entry(AuditActions.RegistrationSubmitted, request,
                CustomerAccounts.Actor(account, account.Email), new { request.Type, request.QuotedAmount, request.DurationMonths }), ct);

            if (await CanAutoApproveAsync(db, request, settings, now, ct)
                && request.AutoApprove(now, TimeSpan.FromHours(settings.PaymentHoldHours)) is null)
            {
                autoApproved = true;
                PortalNotifications.AddRegistration(db, request, NotificationType.RegistrationApproved, now);
                await audit.AppendAsync(db, RegistrationAudit.Entry(AuditActions.RegistrationApproved, request,
                    RegistrationAudit.System, new { Auto = true }), ct);
            }

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        if (autoApproved && account.NotifyByEmail)
        {
            await email.SendAsync(CustomerEmails.RegistrationUpdate(account.Email, request.RequestCode, "Approved", account.PreferredLanguage), ct);
        }

        return new SubmittedRegistration(request.RequestCode, request.Status);
    }

    /// <summary>Điền xe/vé/khách theo loại đơn; mọi thứ tham chiếu phải thuộc chính khách đang đăng nhập (SEC-21).</summary>
    private async Task<Error?> DescribeAsync(
        SmartPsDbContext db, RegistrationRequest request, SubmitRegistrationCommand command, CustomerAccount account, CancellationToken ct)
    {
        if (command.Type == RegistrationType.NewCustomer)
        {
            if (account.CustomerId is not null)
            {
                return RegistrationErrors.Validation(RegistrationErrors.AlreadyLinked, "Your account is already linked; choose a new ticket instead.");
            }

            if (!protector.IsConfigured)
            {
                return RegistrationErrors.Validation(RegistrationErrors.IdentityKeysMissing, "Identity card encryption is not configured.");
            }

            var identity = protector.Protect(command.IdentityCard!);
            request.IdentityCardEncrypted = identity.Encrypted;
            request.IdentityCardHash = identity.Hash;
            request.IdentityCardLast4 = identity.Last4;
            request.ApplicantFullName = command.FullName!.Trim();
            request.ApplicantPhone = account.ContactPhone;
            request.ApartmentCode = Clean(command.ApartmentCode)?.ToUpperInvariant();
            return await SetNewVehicleAsync(db, request, command.LicensePlate!, command.VehicleTypeId!.Value, ct);
        }

        if (account.CustomerId is not { } customerId)
        {
            return RegistrationErrors.Validation(RegistrationErrors.NotLinked, "Link your parking profile first, or apply as a new customer.");
        }

        if (command.Type is RegistrationType.Renew or RegistrationType.ChangePlate)
        {
            var code = command.TicketCode!.Trim().ToUpperInvariant();
            var ticket = await db.MonthlyTickets.AsNoTracking().FirstOrDefaultAsync(t => t.TicketCode == code && t.CustomerId == customerId, ct);
            if (ticket is null)
            {
                return Error.NotFound(RegistrationErrors.TicketNotFound, "The monthly ticket does not exist.");
            }

            var renewable = command.Type == RegistrationType.Renew
                ? ticket.Status is MonthlyTicketStatus.Active or MonthlyTicketStatus.Expired
                : ticket.Status == MonthlyTicketStatus.Active && ticket.EndDate > clock.GetUtcNow().UtcDateTime;
            if (!renewable)
            {
                return RegistrationErrors.Validation(RegistrationErrors.TicketNotRenewable, "This ticket cannot be renewed or changed online.");
            }

            request.ExistingTicketId = ticket.TicketId;
            if (command.Type == RegistrationType.Renew)
            {
                request.LicensePlate = ticket.RegisteredLicensePlate;
                request.VehicleTypeId = ticket.VehicleTypeId;
                request.VehicleId = ticket.VehicleId;
                return null;
            }

            // Đổi biển số: xe mới phải cùng loại với vé (giá vé đã trả theo loại xe)
            var error = await SetVehicleAsync(db, request, command, customerId, ct);
            if (error is not null)
            {
                return error;
            }

            if (LicensePlateNormalizer.Normalize(request.LicensePlate) == LicensePlateNormalizer.Normalize(ticket.RegisteredLicensePlate))
            {
                return RegistrationErrors.Validation("Registration.SamePlate", "The new license plate is the same as the plate on the ticket.");
            }

            return request.VehicleTypeId != ticket.VehicleTypeId
                ? RegistrationErrors.Validation("Registration.VehicleTypeMismatch", "The new vehicle must be of the same type as the ticket.")
                : null;
        }

        return await SetVehicleAsync(db, request, command, customerId, ct);
    }

    private static async Task<Error?> SetVehicleAsync(
        SmartPsDbContext db, RegistrationRequest request, SubmitRegistrationCommand command, int customerId, CancellationToken ct)
    {
        if (command.VehicleId is { } vehicleId)
        {
            var vehicle = await db.Vehicles.AsNoTracking()
                .FirstOrDefaultAsync(v => v.VehicleId == vehicleId && v.OwnerCustomerId == customerId && v.IsActive, ct);
            if (vehicle is null)
            {
                return Error.NotFound(RegistrationErrors.VehicleNotFound, "The vehicle does not exist.");
            }

            request.VehicleId = vehicle.VehicleId;
            request.LicensePlate = vehicle.LicensePlate;
            request.VehicleTypeId = vehicle.VehicleTypeId;
            return null;
        }

        return await SetNewVehicleAsync(db, request, command.LicensePlate!, command.VehicleTypeId!.Value, ct);
    }

    private static async Task<Error?> SetNewVehicleAsync(
        SmartPsDbContext db, RegistrationRequest request, string plate, int vehicleTypeId, CancellationToken ct)
    {
        if (!await db.VehicleTypes.AnyAsync(t => t.VehicleTypeId == vehicleTypeId, ct))
        {
            return RegistrationErrors.Validation("Registration.InvalidVehicleType", "Unknown vehicle type.");
        }

        request.LicensePlate = plate.Trim().ToUpperInvariant();
        request.VehicleTypeId = vehicleTypeId;
        return null;
    }

    /// <summary>Q7 + DATA-MODEL §3: chỉ gia hạn, đã liên kết, vé Active/Expired, không có kiểm tra chặn hay đơn mở trùng.</summary>
    private static async Task<bool> CanAutoApproveAsync(
        SmartPsDbContext db, RegistrationRequest request, ParkingSettings settings, DateTime now, CancellationToken ct)
    {
        if (request.Type != RegistrationType.Renew || !settings.AutoApproveRenewals || request.CustomerId is null)
        {
            return false;
        }

        var checks = await RegistrationRules.RunChecksAsync(db, request, now, ct);
        return !checks.Any(c => c.Level == RegistrationCheckLevel.Blocking || c.Code == "DuplicateOpenRequest");
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>Khách xem / huỷ / bổ sung đơn của chính mình.</summary>
public sealed class PortalRegistrations(IDbContextFactory<SmartPsDbContext> dbFactory, IAuditService audit, TimeProvider clock)
{
    public async Task<IReadOnlyList<RegistrationSummary>> ListAsync(int accountId, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.RegistrationRequests.AsNoTracking()
            .Where(r => r.CustomerAccountId == accountId)
            .OrderByDescending(r => r.SubmittedAt)
            .Take(50)
            .Select(r => new RegistrationSummary(r.RequestCode, r.Type, r.Status, r.LicensePlate, r.VehicleType!.TypeName,
                r.DurationMonths, r.QuotedAmount, r.SubmittedAt, r.ExpiresAt))
            .ToListAsync(ct);
    }

    public async Task<Result<RegistrationDetail>> GetAsync(int accountId, string requestCode, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var detail = await RegistrationQueries.Details(db.RegistrationRequests.AsNoTracking()
                .Where(r => r.CustomerAccountId == accountId && r.RequestCode == requestCode), db)
            .FirstOrDefaultAsync(ct);
        return detail is null ? RegistrationErrors.NotFoundError() : detail;
    }

    public async Task<Result> CancelAsync(int accountId, string requestCode, CancellationToken ct)
        => await ChangeAsync(accountId, requestCode, AuditActions.RegistrationCancelled, (r, now) => r.Cancel(now), ct);

    public async Task<Result> ResubmitAsync(int accountId, string requestCode, string? note, CancellationToken ct)
        => await ChangeAsync(accountId, requestCode, AuditActions.RegistrationResubmitted,
            (r, now) => r.Resubmit(now, string.IsNullOrWhiteSpace(note) ? null : note.Trim()), ct);

    private async Task<Result> ChangeAsync(
        int accountId, string requestCode, string action, Func<RegistrationRequest, DateTime, string?> change, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var request = await db.RegistrationRequests.Include(r => r.CustomerAccount)
            .FirstOrDefaultAsync(r => r.CustomerAccountId == accountId && r.RequestCode == requestCode, ct);
        if (request is null)
        {
            return RegistrationErrors.NotFoundError();
        }

        if (change(request, now) is not null)
        {
            return RegistrationErrors.Transition();
        }

        await using (var tx = await audit.BeginAuditedTransactionAsync(db, IsolationLevel.ReadCommitted, ct))
        {
            await db.SaveChangesAsync(ct);
            await audit.AppendAsync(db, RegistrationAudit.Entry(action, request,
                CustomerAccounts.Actor(request.CustomerAccount, request.CustomerAccount!.Email)), ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        return Result.Success();
    }
}

internal static class RegistrationAudit
{
    /// <summary>Thao tác tự động (tự duyệt gia hạn, job nền) – không có người dùng.</summary>
    public static readonly AuditActor System = new(null, "system", "System");

    public static AuditEntry Entry(string action, RegistrationRequest request, AuditActor? actor, object? extra = null)
        => new(action, AuditOutcome.Success, "RegistrationRequest", request.RequestId.ToString(CultureInfo.InvariantCulture),
            new { request.RequestCode, Status = request.Status.ToString(), Extra = extra }, actor);
}

internal static class RegistrationQueries
{
    public static IQueryable<RegistrationDetail> Details(IQueryable<RegistrationRequest> source, SmartPsDbContext db)
        => source.Select(r => new RegistrationDetail(
            r.RequestCode, r.Type, r.Status, r.LicensePlate, r.VehicleType!.TypeName, r.DurationMonths, r.QuotedAmount,
            r.PaymentPreference,
            r.ExistingTicket != null ? r.ExistingTicket.TicketCode : null,
            db.MonthlyTickets.Where(t => t.TicketId == r.ResultTicketId).Select(t => t.TicketCode).FirstOrDefault(),
            r.CustomerNote, r.ReviewNote, r.RejectReasonCode, r.AutoApproved, r.SubmittedAt, r.ReviewedAt, r.ExpiresAt, r.UpdatedAt));
}

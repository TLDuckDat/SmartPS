using SmartPS.Services.Customers;
using Microsoft.EntityFrameworkCore;
using SmartPS.Data;
using SmartPS.Models.Parking;
using SmartPS.Models.Portal;
using SmartPS.Services.GateControl;
using SmartPS.Web.Application.Common.Results;

namespace SmartPS.Web.Application.Features.Registrations;

/// <summary>Mã lỗi ổn định của luồng đơn đăng ký online.</summary>
public static class RegistrationErrors
{
    public const string Disabled = "Registration.Disabled";
    public const string NotLinked = "Registration.NotLinked";
    public const string AlreadyLinked = "Registration.AlreadyLinked";
    public const string VehicleNotFound = "Registration.VehicleNotFound";
    public const string TicketNotFound = "Registration.TicketNotFound";
    public const string TicketNotRenewable = "Registration.TicketNotRenewable";
    public const string DuplicateOpen = "Registration.DuplicateOpen";
    public const string ChecksFailed = "Registration.ChecksFailed";
    public const string NoPrice = "Registration.NoPrice";
    public const string NotFound = "Registration.NotFound";
    public const string InvalidTransition = RegistrationRequest.InvalidTransition;
    public const string Conflict = "Registration.Conflict";
    public const string PayAtCounterDisabled = "Registration.PayAtCounterDisabled";
    public const string IdentityKeysMissing = "Registration.IdentityKeysMissing";

    public static Error Validation(string code, string message) => Error.Validation(code, message);

    /// <summary>Hết suất/không đủ điều kiện mua vé tháng – kèm lý do cụ thể từ <c>MonthlyQuota</c> để màn hình hiển thị.</summary>
    public static Error Quota(string reason) => Error.Validation("Registration.Quota", reason) with { Detail = reason };

    public static Error Transition() => Error.Conflict(InvalidTransition, "The application is not in a state that allows this action.");

    public static Error NotFoundError() => Error.NotFound(NotFound, "The application does not exist.");
}

/// <summary>Mức độ của một kết quả kiểm tra tự động khi duyệt đơn.</summary>
public enum RegistrationCheckLevel
{
    /// <summary>Thông tin cho nhân viên (vd khách đã có hồ sơ).</summary>
    Info,
    /// <summary>Nên xem kỹ nhưng vẫn duyệt được (vd vượt hạn mức xe của hộ).</summary>
    Warning,
    /// <summary>Không được duyệt (vd biển số trong danh sách đen).</summary>
    Blocking,
}

public sealed record RegistrationCheck(string Code, RegistrationCheckLevel Level);

/// <summary>Báo giá + kiểm tra nghiệp vụ dùng chung cho cổng khách, khu duyệt đơn và lúc cấp vé.</summary>
public static class RegistrationRules
{
    // A preference never authorizes a charge. Reconcile stale forms with the current settings.
    public static PaymentPreference ResolvePayment(PaymentPreference requested, bool counter, bool online)
        => (counter, online) switch
        {
            (false, false) => PaymentPreference.Deferred,
            (false, true) => PaymentPreference.Online,
            (true, false) => PaymentPreference.AtCounter,
            _ => requested == PaymentPreference.Online ? PaymentPreference.Online : PaymentPreference.AtCounter
        };

    public static readonly IReadOnlyList<int> AllowedDurations = [1, 3, 6];

    public static async Task<ParkingSettings> SettingsAsync(SmartPsDbContext db, CancellationToken ct)
        => await db.ParkingSettings.AsNoTracking().OrderBy(s => s.SettingsId).FirstOrDefaultAsync(ct) ?? new ParkingSettings();

    /// <summary>
    /// Giá vé tháng theo bảng giá hiện hành – cùng công thức với cấp vé tại quầy (TicketsService); kèm phiên bản bảng giá
    /// mới nhất của loại xe để đối chiếu sau này.
    /// </summary>
    public static async Task<Error?> ApplyMonthlyQuoteAsync(SmartPsDbContext db, RegistrationRequest request, DateTime now, CancellationToken ct)
    {
        if (request.Type == RegistrationType.ChangePlate) return null;
        var quote = await QuoteAsync(db, request.VehicleTypeId, request.DurationMonths, ct);
        if (quote is null)
            return RegistrationErrors.Validation(RegistrationErrors.NoPrice, "No monthly price is configured for this vehicle type.");
        var policy = await MonthlyQuota.EvaluateAsync(db, request.VehicleTypeId, request.CustomerId, request.ExistingTicketId, now, ct, request);
        if (policy.Error != null) return RegistrationErrors.Quota(policy.Error);
        request.IsWaitlisted = policy.Wait;
        request.QuotaHouseholdId = policy.Household;
        request.PriceGroup = policy.Group;
        request.AppliedPercent = policy.Percent;
        request.QuotedAmount = policy.Price(quote.Value.Amount);
        request.PricingPolicyVersionId = quote.Value.VersionId;
        return null;
    }

    public static async Task<(decimal Amount, int? VersionId)?> QuoteAsync(
        SmartPsDbContext db, int vehicleTypeId, int months, CancellationToken ct)
    {
        var rule = await db.PricingRules.AsNoTracking().FirstOrDefaultAsync(r => r.VehicleTypeId == vehicleTypeId, ct);
        if (rule is null || rule.Monthly1Price <= 0)
        {
            return null;
        }

        var amount = months switch
        {
            1 => rule.Monthly1Price,
            3 => rule.Monthly3Price > 0 ? rule.Monthly3Price : rule.Monthly1Price * 3,
            6 => rule.Monthly6Price > 0 ? rule.Monthly6Price : rule.Monthly1Price * 6,
            _ => rule.Monthly1Price * months,
        };
        var versionId = await db.PricingPolicyVersions.AsNoTracking()
            .Where(v => v.VehicleTypeId == vehicleTypeId)
            .OrderByDescending(v => v.VersionNumber)
            .Select(v => (int?)v.VersionId)
            .FirstOrDefaultAsync(ct);
        return (amount, versionId);
    }

    public static string PlateKey(string plate) => LicensePlateNormalizer.Normalize(plate);

    public static async Task<bool> IsBlacklistedAsync(SmartPsDbContext db, string plate, CancellationToken ct)
    {
        var key = PlateKey(plate);
        var plates = await db.BlacklistedVehicles.AsNoTracking().Where(b => b.IsActive).Select(b => b.LicensePlate).ToListAsync(ct);
        return plates.Any(p => PlateKey(p) == key);
    }

    /// <summary>Xe đang hoạt động có biển số này (so theo dạng chuẩn hoá), nếu có.</summary>
    public static async Task<Vehicle?> FindVehicleAsync(SmartPsDbContext db, string plate, CancellationToken ct)
    {
        // DB lưu biển số theo cách nhân viên gõ ("30A-123.45"); quy mô vài trăm xe nên so dạng chuẩn hoá trong bộ nhớ
        var key = PlateKey(plate);
        var plates = await db.Vehicles.AsNoTracking().Where(v => v.IsActive)
            .Select(v => new { v.VehicleId, v.LicensePlate }).ToListAsync(ct);
        var match = plates.FirstOrDefault(v => PlateKey(v.LicensePlate) == key);
        return match is null ? null : await db.Vehicles.FirstAsync(v => v.VehicleId == match.VehicleId, ct);
    }

    public static Task<bool> HasOtherOpenRequestAsync(SmartPsDbContext db, RegistrationRequest request, CancellationToken ct)
    {
        var open = new[]
        {
            RegistrationStatus.Submitted, RegistrationStatus.UnderReview, RegistrationStatus.NeedsMoreInfo,
            RegistrationStatus.AwaitingPayment, RegistrationStatus.Paid,
        };
        return db.RegistrationRequests.AnyAsync(r => r.RequestId != request.RequestId && open.Contains(r.Status)
            && (r.LicensePlate == request.LicensePlate
                || (request.ExistingTicketId != null && r.ExistingTicketId == request.ExistingTicketId)), ct);
    }

    /// <summary>
    /// Kiểm tra tự động khi duyệt (PLAN 4.5): danh sách đen, biển số thuộc khách khác, vé còn hiệu lực trùng xe,
    /// trạng thái vé gia hạn (ADR-014), khách trùng CCCD/SĐT, hạn mức xe của hộ, đơn mở trùng.
    /// </summary>
    public static async Task<IReadOnlyList<RegistrationCheck>> RunChecksAsync(
        SmartPsDbContext db, RegistrationRequest request, DateTime now, CancellationToken ct)
    {
        var checks = new List<RegistrationCheck>();
        if (await IsBlacklistedAsync(db, request.LicensePlate, ct))
        {
            checks.Add(new("Blacklisted", RegistrationCheckLevel.Blocking));
        }

        var vehicle = await FindVehicleAsync(db, request.LicensePlate, ct);
        var ownerId = request.CustomerId ?? await ExistingCustomerByIdentityAsync(db, request, ct);
        if (vehicle is not null && vehicle.OwnerCustomerId != ownerId && request.Type != RegistrationType.Renew)
        {
            checks.Add(new("PlateOwnedByAnotherCustomer", RegistrationCheckLevel.Blocking));
        }

        if (vehicle is not null && request.Type is RegistrationType.NewTicket or RegistrationType.NewCustomer or RegistrationType.ChangePlate
            && await db.MonthlyTickets.AnyAsync(t => t.VehicleId == vehicle.VehicleId && t.EndDate > now
                && (t.Status == MonthlyTicketStatus.Active || t.Status == MonthlyTicketStatus.Suspended), ct))
        {
            checks.Add(new("VehicleHasValidTicket", RegistrationCheckLevel.Blocking));
        }

        if (request.ExistingTicketId is { } ticketId)
        {
            var status = await db.MonthlyTickets.Where(t => t.TicketId == ticketId).Select(t => (MonthlyTicketStatus?)t.Status).FirstOrDefaultAsync(ct);
            if (status is null or MonthlyTicketStatus.Suspended or MonthlyTicketStatus.Cancelled)
            {
                checks.Add(new("TicketNotRenewable", RegistrationCheckLevel.Blocking));
            }
        }

        if (request.CustomerId is null)
        {
            if (ownerId is not null)
            {
                checks.Add(new("IdentityMatchesExistingCustomer", RegistrationCheckLevel.Info));
            }
            else if (request.ApplicantPhone is { } phone && await db.Customers.AnyAsync(c => c.PhoneNumber == phone && c.IsActive, ct))
            {
                checks.Add(new("PhoneMatchesExistingCustomer", RegistrationCheckLevel.Warning));
            }
        }

        if (await IsOverHouseholdQuotaAsync(db, request, ownerId, ct))
        {
            checks.Add(new("HouseholdQuotaExceeded", RegistrationCheckLevel.Warning));
        }

        if (await HasOtherOpenRequestAsync(db, request, ct))
        {
            checks.Add(new("DuplicateOpenRequest", RegistrationCheckLevel.Warning));
        }

        return checks;
    }

    public static async Task<int?> ExistingCustomerByIdentityAsync(SmartPsDbContext db, RegistrationRequest request, CancellationToken ct)
    {
        if (request.IdentityCardHash is not { } hash)
        {
            return null;
        }

        return await db.Customers.Where(c => c.IdentityCardHash == hash && c.IsActive).Select(c => (int?)c.CustomerId).FirstOrDefaultAsync(ct);
    }

    private static async Task<bool> IsOverHouseholdQuotaAsync(SmartPsDbContext db, RegistrationRequest request, int? customerId, CancellationToken ct)
    {
        if (request.Type is RegistrationType.Renew or RegistrationType.ChangePlate)
        {
            return false;
        }

        var household = customerId is null
            ? request.ApartmentCode is { } code ? await db.Households.AsNoTracking().FirstOrDefaultAsync(h => h.ApartmentCode == code && h.IsActive, ct) : null
            : await db.Customers.Where(c => c.CustomerId == customerId).Select(c => c.Household).FirstOrDefaultAsync(ct);
        if (household is null)
        {
            return false;
        }

        var limit = household.MaxVehicles ?? (await SettingsAsync(db, ct)).DefaultMaxVehiclesPerHousehold;
        var current = await db.MonthlyTickets.CountAsync(t => t.Customer!.HouseholdId == household.HouseholdId &&
            (t.Status == MonthlyTicketStatus.Active || t.Status == MonthlyTicketStatus.Suspended) && t.EndDate > DateTime.UtcNow, ct);
        return current + 1 > limit;
    }
}

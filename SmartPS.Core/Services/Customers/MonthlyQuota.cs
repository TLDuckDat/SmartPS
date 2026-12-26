using Microsoft.EntityFrameworkCore;
using SmartPS.Data;
using SmartPS.Models.Parking;
using SmartPS.Models.Portal;

namespace SmartPS.Services.Customers;

public record MonthlyDecision(string Group, int Percent, int? Household, string? Error, bool Wait)
{
    public decimal Price(decimal amount) => Math.Round(amount * Percent / 100m, MidpointRounding.AwayFromZero);
}

public static class MonthlyQuota
{
    public static int Limit(int count, int percent) => count * Math.Clamp(percent, 0, 100) / 100;

    public static async Task<MonthlyDecision> EvaluateAsync(SmartPsDbContext db, int type, int? customerId,
        int? ticketId, DateTime now, CancellationToken ct, RegistrationRequest? request = null)
    {
        var settings = await db.ParkingSettings.FirstOrDefaultAsync(ct) ?? new ParkingSettings();
        var vehicle = await db.VehicleTypes.SingleAsync(x => x.VehicleTypeId == type, ct);
        var hash = request?.IdentityCardHash;
        var owner = customerId != null
            ? await db.Customers.Include(x => x.Household).SingleOrDefaultAsync(x => x.CustomerId == customerId, ct)
            : hash == null ? null : await db.Customers.Include(x => x.Household)
                .FirstOrDefaultAsync(x => x.IsActive && x.IdentityCardHash == hash, ct);
        var home = owner?.Household is { IsActive: true } active ? active : null;
        if (owner == null && request?.ApartmentCode is { } apt)
            home = await db.Households.FirstOrDefaultAsync(x => x.IsActive && x.ApartmentCode == apt, ct);
        var homeId = home?.HouseholdId;
        if (owner is { IsActive: false } || (owner?.HouseholdId != null && home == null))
            return new("Inactive", 100, null, "Hồ sơ hoặc căn hộ đã ngừng hoạt động", false);
        hash = owner?.IdentityCardHash ?? hash;
        var id = owner?.CustomerId;
        var requestId = request?.RequestId ?? 0;
        var live = db.MonthlyTickets.Where(x => x.EndDate > now &&
            (x.Status == MonthlyTicketStatus.Active || x.Status == MonthlyTicketStatus.Suspended));
        var renewal = await live.SingleOrDefaultAsync(x => x.TicketId == ticketId, ct);
        if (ticketId != null && renewal != null && renewal.CustomerId != customerId)
            return new("Invalid", 100, null, "Vé không thuộc khách hàng", false);
        var others = live.Where(x => x.TicketId != ticketId);
        // An unexpired renewal already occupies a slot through its existing ticket.
        var holds = db.RegistrationRequests.Where(x => x.RequestId != requestId &&
            x.Type != RegistrationType.ChangePlate &&
            (x.Status == RegistrationStatus.Paid || (x.Status == RegistrationStatus.AwaitingPayment && x.ExpiresAt > now)) &&
            !live.Any(t => t.TicketId == x.ExistingTicketId));
        string? error = null;
        var group = "External";
        var percent = settings.ExternalPricePercent;
        if (home != null)
        {
            // Renewals retain the order in which the household first received its passes.
            var prior = others.Where(x => x.Customer!.HouseholdId == homeId);
            if (renewal != null)
                prior = prior.Where(x => x.StartDate < renewal.StartDate ||
                    (x.StartDate == renewal.StartDate && x.TicketId < renewal.TicketId));
            var count = await prior.CountAsync(ct);
            if (renewal == null) count += await holds.CountAsync(x => x.QuotaHouseholdId == homeId, ct);
            var extra = count >= (home.MaxVehicles ?? settings.DefaultMaxVehiclesPerHousehold);
            group = extra ? "Extra" : "Resident";
            percent = extra ? settings.ExtraPricePercent : 100;
        }
        else
        {
            if (hash == null) error = "Cần xác minh CCCD để đăng ký vé khách ngoài";
            else if (await others.CountAsync(x => x.CustomerId == id || x.Customer!.IdentityCardHash == hash, ct)
                + await holds.CountAsync(x => (id != null && x.CustomerId == id) || x.IdentityCardHash == hash ||
                    x.Customer!.IdentityCardHash == hash, ct) >= settings.ExternalMaxTickets)
                error = "Đã đạt giới hạn vé tháng theo CCCD";
        }

        var slots = db.ParkingSlots.Where(x => x.VehicleTypeId == type && x.Status != SlotStatus.Maintenance);
        var capacity = await slots.CountAsync(ct);
        var used = await others.CountAsync(x => x.VehicleTypeId == type, ct)
            + await holds.CountAsync(x => x.VehicleTypeId == type, ct);
        var full = used >= Limit(capacity, vehicle.MonthlyPercent);
        if (home == null)
        {
            var accessible = await slots.CountAsync(x => x.Zone == null || x.Zone.Audience != ZoneAudience.ResidentOnly, ct);
            var external = await others.CountAsync(x => x.VehicleTypeId == type && x.Customer!.HouseholdId == null, ct)
                + await holds.CountAsync(x => x.VehicleTypeId == type && x.QuotaHouseholdId == null, ct);
            full |= external >= Math.Min(accessible, Limit(capacity, vehicle.ExternalPercent));
        }
        if (renewal == null && request?.Status != RegistrationStatus.Paid && request?.Status != RegistrationStatus.AwaitingPayment)
        {
            var submitted = request?.SubmittedAt ?? now;
            var ahead = await db.RegistrationRequests.CountAsync(x => x.RequestId != requestId && x.VehicleTypeId == type
                && x.QuotaHouseholdId != null && (x.Status == RegistrationStatus.Submitted || x.Status == RegistrationStatus.UnderReview)
                && x.Type != RegistrationType.ChangePlate && !live.Any(t => t.TicketId == x.ExistingTicketId)
                && (homeId == null || (group == "Extra" && x.PriceGroup == "Resident") ||
                    (x.PriceGroup == group && (x.SubmittedAt < submitted || (x.SubmittedAt == submitted && x.RequestId < requestId)))), ct);
            full |= used + ahead >= Limit(capacity, vehicle.MonthlyPercent);
        }
        if (full && home == null) error ??= "Hết suất vé tháng cho khách ngoài";
        return new(group, percent, homeId, error, full && home != null);
    }
}

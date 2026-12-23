using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SmartPS.Data;
using SmartPS.Models.Parking;
using SmartPS.Services.Pricing;
using SmartPS.Web.Application.Abstractions;
using SmartPS.Web.Application.Common.Display;
using SmartPS.Web.Application.Common.Results;
using SmartPS.Web.Application.Features.Auth.Customer;
using SmartPS.Web.Application.Features.Portal;

namespace SmartPS.Web.Application.Features.Public;

public sealed record PublicPrice(
    int VehicleTypeId,
    string VehicleTypeName,
    decimal Block4hPrice,
    decimal DailyPrice,
    decimal Monthly1Price,
    decimal Monthly3Price,
    decimal Monthly6Price,
    int GracePeriodMinutes,
    decimal OvernightSurcharge);

public sealed record ZoneAvailability(string ZoneName, ZoneAudience Audience, string? VehicleTypeName, int Available, int Total);

/// <param name="TicketCode">Mã vé lượt in trên vé (vd VL-261121-0098).</param>
/// <param name="PlateLast4">4 ký tự cuối của biển số – yếu tố thứ hai để người khác không tra được vé của bạn.</param>
public sealed record LookupSessionQuery(string TicketCode, string PlateLast4, string? CaptchaToken);

/// <summary>Kết quả tra cứu công khai: không có biển số đầy đủ hay thông tin cá nhân (SEC-82).</summary>
public sealed record SessionLookupResult(
    string VehicleTypeName,
    DateTime CheckInTime,
    DateTime? CheckOutTime,
    SessionStatus Status,
    bool IsMonthlyPass,
    decimal Fee,
    bool IsEstimate);

/// <param name="TicketCode">Mã vé tháng (vd VT-2026-0001).</param>
/// <param name="PlateLast4">4 ký tự cuối biển số đăng ký vé.</param>
public sealed record LookupMonthlyTicketQuery(string TicketCode, string PlateLast4, string? CaptchaToken);

/// <summary>Kết quả tra cứu vé tháng công khai: chỉ loại xe, thời hạn và trạng thái (SEC-82).</summary>
public sealed record MonthlyTicketLookupResult(
    string VehicleTypeName, DateTime StartDate, DateTime EndDate, MonthlyTicketStatus Status, int DaysRemaining);

public sealed class LookupMonthlyTicketValidator : AbstractValidator<LookupMonthlyTicketQuery>
{
    public LookupMonthlyTicketValidator()
    {
        RuleFor(x => x.TicketCode).NotEmpty().MaximumLength(30);
        RuleFor(x => x.PlateLast4).NotEmpty().Length(4).Matches("^[A-Za-z0-9]{4}$");
    }
}

public sealed class LookupSessionValidator : AbstractValidator<LookupSessionQuery>
{
    public LookupSessionValidator()
    {
        RuleFor(x => x.TicketCode).NotEmpty().MaximumLength(30);
        RuleFor(x => x.PlateLast4).NotEmpty().Length(4).Matches("^[A-Za-z0-9]{4}$");
    }
}

/// <summary>Trang công khai: bảng giá, chỗ trống theo khu, tra cứu lượt gửi bằng mã vé + 4 ký tự cuối biển số.</summary>
public sealed class PublicQueries(
    IDbContextFactory<SmartPsDbContext> dbFactory,
    IParkingFeeEstimator feeEstimator,
    ICaptchaVerifier captcha,
    IRequestContext request,
    TimeProvider clock)
{
    public async Task<bool> AllowPayAtCounterAsync(CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return (await Registrations.RegistrationRules.SettingsAsync(db, ct)).AllowPayAtCounter;
    }

    public async Task<IReadOnlyList<PublicPrice>> GetPricingAsync(CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.PricingRules.AsNoTracking()
            .OrderBy(r => r.VehicleTypeId)
            .Select(r => new PublicPrice(
                r.VehicleTypeId, r.VehicleType!.TypeName, r.Block4hPrice, r.DailyPrice, r.Monthly1Price, r.Monthly3Price,
                r.Monthly6Price, r.GracePeriodMinutes, r.OvernightSurcharge))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<ZoneAvailability>> GetAvailabilityAsync(CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.ParkingZones.AsNoTracking()
            .OrderBy(z => z.ZoneCode)
            .Select(z => new ZoneAvailability(
                z.ZoneName,
                z.Audience,
                z.VehicleType != null ? z.VehicleType.TypeName : null,
                z.Slots.Count(s => s.Status == SlotStatus.Available),
                z.Slots.Count(s => s.Status != SlotStatus.Maintenance)))
            .ToListAsync(ct);
    }

    public async Task<Result<SessionLookupResult>> LookupSessionAsync(LookupSessionQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!await captcha.VerifyAsync(query.CaptchaToken, request.ClientIp, ct))
        {
            return Error.Validation(CustomerAuthErrors.CaptchaFailed, "The anti-bot check failed. Please try again.");
        }

        var notFound = Error.NotFound("Lookup.NotFound", "No parking session matches this ticket.");
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var code = query.TicketCode.Trim().ToUpperInvariant();
        var session = await db.ParkingSessions.AsNoTracking()
            .Include(s => s.VehicleType)
            .Where(s => s.TicketCode == code)
            .OrderByDescending(s => s.CheckInTime)
            .FirstOrDefaultAsync(ct);

        // Sai mã vé hay sai biển số đều trả cùng một câu (không lộ mã vé có tồn tại)
        var plateKey = LinkCustomerProfileHandler.PlateKey(session?.LicensePlate ?? string.Empty);
        if (session is null || plateKey.Length < 4
            || !plateKey.EndsWith(query.PlateLast4.ToUpperInvariant(), StringComparison.Ordinal))
        {
            return notFound;
        }

        var (fee, isEstimate) = (session.TotalFee, false);
        if (session.Status == SessionStatus.Active)
        {
            var contexts = await feeEstimator.ResolveContextsAsync([session], ct);
            if (contexts.TryGetValue(session.SessionId, out var context))
            {
                (fee, isEstimate) = (feeEstimator.Estimate(session, context, clock.GetUtcNow().UtcDateTime), true);
            }
        }

        return new SessionLookupResult(
            session.VehicleType?.TypeName ?? string.Empty,
            session.CheckInTime,
            session.CheckOutTime,
            session.Status,
            session.IsMonthlyPass,
            fee,
            isEstimate);
    }

    /// <summary>Tra cứu vé tháng bằng mã vé + 4 ký tự cuối biển số; sai mã hay sai biển số đều trả cùng một lỗi.</summary>
    public async Task<Result<MonthlyTicketLookupResult>> LookupMonthlyTicketAsync(LookupMonthlyTicketQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (!await captcha.VerifyAsync(query.CaptchaToken, request.ClientIp, ct))
        {
            return Error.Validation(CustomerAuthErrors.CaptchaFailed, "The anti-bot check failed. Please try again.");
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var code = query.TicketCode.Trim().ToUpperInvariant();
        var ticket = await db.MonthlyTickets.AsNoTracking()
            .Where(t => t.TicketCode == code)
            .Select(t => new { t.RegisteredLicensePlate, VehicleTypeName = t.VehicleType!.TypeName, t.StartDate, t.EndDate, t.Status })
            .FirstOrDefaultAsync(ct);

        var plateKey = LinkCustomerProfileHandler.PlateKey(ticket?.RegisteredLicensePlate ?? string.Empty);
        if (ticket is null || plateKey.Length < 4
            || !plateKey.EndsWith(query.PlateLast4.ToUpperInvariant(), StringComparison.Ordinal))
        {
            return Error.NotFound("Lookup.TicketNotFound", "No monthly ticket matches this code.");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var status = TicketState.Effective(ticket.Status, ticket.EndDate, now);
        var daysRemaining = status == MonthlyTicketStatus.Active ? Math.Max(0, (int)Math.Ceiling((ticket.EndDate - now).TotalDays)) : 0;
        return new MonthlyTicketLookupResult(ticket.VehicleTypeName, ticket.StartDate, ticket.EndDate, status, daysRemaining);
    }
}

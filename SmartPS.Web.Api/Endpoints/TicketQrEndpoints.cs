using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using SmartPS.Data;
using SmartPS.Models.Parking;
using SmartPS.Models.Portal;
using SmartPS.Services.Customers;
using SmartPS.Services.Payment;
using SmartPS.Web.Api.Http;
using SmartPS.Web.Application.Abstractions;
using SmartPS.Web.Application.Common.Results;

namespace SmartPS.Web.Api.Endpoints;

internal static class TicketQrEndpoints
{
    public sealed record TicketQrRequest(int DurationMonths, int CustomerId, int? VehicleId, int? TicketId);
    public sealed record TicketQr(decimal Amount, string Reference, string AccountNumber, string AccountName,
        string BankBin, string QrCodeDataUri, bool Demo);

    public static async Task<Results<Ok<TicketQr>, ProblemHttpResult>> QuoteAsync(
        TicketQrRequest body, IDbContextFactory<SmartPsDbContext> factory, ITicketsService tickets,
        IQrCodeRenderer qr, IConfiguration config, IWebHostEnvironment env, CancellationToken ct)
    {
        if (!await tickets.HasActiveShiftAsync(ct))
            return Error.Validation("Shift.Required", "Open your shift first.").ToProblem();
        if (body.DurationMonths is < 1 or > 24 || body.VehicleId.HasValue == body.TicketId.HasValue)
            return Invalid();

        await using var db = await factory.CreateDbContextAsync(ct);
        int? type;
        if (body.VehicleId is int id)
        {
            var now = DateTime.UtcNow;
            type = await db.Vehicles.Where(v => v.VehicleId == id && v.IsActive && v.OwnerCustomerId == body.CustomerId
                && !db.BlacklistedVehicles.Any(b => b.IsActive && b.LicensePlate == v.LicensePlate)
                && !db.MonthlyTickets.Any(t => t.VehicleId == id && t.EndDate > now
                    && (t.Status == MonthlyTicketStatus.Active || t.Status == MonthlyTicketStatus.Suspended)))
                .Select(v => (int?)v.VehicleTypeId).SingleOrDefaultAsync(ct);
        }
        else
        {
            type = await db.MonthlyTickets.Where(t => t.TicketId == body.TicketId && t.CustomerId == body.CustomerId
                && t.Status != MonthlyTicketStatus.Cancelled).Select(t => (int?)t.VehicleTypeId).SingleOrDefaultAsync(ct);
        }

        if (type is null) return Invalid();
        var policy = await tickets.QuotePolicyAsync(type.Value, body.CustomerId, body.TicketId, ct);
        if (policy.Wait || policy.Error != null) return Error.Validation("Ticket.Quota", policy.Error ?? "Hết suất").ToProblem();
        var fee = await tickets.CalculateTicketFeeAsync(type.Value, body.DurationMonths, ct);
        if (fee.HasValue) fee = policy.Price(fee.Value);
        return Render(fee, qr, config, env);
    }

    public static async Task<Results<Ok<TicketQr>, ProblemHttpResult>> RegistrationAsync(
        string requestCode, IDbContextFactory<SmartPsDbContext> factory, ITicketsService tickets,
        IQrCodeRenderer qr, IConfiguration config, IWebHostEnvironment env, CancellationToken ct)
    {
        if (!await tickets.HasActiveShiftAsync(ct))
            return Error.Validation("Shift.Required", "Open your shift first.").ToProblem();
        await using var db = await factory.CreateDbContextAsync(ct);
        var now = DateTime.UtcNow;
        var fee = await db.RegistrationRequests.Where(r => r.RequestCode == requestCode
            && r.Status == RegistrationStatus.AwaitingPayment && r.ExpiresAt > now)
            .Select(r => (decimal?)r.QuotedAmount).SingleOrDefaultAsync(ct);
        return Render(fee, qr, config, env);
    }

    private static ProblemHttpResult Invalid() =>
        Error.Validation("TicketQr.Invalid", "Check the vehicle, ticket and price before collecting payment.").ToProblem();

    private static Results<Ok<TicketQr>, ProblemHttpResult> Render(decimal? fee, IQrCodeRenderer qr,
        IConfiguration config, IWebHostEnvironment env)
    {
        if (fee is not decimal amount || amount <= 0 || amount != decimal.Truncate(amount)) return Invalid();
        var bank = config["Payments:VietQr:BankBin"]?.Trim();
        var number = config["Payments:VietQr:AccountNumber"]?.Trim();
        var name = config["Payments:VietQr:AccountName"]?.Trim();
        var demo = env.IsDevelopment() && bank == null && number == null && name == null;
        if (demo)
        {
            bank = VietQrGenerator.DefaultBankBin;
            number = VietQrGenerator.DefaultAccountNumber;
            name = VietQrGenerator.DefaultAccountName;
        }
        if (bank is not { Length: 6 } || !bank.All(char.IsAsciiDigit)
            || number is not { Length: >= 1 and <= 19 } || !number.All(char.IsAsciiDigit)
            || string.IsNullOrWhiteSpace(name))
            return Error.Validation("TicketQr.Unconfigured", "Configure the VietQR receiving account.").ToProblem();

        var reference = "VT" + Guid.NewGuid().ToString("N")[..12].ToUpperInvariant();
        var payload = VietQrGenerator.CreatePayload(bank, number, amount, reference, accountName: name);
        return TypedResults.Ok(new TicketQr(amount, reference, number, name, bank, qr.ToSvgDataUri(payload), demo));
    }
}

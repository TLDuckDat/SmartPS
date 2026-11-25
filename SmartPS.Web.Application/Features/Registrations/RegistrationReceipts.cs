using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SmartPS.Constants;
using SmartPS.Data;
using SmartPS.Models.Parking;
using SmartPS.Models.Payment;
using SmartPS.Models.Portal;
using SmartPS.Services.Authorization;
using SmartPS.Services.Common;
using SmartPS.Web.Application.Abstractions;
using SmartPS.Web.Application.Common.Results;
using SmartPS.Web.Application.Features.Auth.Customer;

namespace SmartPS.Web.Application.Features.Registrations;

public sealed record ReceiptFile(string FileName, byte[] Content);

/// <summary>Biên nhận PDF cho đơn đã thu tiền (PLAN 4.10): khách tải đơn của mình, nhân viên cần Registration.View.</summary>
public sealed class RegistrationReceipts(
    IDbContextFactory<SmartPsDbContext> dbFactory, IAuthorizationGuard guard, IReceiptRenderer renderer)
{
    private static readonly Dictionary<string, Dictionary<RegistrationType, string>> s_types = new()
    {
        ["vi"] = new() { [RegistrationType.NewCustomer] = "Đăng ký vé tháng (khách mới)", [RegistrationType.NewTicket] = "Đăng ký vé tháng", [RegistrationType.Renew] = "Gia hạn vé tháng", [RegistrationType.ChangePlate] = "Đổi biển số" },
        ["en"] = new() { [RegistrationType.NewCustomer] = "Monthly pass (new customer)", [RegistrationType.NewTicket] = "Monthly pass", [RegistrationType.Renew] = "Monthly pass renewal", [RegistrationType.ChangePlate] = "Plate change" },
        ["ja"] = new() { [RegistrationType.NewCustomer] = "月極券（新規）", [RegistrationType.NewTicket] = "月極券", [RegistrationType.Renew] = "月極券の更新", [RegistrationType.ChangePlate] = "ナンバー変更" },
    };

    private static readonly Dictionary<string, Dictionary<PaymentMethod, string>> s_methods = new()
    {
        ["vi"] = new() { [PaymentMethod.Cash] = "Tiền mặt tại quầy", [PaymentMethod.VietQR] = "Chuyển khoản VietQR", [PaymentMethod.Card] = "Thẻ", [PaymentMethod.Free] = "Miễn phí" },
        ["en"] = new() { [PaymentMethod.Cash] = "Cash at the counter", [PaymentMethod.VietQR] = "VietQR transfer", [PaymentMethod.Card] = "Card", [PaymentMethod.Free] = "Free" },
        ["ja"] = new() { [PaymentMethod.Cash] = "窓口で現金", [PaymentMethod.VietQR] = "VietQR振込", [PaymentMethod.Card] = "カード", [PaymentMethod.Free] = "無料" },
    };

    public async Task<Result<ReceiptFile>> ForCustomerAsync(int accountId, string requestCode, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var language = await db.CustomerAccounts.Where(a => a.CustomerAccountId == accountId).Select(a => a.PreferredLanguage).FirstOrDefaultAsync(ct);
        return await BuildAsync(db, r => r.CustomerAccountId == accountId && r.RequestCode == requestCode, language, ct);
    }

    public async Task<Result<ReceiptFile>> ForStaffAsync(string requestCode, string? language, CancellationToken ct)
    {
        await guard.DemandAsync(Permissions.RegistrationView, "RegistrationRequest", requestCode, ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await BuildAsync(db, r => r.RequestCode == requestCode, language, ct);
    }

    private async Task<Result<ReceiptFile>> BuildAsync(
        SmartPsDbContext db, System.Linq.Expressions.Expression<Func<RegistrationRequest, bool>> filter, string? language, CancellationToken ct)
    {
        var lang = CustomerEmails.Normalize(language);
        var row = await db.RegistrationRequests.AsNoTracking().Where(filter)
            .Where(r => r.Status == RegistrationStatus.Completed)
            .Select(r => new
            {
                r.RequestCode,
                r.Type,
                r.LicensePlate,
                VehicleTypeName = r.VehicleType!.TypeName,
                r.DurationMonths,
                CustomerName = r.Customer != null ? r.Customer.FullName : r.ApplicantFullName,
                Ticket = db.MonthlyTickets.Where(t => t.TicketId == r.ResultTicketId).Select(t => new { t.TicketCode, t.EndDate }).FirstOrDefault(),
                Payment = db.TicketPayments.Where(p => p.RequestId == r.RequestId && p.Status == PaymentStatus.Paid && p.PaidAt != null)
                    .Select(p => new { p.OrderCode, p.Amount, p.Method, p.PaidAt, Collector = p.ConfirmedByUser != null ? p.ConfirmedByUser.FullName : null })
                    .FirstOrDefault(),
            })
            .FirstOrDefaultAsync(ct);

        // Không có thanh toán (vd đổi biển số miễn phí) thì không có biên nhận
        if (row?.Payment is null || row.Ticket is null)
        {
            return Error.NotFound("Receipt.NotFound", "There is no receipt for this application.");
        }

        var receipt = new RegistrationReceipt(
            row.Payment.OrderCode.ToString(CultureInfo.InvariantCulture),
            row.RequestCode,
            row.Ticket.TicketCode,
            row.CustomerName ?? string.Empty,
            row.LicensePlate,
            row.VehicleTypeName,
            s_types[lang][row.Type],
            row.DurationMonths,
            row.Type == RegistrationType.ChangePlate ? null : VietnamTime.FromUtc(row.Ticket.EndDate),
            row.Payment.Amount,
            s_methods[lang][row.Payment.Method],
            VietnamTime.FromUtc(row.Payment.PaidAt!.Value),
            row.Payment.Collector);
        return new ReceiptFile($"bien-nhan-{row.RequestCode}.pdf", renderer.Render(receipt, lang));
    }
}

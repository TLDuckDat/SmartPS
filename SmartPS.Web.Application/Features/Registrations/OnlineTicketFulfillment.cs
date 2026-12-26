using SmartPS.Services.Customers;
using Microsoft.EntityFrameworkCore;
using SmartPS.Data;
using SmartPS.Models.Parking;
using SmartPS.Models.Portal;
using SmartPS.Services.Common;
using SmartPS.Services.Security;

namespace SmartPS.Web.Application.Features.Registrations;

/// <summary>
/// Hoàn tất đơn đã thanh toán (DATA-MODEL §3, Paid → Completed): tạo khách/xe nếu cần rồi cấp mới, gia hạn hoặc đổi biển số
/// vé tháng và ghi lịch sử vé. Phải gọi <b>bên trong</b> giao dịch có khoá nhật ký (<c>BeginAuditedTransactionAsync</c>) để mã
/// VT- không trùng với desktop; không tự kiểm quyền – nơi gọi đã kiểm (xác nhận thu tiền cần Registration.Review).
/// </summary>
public static class OnlineTicketFulfillment
{
    /// <returns>Vé kết quả, hoặc mã lỗi khi điều kiện đã thay đổi kể từ lúc duyệt (vd biển số vừa bị đưa vào danh sách đen).</returns>
    public static async Task<(MonthlyTicket? Ticket, string? Error)> FulfilAsync(
        SmartPsDbContext db, RegistrationRequest request, int? staffUserId, PaymentMethod paymentMethod, DateTime now, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(request);

        if (request.Type != RegistrationType.ChangePlate && request.PriceGroup != null)
        {
            var policy = await MonthlyQuota.EvaluateAsync(db, request.VehicleTypeId, request.CustomerId, request.ExistingTicketId, now, ct, request);
            if (policy.Error != null || policy.Wait || policy.Household != request.QuotaHouseholdId) return (null, "Registration.Quota");
        }
        var blocking = (await RegistrationRules.RunChecksAsync(db, request, now, ct))
            .FirstOrDefault(c => c.Level == RegistrationCheckLevel.Blocking);
        if (blocking is not null)
        {
            return (null, RegistrationErrors.ChecksFailed);
        }

        if (request.Type == RegistrationType.Renew)
        {
            return (await RenewAsync(db, request, staffUserId, paymentMethod, now, ct), null);
        }

        var customerId = request.CustomerId ?? await EnsureCustomerAsync(db, request, now, ct);
        var vehicle = await EnsureVehicleAsync(db, request, customerId, now, ct);

        return request.Type == RegistrationType.ChangePlate
            ? (await ChangePlateAsync(db, request, vehicle, staffUserId, paymentMethod, now, ct), null)
            : (await IssueAsync(db, request, customerId, vehicle, staffUserId, paymentMethod, now, ct), null);
    }

    private static async Task<int> EnsureCustomerAsync(SmartPsDbContext db, RegistrationRequest request, DateTime now, CancellationToken ct)
    {
        var account = await db.CustomerAccounts.FirstAsync(a => a.CustomerAccountId == request.CustomerAccountId, ct);
        var existing = await RegistrationRules.ExistingCustomerByIdentityAsync(db, request, ct);
        int customerId;
        if (existing is { } id)
        {
            customerId = id;
        }
        else
        {
            var household = request.ApartmentCode is { } code
                ? await db.Households.FirstOrDefaultAsync(h => h.ApartmentCode == code && h.IsActive, ct)
                : null;
            var customer = new Customer
            {
                FullName = request.ApplicantFullName ?? account.DisplayName,
                PhoneNumber = request.ApplicantPhone ?? account.ContactPhone,
                Email = account.Email,
                Type = household is null ? CustomerType.External : CustomerType.Resident,
                HouseholdId = household?.HouseholdId,
                Notes = $"Tạo từ đơn online {request.RequestCode}",
                CreatedAt = now,
            };
            if (request.IdentityCardEncrypted is { } encrypted && request.IdentityCardHash is { } hash && request.IdentityCardLast4 is { } last4)
            {
                customer.SetIdentityCard(new ProtectedIdentityCard(encrypted, hash, last4));
            }

            db.Customers.Add(customer);
            await db.SaveChangesAsync(ct);
            customerId = customer.CustomerId;
        }

        // Liên kết tài khoản web với hồ sơ vừa tạo/tìm thấy (mỗi hồ sơ chỉ một tài khoản)
        if (account.CustomerId is null && !await db.CustomerAccounts.AnyAsync(a => a.CustomerId == customerId, ct))
        {
            account.CustomerId = customerId;
            account.UpdatedAt = now;
        }

        request.CustomerId = customerId;
        return customerId;
    }

    private static async Task<Vehicle> EnsureVehicleAsync(
        SmartPsDbContext db, RegistrationRequest request, int customerId, DateTime now, CancellationToken ct)
    {
        var vehicle = await RegistrationRules.FindVehicleAsync(db, request.LicensePlate, ct);
        if (vehicle is not null)
        {
            return vehicle;
        }

        vehicle = new Vehicle
        {
            LicensePlate = request.LicensePlate,
            VehicleTypeId = request.VehicleTypeId,
            OwnerCustomerId = customerId,
            CreatedAt = now,
        };
        db.Vehicles.Add(vehicle);
        await db.SaveChangesAsync(ct);
        request.VehicleId = vehicle.VehicleId;
        return vehicle;
    }

    private static async Task<MonthlyTicket> IssueAsync(
        SmartPsDbContext db, RegistrationRequest request, int customerId, Vehicle vehicle, int? staffUserId, PaymentMethod paymentMethod,
        DateTime now, CancellationToken ct)
    {
        var ticket = new MonthlyTicket
        {
            CustomerId = customerId,
            VehicleId = vehicle.VehicleId,
            RegisteredLicensePlate = vehicle.LicensePlate,
            VehicleTypeId = vehicle.VehicleTypeId,
            DurationMonths = request.DurationMonths,
            PriceGroup = request.PriceGroup, AppliedPercent = request.AppliedPercent,
            MonthlyPrice = request.QuotedAmount,
            StartDate = now,
            EndDate = now.AddMonths(request.DurationMonths),
            TicketCode = await DocumentCodes.NextAsync(
                db.MonthlyTickets.Select(t => t.TicketCode),
                DocumentCodes.YearlyPrefix(DocumentCodes.MonthlyTicket, now), 4, ct),
            Status = MonthlyTicketStatus.Active,
            Source = TicketSource.Online,
            RegistrationRequestId = request.RequestId,
            CreatedAt = now,
        };
        db.MonthlyTickets.Add(ticket);
        await db.SaveChangesAsync(ct);

        db.MonthlyTicketHistories.Add(History(ticket, TicketHistoryAction.Issue, request, staffUserId, paymentMethod, now, h =>
        {
            h.NewVehicleId = vehicle.VehicleId;
            h.NewLicensePlate = vehicle.LicensePlate;
            h.NewEndDate = ticket.EndDate;
            h.AddedMonths = request.DurationMonths;
        }));
        await db.SaveChangesAsync(ct);
        return ticket;
    }

    private static async Task<MonthlyTicket> RenewAsync(
        SmartPsDbContext db, RegistrationRequest request, int? staffUserId, PaymentMethod paymentMethod, DateTime now, CancellationToken ct)
    {
        var ticket = await db.MonthlyTickets.FirstAsync(t => t.TicketId == request.ExistingTicketId, ct);
        var oldEnd = ticket.EndDate;
        ticket.EndDate = (ticket.EndDate < now ? now : ticket.EndDate).AddMonths(request.DurationMonths);
        // Chỉ vé Active/Expired được gia hạn (ADR-014) – kiểm tra ở RunChecksAsync; vé hết hạn hoạt động lại
        ticket.Status = MonthlyTicketStatus.Active;
        ticket.DurationMonths += request.DurationMonths;
        ticket.PriceGroup = request.PriceGroup;
        ticket.AppliedPercent = request.AppliedPercent;
        ticket.MonthlyPrice += request.QuotedAmount;

        db.MonthlyTicketHistories.Add(History(ticket, TicketHistoryAction.Renew, request, staffUserId, paymentMethod, now, h =>
        {
            h.OldEndDate = oldEnd;
            h.NewEndDate = ticket.EndDate;
            h.AddedMonths = request.DurationMonths;
        }));
        await db.SaveChangesAsync(ct);
        return ticket;
    }

    private static async Task<MonthlyTicket> ChangePlateAsync(
        SmartPsDbContext db, RegistrationRequest request, Vehicle vehicle, int? staffUserId, PaymentMethod paymentMethod,
        DateTime now, CancellationToken ct)
    {
        var ticket = await db.MonthlyTickets.FirstAsync(t => t.TicketId == request.ExistingTicketId, ct);
        var history = History(ticket, TicketHistoryAction.ChangePlate, request, staffUserId, paymentMethod, now, h =>
        {
            h.OldVehicleId = ticket.VehicleId;
            h.OldLicensePlate = ticket.RegisteredLicensePlate;
            h.NewVehicleId = vehicle.VehicleId;
            h.NewLicensePlate = vehicle.LicensePlate;
        });
        ticket.VehicleId = vehicle.VehicleId;
        ticket.RegisteredLicensePlate = vehicle.LicensePlate;
        db.MonthlyTicketHistories.Add(history);
        await db.SaveChangesAsync(ct);
        return ticket;
    }

    private static MonthlyTicketHistory History(
        MonthlyTicket ticket, TicketHistoryAction action, RegistrationRequest request, int? staffUserId, PaymentMethod paymentMethod,
        DateTime now, Action<MonthlyTicketHistory> fill)
    {
        var history = new MonthlyTicketHistory
        {
            TicketId = ticket.TicketId,
            Action = action,
            Amount = request.QuotedAmount,
            PaymentMethod = request.QuotedAmount > 0 ? paymentMethod : PaymentMethod.Free,
            Reason = $"Đơn online {request.RequestCode}",
            PerformedByUserId = staffUserId,
            PerformedByCustomerAccountId = request.CustomerAccountId,
            CreatedAt = now,
        };
        fill(history);
        return history;
    }
}

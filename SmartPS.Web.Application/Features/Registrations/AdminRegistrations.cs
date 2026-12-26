using SmartPS.Services.Customers;
using System.Data;
using System.Security.Cryptography;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SmartPS.Constants;
using SmartPS.Data;
using SmartPS.Models.Parking;
using SmartPS.Models.Payment;
using SmartPS.Models.Portal;
using SmartPS.Services.Audit;
using SmartPS.Services.Authorization;
using SmartPS.Services.Shifts;
using SmartPS.Web.Application.Abstractions;
using SmartPS.Web.Application.Common.Paging;
using SmartPS.Web.Application.Common.Results;
using SmartPS.Web.Application.Common.Security;
using SmartPS.Web.Application.Features.Auth.Customer;
using SmartPS.Web.Application.Features.Portal;

namespace SmartPS.Web.Application.Features.Registrations;

public sealed record SearchRegistrationsQuery(RegistrationStatus? Status, string? Search, int? Page, int? PageSize);

public sealed record AdminRegistrationItem(
    string RequestCode, RegistrationType Type, RegistrationStatus Status, string ApplicantName, string LicensePlate,
    string VehicleTypeName, decimal QuotedAmount, PaymentPreference PaymentPreference, DateTime SubmittedAt, DateTime? ExpiresAt, bool IsWaitlisted = false, int AppliedPercent = 100);

public sealed record AdminRegistrationDetail(
    RegistrationDetail Request,
    string ApplicantName,
    string ApplicantPhone,
    string AccountEmail,
    string? IdentityCardMasked,
    string? ApartmentCode,
    int? CustomerId,
    string? CustomerName,
    IReadOnlyList<RegistrationCheck> Checks,
    string RowVersion);

public enum ReviewDecision
{
    Approve,
    Reject,
    RequestInfo,
}

/// <param name="RowVersion">Phiên bản đơn lúc nhân viên mở (base64) – người khác đã xử lý trước thì trả 409.</param>
public sealed record ReviewRegistrationCommand(string RequestCode, ReviewDecision Decision, string? ReasonCode, string? Note, string RowVersion);

/// <param name="Method">Hình thức thu tại quầy: tiền mặt (mặc định) hoặc chuyển khoản/QR tại quầy.</param>
public sealed record ConfirmCounterPaymentCommand(string RequestCode, string RowVersion, PaymentMethod? Method = null);

public sealed record RegistrationActionResult(RegistrationStatus Status, string? TicketCode);

public sealed class ReviewRegistrationValidator : AbstractValidator<ReviewRegistrationCommand>
{
    public static readonly IReadOnlyList<string> RejectReasons =
        ["Blacklisted", "InvalidInformation", "PlateConflict", "QuotaExceeded", "Duplicate", "Other"];

    public ReviewRegistrationValidator()
    {
        RuleFor(x => x.RequestCode).NotEmpty().MaximumLength(20);
        RuleFor(x => x.Decision).IsInEnum();
        RuleFor(x => x.Note).MaximumLength(500);
        RuleFor(x => x.RowVersion).NotEmpty().MaximumLength(64);
        RuleFor(x => x.ReasonCode).NotEmpty().Must(r => RejectReasons.Contains(r!)).When(x => x.Decision == ReviewDecision.Reject);
        RuleFor(x => x.Note).NotEmpty().When(x => x.Decision == ReviewDecision.RequestInfo);
    }
}

public sealed class ConfirmCounterPaymentValidator : AbstractValidator<ConfirmCounterPaymentCommand>
{
    public ConfirmCounterPaymentValidator()
    {
        RuleFor(x => x.RequestCode).NotEmpty().MaximumLength(20);
        RuleFor(x => x.RowVersion).NotEmpty().MaximumLength(64);
        RuleFor(x => x.Method).Must(m => m is null or PaymentMethod.Cash or PaymentMethod.VietQR);
    }
}

/// <summary>
/// Khu duyệt đơn (PLAN 4.5, 4.8). Đọc cần <c>Registration.View</c>, thao tác cần <c>Registration.Review</c> – kiểm qua
/// <see cref="IAuthorizationGuard"/> trước khi mở giao dịch có audit (AGENTS §6).
/// </summary>
public sealed class AdminRegistrations(
    IDbContextFactory<SmartPsDbContext> dbFactory,
    IAuthorizationGuard guard,
    ICurrentUserContext currentUser,
    IAuditService audit,
    IEmailSender email,
    TimeProvider clock)
{
    private static readonly RegistrationStatus[] Pending = [RegistrationStatus.Submitted, RegistrationStatus.UnderReview];

    public async Task<PagedResult<AdminRegistrationItem>> SearchAsync(SearchRegistrationsQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        await guard.DemandAsync(Permissions.RegistrationView, "RegistrationRequest", cancellationToken: ct);
        var page = new PageRequest(query.Page, query.PageSize);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var source = db.RegistrationRequests.AsNoTracking();
        if (query.Status is { } status)
        {
            source = source.Where(r => r.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            // Collation của DB không phân biệt hoa thường nên Contains đã so khớp không phân biệt chữ hoa/thường
            var term = query.Search.Trim();
            source = source.Where(r => r.RequestCode.Contains(term) || r.LicensePlate.Contains(term)
                || (r.Customer != null && r.Customer.FullName.Contains(term))
                || (r.ApplicantFullName != null && r.ApplicantFullName.Contains(term)));
        }

        return await source
            .OrderBy(r => Pending.Contains(r.Status) ? 0 : 1).ThenBy(r => r.PriceGroup == "Resident" ? 0 : r.PriceGroup == "Extra" ? 1 : 2).ThenBy(r => r.SubmittedAt).ThenBy(r => r.RequestId)
            .Select(r => new AdminRegistrationItem(
                r.RequestCode, r.Type, r.Status,
                r.Customer != null ? r.Customer.FullName : r.ApplicantFullName ?? r.CustomerAccount!.DisplayName,
                r.LicensePlate, r.VehicleType!.TypeName, r.QuotedAmount, r.PaymentPreference, r.SubmittedAt, r.ExpiresAt, r.IsWaitlisted && r.Status == RegistrationStatus.Submitted, r.AppliedPercent))
            .ToPagedResultAsync(page, ct);
    }

    /// <summary>Số đơn chờ duyệt – cho huy hiệu trên menu quản trị.</summary>
    public async Task<int> CountPendingAsync(CancellationToken ct)
    {
        await guard.DemandAsync(Permissions.RegistrationView, "RegistrationRequest", cancellationToken: ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.RegistrationRequests.CountAsync(r => Pending.Contains(r.Status), ct);
    }

    public async Task<Result<AdminRegistrationDetail>> GetAsync(string requestCode, CancellationToken ct)
    {
        await guard.DemandAsync(Permissions.RegistrationView, "RegistrationRequest", requestCode, ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var request = await db.RegistrationRequests.AsNoTracking()
            .Include(r => r.CustomerAccount).Include(r => r.Customer)
            .FirstOrDefaultAsync(r => r.RequestCode == requestCode, ct);
        if (request is null)
        {
            return RegistrationErrors.NotFoundError();
        }

        var detail = await RegistrationQueries.Details(db.RegistrationRequests.AsNoTracking().Where(r => r.RequestId == request.RequestId), db)
            .FirstAsync(ct);
        var checks = request.IsOpen && request.Status != RegistrationStatus.Paid
            ? await RegistrationRules.RunChecksAsync(db, request, clock.GetUtcNow().UtcDateTime, ct)
            : [];
        return new AdminRegistrationDetail(
            detail,
            request.Customer?.FullName ?? request.ApplicantFullName ?? request.CustomerAccount!.DisplayName,
            request.ApplicantPhone ?? request.Customer?.PhoneNumber ?? request.CustomerAccount!.ContactPhone,
            request.CustomerAccount!.Email,
            request.IdentityCardLast4 is { } last4 ? "********" + last4 : null,
            request.ApartmentCode,
            request.CustomerId,
            request.Customer?.FullName,
            checks,
            Convert.ToBase64String(request.RowVersion));
    }

    public async Task<Result<RegistrationActionResult>> ReviewAsync(ReviewRegistrationCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        await guard.DemandAsync(Permissions.RegistrationReview, "RegistrationRequest", command.RequestCode, ct);
        var userId = currentUser.User!.UserId;
        var now = clock.GetUtcNow().UtcDateTime;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var request = await LoadForUpdateAsync(db, command.RequestCode, command.RowVersion, ct);
        if (request is null)
        {
            return RegistrationErrors.NotFoundError();
        }

        var settings = await RegistrationRules.SettingsAsync(db, ct);
        var hold = TimeSpan.FromHours(settings.PaymentHoldHours);
        string? ticketCode = null;
        string? emailStatus;

        try
        {
            await using var tx = await audit.BeginAuditedTransactionAsync(db, IsolationLevel.Serializable, ct);
            switch (command.Decision)
            {
                case ReviewDecision.Approve:
                    if (request.Type != RegistrationType.ChangePlate)
                    {
                        var policy = await MonthlyQuota.EvaluateAsync(db, request.VehicleTypeId, request.CustomerId, request.ExistingTicketId, now, ct, request);
                        if (policy.Error != null || policy.Wait)
                            return Error.Validation("Registration.Quota", policy.Error ?? "Đang chờ suất ưu tiên");
                        if (request.PriceGroup != null && request.PriceGroup != policy.Group)
                            return Error.Validation("Registration.PriceChanged", "Nhóm giá đã thay đổi. Chọn yêu cầu bổ sung để khách nộp lại và cập nhật giá.");
                        request.IsWaitlisted = false;
                        request.QuotaHouseholdId = policy.Household;
                    }
                    if (request.QuotedAmount == 0 && await ShiftAccounting.FindActiveShiftAsync(db, userId, ct) is null)
                        return Error.Validation("Shift.Required", "Open your shift first.");

                    if ((await RegistrationRules.RunChecksAsync(db, request, now, ct)).Any(c => c.Level == RegistrationCheckLevel.Blocking))
                    {
                        return RegistrationErrors.Validation(RegistrationErrors.ChecksFailed, "Automatic checks block this application.");
                    }

                    if (request.Approve(userId, now, hold, Clean(command.Note)) is not null)
                    {
                        return RegistrationErrors.Transition();
                    }

                    await audit.AppendAsync(db, RegistrationAudit.Entry(AuditActions.RegistrationApproved, request, null), ct);
                    emailStatus = "Approved";
                    if (request.QuotedAmount == 0)
                    {
                        // Đổi biển số không thu phí: hoàn tất ngay sau khi duyệt
                        var (ticket, error) = await CompleteAsync(db, request, userId, PaymentMethod.Free, now, ct);
                        if (error is not null)
                        {
                            return RegistrationErrors.Validation(error, "The ticket could not be issued.");
                        }

                        ticketCode = ticket!.TicketCode;
                        emailStatus = "Completed";
                    }
                    else
                    {
                        PortalNotifications.AddRegistration(db, request, NotificationType.RegistrationApproved, now);
                    }

                    break;
                case ReviewDecision.Reject:
                    if (request.Reject(userId, now, command.ReasonCode!, Clean(command.Note)) is not null)
                    {
                        return RegistrationErrors.Transition();
                    }

                    PortalNotifications.AddRegistration(db, request, NotificationType.RegistrationRejected, now);
                    await audit.AppendAsync(db, RegistrationAudit.Entry(AuditActions.RegistrationRejected, request, null,
                        new { command.ReasonCode }), ct);
                    emailStatus = "Rejected";
                    break;
                default:
                    if (request.RequestMoreInfo(userId, now, command.Note!.Trim()) is not null)
                    {
                        return RegistrationErrors.Transition();
                    }

                    PortalNotifications.AddRegistration(db, request, NotificationType.RegistrationNeedsInfo, now);
                    await audit.AppendAsync(db, RegistrationAudit.Entry(AuditActions.RegistrationInfoRequested, request, null), ct);
                    emailStatus = "NeedsInfo";
                    break;
            }

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Error.Conflict(RegistrationErrors.Conflict, "Someone else has just updated this application. Reload and try again.");
        }

        await NotifyByEmailAsync(request, emailStatus, ct);
        return new RegistrationActionResult(request.Status, ticketCode);
    }

    /// <summary>
    /// Thu tiền tại quầy (Q9, PLAN 4.8): ghi thanh toán tiền mặt, chuyển đơn Paid rồi cấp/gia hạn vé – tất cả trong một
    /// giao dịch có audit, nên không thể thu tiền mà không cấp vé (hoặc cấp vé hai lần).
    /// </summary>
    public async Task<Result<RegistrationActionResult>> ConfirmCounterPaymentAsync(ConfirmCounterPaymentCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        await guard.DemandAsync(Permissions.RegistrationReview, "RegistrationRequest", command.RequestCode, ct);
        var userId = currentUser.User!.UserId;
        var now = clock.GetUtcNow().UtcDateTime;
        var method = command.Method ?? PaymentMethod.Cash;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var request = await LoadForUpdateAsync(db, command.RequestCode, command.RowVersion, ct);
        if (request is null)
        {
            return RegistrationErrors.NotFoundError();
        }

        MonthlyTicket? ticket;
        try
        {
            await using var tx = await audit.BeginAuditedTransactionAsync(db, IsolationLevel.Serializable, ct);
            var shift = await ShiftAccounting.FindActiveShiftAsync(db, userId, ct);
            if (shift is null)
                return Error.Validation("Shift.Required", "Open your shift first.");

            if (request.MarkPaid(now) is not null)
            {
                return RegistrationErrors.Transition();
            }

            db.TicketPayments.Add(new TicketPayment
            {
                RequestId = request.RequestId,
                OrderCode = NewOrderCode(),
                Amount = request.QuotedAmount,
                Status = PaymentStatus.Paid,
                Method = method,
                ConfirmedByUserId = userId,
                ShiftId = shift.ShiftId,
                CreatedAt = now,
                PaidAt = now,
                UpdatedAt = now,
            });
            await db.SaveChangesAsync(ct);
            await audit.AppendAsync(db, RegistrationAudit.Entry(AuditActions.RegistrationPaid, request, null,
                new { Method = method.ToString(), request.QuotedAmount, shift.ShiftId }), ct);

            string? error;
            (ticket, error) = await CompleteAsync(db, request, userId, method, now, ct);
            if (error is not null)
            {
                return RegistrationErrors.Validation(error, "The ticket could not be issued.");
            }

            // Fulfilment saves the new history in this same DbContext and transaction.
            var history = db.MonthlyTicketHistories.Local.Single(h =>
                h.TicketId == ticket!.TicketId && h.PerformedByUserId == userId && h.CreatedAt == now);
            await ShiftAccounting.AddMonthlyTicketFeeAsync(db, shift, history, ticket!.TicketCode, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Error.Conflict(RegistrationErrors.Conflict, "Someone else has just updated this application. Reload and try again.");
        }

        await NotifyByEmailAsync(request, "Completed", ct);
        return new RegistrationActionResult(request.Status, ticket!.TicketCode);
    }

    private async Task<(MonthlyTicket? Ticket, string? Error)> CompleteAsync(
        SmartPsDbContext db, RegistrationRequest request, int userId, PaymentMethod method, DateTime now, CancellationToken ct)
    {
        if (request.Status == RegistrationStatus.AwaitingPayment && request.MarkPaid(now) is not null)
        {
            return (null, RegistrationErrors.InvalidTransition);
        }

        return await RegistrationCompletion.CompleteAsync(db, audit, request, userId, method, null, now, ct);
    }

    private static async Task<RegistrationRequest?> LoadForUpdateAsync(
        SmartPsDbContext db, string requestCode, string rowVersion, CancellationToken ct)
    {
        var request = await db.RegistrationRequests.Include(r => r.CustomerAccount)
            .FirstOrDefaultAsync(r => r.RequestCode == requestCode, ct);
        if (request is not null)
        {
            // Lưu sẽ ném DbUpdateConcurrencyException nếu đơn đã đổi kể từ lúc nhân viên mở (SEC – duyệt đồng thời)
            db.Entry(request).Property(r => r.RowVersion).OriginalValue = DecodeRowVersion(rowVersion);
        }

        return request;
    }

    private static byte[] DecodeRowVersion(string value)
    {
        Span<byte> buffer = stackalloc byte[8];
        return Convert.TryFromBase64String(value, buffer, out var written) && written == 8 ? buffer.ToArray() : new byte[8];
    }

    /// <summary>Mã đơn hàng 15 chữ số ngẫu nhiên an toàn (SEC-55), tiền tố 9 để khác mã thanh toán lượt gửi.</summary>
    private static long NewOrderCode() => 900_000_000_000_000 + RandomNumberGenerator.GetInt32(0, int.MaxValue) * 10_000L
        + RandomNumberGenerator.GetInt32(0, 10_000);

    private async Task NotifyByEmailAsync(RegistrationRequest request, string status, CancellationToken ct)
    {
        if (request.CustomerAccount is { NotifyByEmail: true } account)
        {
            await email.SendAsync(CustomerEmails.RegistrationUpdate(account.Email, request.RequestCode, status, account.PreferredLanguage), ct);
        }
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

using SmartPS.Constants;
using SmartPS.Data;
using SmartPS.Models.Parking;
using SmartPS.Models.Portal;
using SmartPS.Services.Audit;
using SmartPS.Web.Application.Features.Portal;

namespace SmartPS.Web.Application.Features.Registrations;

/// <summary>
/// Paid → Completed (DATA-MODEL §3): cấp/gia hạn/đổi biển số rồi đóng đơn, thông báo cho khách và ghi nhật ký.
/// Dùng chung cho thu tiền tại quầy, webhook PayOS và job đối soát; phải gọi bên trong audited transaction.
/// </summary>
internal static class RegistrationCompletion
{
    public static async Task<(MonthlyTicket? Ticket, string? Error)> CompleteAsync(
        SmartPsDbContext db, IAuditService audit, RegistrationRequest request, int? staffUserId, PaymentMethod method,
        AuditActor? actor, DateTime now, CancellationToken ct)
    {
        var (ticket, error) = await OnlineTicketFulfillment.FulfilAsync(db, request, staffUserId, method, now, ct);
        if (error is not null)
        {
            return (null, error);
        }

        request.Complete(ticket!.TicketId, now);
        PortalNotifications.AddRegistration(db, request, NotificationType.RegistrationCompleted, now);
        await audit.AppendAsync(db, RegistrationAudit.Entry(AuditActions.RegistrationCompleted, request, actor,
            new { ticket.TicketCode }), ct);
        return (ticket, null);
    }
}

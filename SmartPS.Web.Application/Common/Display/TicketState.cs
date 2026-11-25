using SmartPS.Models.Parking;

namespace SmartPS.Web.Application.Common.Display;

/// <summary>
/// Trạng thái hiển thị của vé tháng: vé "Active" đã quá ngày hết hạn được coi là "Expired"
/// (cùng quy tắc với <c>MonthlyTicket.StatusDisplay</c> của desktop).
/// </summary>
public static class TicketState
{
    public static MonthlyTicketStatus Effective(MonthlyTicketStatus status, DateTime endDateUtc, DateTime nowUtc)
        => status == MonthlyTicketStatus.Active && endDateUtc < nowUtc ? MonthlyTicketStatus.Expired : status;
}

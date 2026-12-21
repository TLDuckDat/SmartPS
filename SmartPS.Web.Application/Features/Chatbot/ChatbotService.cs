using System.Globalization;
using System.Text;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SmartPS.Data;
using SmartPS.Models.Parking;
using SmartPS.Services.Common;
using SmartPS.Web.Application.Features.Admin.Tickets;
using SmartPS.Web.Application.Features.Portal;
using SmartPS.Web.Application.Features.Public;
using SmartPS.Web.Application.Features.Registrations;

namespace SmartPS.Web.Application.Features.Chatbot;

/// <summary>Nút đi tắt: chỉ điều hướng tới trang có sẵn của cổng, bot không tự thực hiện thao tác.</summary>
public sealed record ChatAction(string Label, string Url);

/// <param name="Intent">Tên câu hỏi/ý định đã trả lời (để giao diện xử lý riêng, vd Careers lấy nội dung từ trang Tuyển dụng).</param>
/// <param name="NeedsLogin">Câu hỏi cần đăng nhập nhưng khách chưa đăng nhập.</param>
public sealed record ChatReply(string Intent, string Text, IReadOnlyList<ChatAction> Actions, bool NeedsLogin);

/// <summary>Khách chỉ chọn câu hỏi có sẵn trong menu; bot không nhận chữ tự gõ.</summary>
public sealed record AskChatbotQuery(string QuestionId);

public sealed class AskChatbotValidator : AbstractValidator<AskChatbotQuery>
{
    public AskChatbotValidator()
    {
        RuleFor(x => x.QuestionId).NotEmpty().MaximumLength(40).Must(id => ChatbotMenu.Find(id) is not null);
    }
}

/// <summary>
/// Chatbot theo kịch bản, khách chọn câu hỏi trong <see cref="ChatbotMenu"/>. Mỗi câu hỏi đọc dữ liệu có sẵn rồi trả câu mẫu.
/// Số tiền, hạn vé, chỗ trống luôn lấy từ cơ sở dữ liệu. Dữ liệu cá nhân chỉ đọc theo <c>accountId</c> của phiên (SEC-21),
/// không nhận từ nội dung chat; khách chưa đăng nhập chỉ được hỏi thông tin chung.
/// </summary>
public sealed class ChatbotService(
    IDbContextFactory<SmartPsDbContext> dbFactory, PublicQueries publicQueries, PortalQueries portalQueries,
    ChatbotContent content, TimeProvider clock)
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    public async Task<ChatReply> AskAsync(int? accountId, AskChatbotQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        var question = ChatbotMenu.Find(query.QuestionId) ?? throw new ArgumentException("Unknown question id.", nameof(query));
        var intent = question.Intent;

        ChatReply Reply(string text, params ChatAction[] actions) => new(intent.ToString(), text, actions, false);

        switch (intent)
        {
            case ChatIntent.Pricing:
                return Reply(await PricingTextAsync(ct), new ChatAction("Xem bảng giá", "/#pricing-heading"));
            case ChatIntent.Availability:
                return Reply(await AvailabilityTextAsync(ct));
            case ChatIntent.Contact:
                return Reply(ContactText());
            case ChatIntent.CounterVisit:
                return Reply(VisitText());
            case ChatIntent.LostCardInLot:
                return Reply(string.IsNullOrWhiteSpace(content.LostCardInLotGuide) ? NoInfo() : content.LostCardInLotGuide.Trim());
            case ChatIntent.ApprovalTime:
                return Reply(string.IsNullOrWhiteSpace(content.ApprovalTimeGuide) ? NoInfo() : content.ApprovalTimeGuide.Trim(),
                    new ChatAction("Xem đơn của tôi", "/portal/registrations"));
            case ChatIntent.OtpNotReceived:
                return Reply(OtpText());
            case ChatIntent.ProxyVisit:
                return Reply(string.IsNullOrWhiteSpace(content.ProxyGuide) ? NoInfo() : content.ProxyGuide.Trim());
            case ChatIntent.LostDayCard:
                return Reply(LostCardText("thẻ ngày", content.LostDayCardFee, string.Empty));
            case ChatIntent.LostMonthlyCard:
                return Reply(LostCardText("thẻ tháng", content.LostMonthlyCardFee, content.LostMonthlyCardNote));
            case ChatIntent.RegisterTicket:
                return Reply(
                    "Các bước đăng ký vé tháng online: 1) Tạo tài khoản bằng email và xác minh mã OTP. 2) Liên kết hồ sơ bằng CCCD hoặc biển số đã đăng ký tại quầy. "
                    + "3) Gửi đơn kèm ảnh giấy đăng ký xe. 4) Chờ ban quản lý duyệt. 5) Thanh toán trong 24 giờ sau khi đơn được duyệt.",
                    new ChatAction("Đăng ký xe", "/portal/registrations/new"));
            case ChatIntent.MyTicketExpiry or ChatIntent.MyQuota or ChatIntent.MyYesterdaySessions:
                if (accountId is not { } id)
                {
                    return new ChatReply(intent.ToString(), "Bạn cần đăng nhập để mình xem dữ liệu của bạn.",
                        [new ChatAction("Đăng nhập", "/login")], true);
                }

                return await PersonalAsync(intent, id, ct);
            default:
                return Reply(NoInfo());
        }
    }

    private string ContactText()
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(content.WorkingHours))
        {
            sb.Append("Ban quản lý làm việc ").Append(content.WorkingHours.Trim()).Append(". ");
        }

        if (!string.IsNullOrWhiteSpace(content.ManagementPhone))
        {
            sb.Append("Số điện thoại: ").Append(content.ManagementPhone.Trim()).Append('.');
        }

        return sb.Length == 0 ? NoInfo() : sb.ToString().Trim();
    }

    private string LostCardText(string cardName, decimal fee, string note)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(content.LostCardGuide))
        {
            sb.Append(content.LostCardGuide.Trim()).Append(' ');
        }

        if (fee > 0)
        {
            sb.Append("Phí làm lại ").Append(cardName).Append(": ").Append(Money(fee)).Append(". ");
        }

        if (!string.IsNullOrWhiteSpace(note))
        {
            sb.Append(note.Trim()).Append(' ');
        }

        sb.Append("Chi tiết vui lòng liên hệ trực tiếp quầy.");
        return sb.ToString();
    }

    private string OtpText()
    {
        var ways = new List<string>();
        if (!string.IsNullOrWhiteSpace(content.ManagementPhone))
        {
            ways.Add($"gọi trực tiếp số điện thoại {content.ManagementPhone.Trim()}");
        }

        if (!string.IsNullOrWhiteSpace(content.ManagementEmail))
        {
            ways.Add($"liên hệ qua email {content.ManagementEmail.Trim()}");
        }

        ways.Add("đến quầy quản lý bãi xe");
        return "Nếu không nhận được mã OTP, bạn có thể " + string.Join(", hoặc ", ways) + ".";
    }

    private string VisitText()
    {
        var hours = content.WorkingHours.Trim();
        if (hours.Length == 0)
        {
            return NoInfo();
        }

        var always = string.Equals(hours, "24/7", StringComparison.OrdinalIgnoreCase);
        return (always ? "Ban quản lý làm việc 24/7 nên bạn có thể đến quầy bất cứ lúc nào. " : $"Ban quản lý làm việc {hours}. ")
            + (string.IsNullOrWhiteSpace(content.ManagementPhone) ? string.Empty : $"Số điện thoại: {content.ManagementPhone.Trim()}.");
    }

    private string NoInfo()
    {
        var phone = string.IsNullOrWhiteSpace(content.ManagementPhone) ? string.Empty : $" ({content.ManagementPhone.Trim()})";
        return $"Vui lòng liên hệ quầy quản lý bãi xe{phone} để được hỗ trợ.";
    }

    private async Task<string> PricingTextAsync(CancellationToken ct)
    {
        var prices = await publicQueries.GetPricingAsync(ct);
        if (prices.Count == 0)
        {
            return NoInfo();
        }

        var sb = new StringBuilder("Bảng giá hiện hành:");
        foreach (var p in prices)
        {
            sb.Append("\n• ").Append(p.VehicleTypeName).Append(": mỗi 4 giờ ").Append(Money(p.Block4hPrice))
                .Append(", theo ngày ").Append(Money(p.DailyPrice))
                .Append(", vé tháng 1/3/6 tháng ").Append(Money(p.Monthly1Price)).Append(" / ").Append(Money(p.Monthly3Price))
                .Append(" / ").Append(Money(p.Monthly6Price))
                .Append(", miễn phí ").Append(p.GracePeriodMinutes.ToString(Vi)).Append(" phút đầu");
            if (p.OvernightSurcharge > 0)
            {
                sb.Append(", phụ phí qua đêm ").Append(Money(p.OvernightSurcharge));
            }

            sb.Append('.');
        }

        return sb.ToString();
    }

    private async Task<string> AvailabilityTextAsync(CancellationToken ct)
    {
        var zones = await publicQueries.GetAvailabilityAsync(ct);
        if (zones.Count == 0)
        {
            return NoInfo();
        }

        var sb = new StringBuilder("Chỗ trống hiện tại:");
        foreach (var z in zones)
        {
            sb.Append("\n• ").Append(z.ZoneName);
            if (z.VehicleTypeName is not null)
            {
                sb.Append(" (").Append(z.VehicleTypeName).Append(')');
            }

            sb.Append(": còn ").Append(z.Available.ToString(Vi)).Append('/').Append(z.Total.ToString(Vi)).Append(" chỗ");
        }

        return sb.ToString();
    }

    private async Task<ChatReply> PersonalAsync(ChatIntent intent, int accountId, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var customerId = await db.CustomerAccounts.Where(a => a.CustomerAccountId == accountId)
            .Select(a => a.CustomerId).FirstOrDefaultAsync(ct);
        if (customerId is null)
        {
            return new ChatReply(intent.ToString(),
                "Tài khoản của bạn chưa liên kết hồ sơ khách hàng nên mình chưa có dữ liệu để trả lời. Hãy liên kết hồ sơ bằng CCCD hoặc biển số đã đăng ký tại quầy.",
                [new ChatAction("Liên kết hồ sơ", "/portal/account")], false);
        }

        return intent switch
        {
            ChatIntent.MyTicketExpiry => await TicketsAsync(accountId, ct),
            ChatIntent.MyQuota => await QuotaAsync(db, customerId.Value, ct),
            _ => await YesterdayAsync(db, customerId.Value, ct),
        };
    }

    private async Task<ChatReply> TicketsAsync(int accountId, CancellationToken ct)
    {
        var tickets = await portalQueries.GetTicketsAsync(accountId, ct);
        var name = nameof(ChatIntent.MyTicketExpiry);
        if (tickets.Count == 0)
        {
            return new ChatReply(name, "Bạn chưa có vé tháng nào.", [new ChatAction("Đăng ký xe", "/portal/registrations/new")], false);
        }

        var today = VietnamTime.FromUtc(clock.GetUtcNow().UtcDateTime).Date;
        var sb = new StringBuilder();
        var actions = new List<ChatAction>();
        foreach (var t in tickets.Take(5))
        {
            var end = VietnamTime.FromUtc(t.EndDate).Date;
            sb.Append("• Vé ").Append(t.TicketCode).Append(" (").Append(t.LicensePlate).Append("): ");
            switch (t.Status)
            {
                case MonthlyTicketStatus.Active:
                    var left = (end - today).Days;
                    sb.Append("hết hạn ngày ").Append(end.ToString("dd/MM/yyyy", Vi))
                        .Append(left >= 0 ? $" (còn {left} ngày)." : ".");
                    actions.Add(new ChatAction($"Gia hạn vé {t.TicketCode}", $"/portal/registrations/new?type=Renew&ticket={t.TicketCode}"));
                    break;
                case MonthlyTicketStatus.Expired:
                    sb.Append("đã hết hạn ngày ").Append(end.ToString("dd/MM/yyyy", Vi)).Append('.');
                    actions.Add(new ChatAction($"Gia hạn vé {t.TicketCode}", $"/portal/registrations/new?type=Renew&ticket={t.TicketCode}"));
                    break;
                default:
                    sb.Append("thẻ đã khoá. ").Append(NoInfo());
                    break;
            }

            sb.Append('\n');
        }

        var days = RegistrationMaintenance.ReminderDays.OrderByDescending(d => d).ToList();
        sb.Append("Hệ thống tự nhắc trong mục Thông báo (và email nếu bạn bật) trước hạn ")
            .Append(string.Join(", ", days.Where(d => d > 0).Select(d => $"{d} ngày")));
        if (days.Contains(0))
        {
            sb.Append(" và vào ngày hết hạn");
        }

        sb.Append('.');
        actions.Add(new ChatAction("Xem thông báo", "/portal/notifications"));
        return new ChatReply(name, sb.ToString(), actions, false);
    }

    private static async Task<ChatReply> QuotaAsync(SmartPsDbContext db, int customerId, CancellationToken ct)
    {
        var name = nameof(ChatIntent.MyQuota);
        var household = await db.Customers.Where(c => c.CustomerId == customerId && c.HouseholdId != null)
            .Select(c => new { c.HouseholdId, c.Household!.ApartmentCode, c.Household.MaxVehicles }).FirstOrDefaultAsync(ct);
        if (household is null)
        {
            return new ChatReply(name, "Hồ sơ của bạn chưa gắn với hộ nào nên không có hạn mức xe theo hộ.", [], false);
        }

        var max = household.MaxVehicles
            ?? await db.ParkingSettings.Select(s => (int?)s.DefaultMaxVehiclesPerHousehold).FirstOrDefaultAsync(ct);
        if (max is null)
        {
            return new ChatReply(name, "Chưa có thông tin hạn mức xe của hộ.", [], false);
        }

        var count = await db.Vehicles.CountAsync(v => v.IsActive && db.Customers.Any(c => c.CustomerId == v.OwnerCustomerId && c.HouseholdId == household.HouseholdId), ct);
        var left = Math.Max(max.Value - count, 0);
        return new ChatReply(name,
            $"Hộ {household.ApartmentCode} đang đăng ký {count}/{max} xe, còn {left} xe trong hạn mức.",
            [new ChatAction("Xem xe của tôi", "/portal/vehicles")], false);
    }

    private async Task<ChatReply> YesterdayAsync(SmartPsDbContext db, int customerId, CancellationToken ct)
    {
        var name = nameof(ChatIntent.MyYesterdaySessions);
        var yesterday = DateOnly.FromDateTime(VietnamTime.FromUtc(clock.GetUtcNow().UtcDateTime)).AddDays(-1);
        var from = VietnamTime.DateStartUtc(yesterday);
        var to = VietnamTime.DateStartUtc(yesterday.AddDays(1));

        var sessions = await db.ParkingSessions.AsNoTracking()
            .Where(s => s.CustomerId == customerId
                && ((s.CheckInTime >= from && s.CheckInTime < to) || (s.CheckOutTime >= from && s.CheckOutTime < to)))
            .OrderBy(s => s.CheckInTime).Take(10)
            .Select(s => new { s.LicensePlate, s.CheckInTime, s.CheckOutTime }).ToListAsync(ct);

        var actions = new[] { new ChatAction("Tra cứu lượt gửi", "/portal/sessions") };
        if (sessions.Count == 0)
        {
            return new ChatReply(name, $"Không có lượt vào/ra nào của bạn trong ngày {yesterday:dd/MM/yyyy}.", actions, false);
        }

        var sb = new StringBuilder($"Lượt gửi ngày {yesterday.ToString("dd/MM/yyyy", Vi)}:");
        foreach (var s in sessions)
        {
            sb.Append("\n• ").Append(s.LicensePlate).Append(": vào ").Append(Hour(s.CheckInTime, from, to));
            sb.Append(s.CheckOutTime is { } o ? ", ra " + Hour(o, from, to) : ", chưa ra");
        }

        return new ChatReply(name, sb.ToString(), actions, false);
    }

    /// <summary>Giờ:phút theo giờ Việt Nam; nếu rơi ngoài "hôm qua" thì kèm ngày.</summary>
    private static string Hour(DateTime utc, DateTime from, DateTime to)
    {
        var local = VietnamTime.FromUtc(utc);
        return utc >= from && utc < to ? local.ToString("HH:mm", Vi) : local.ToString("HH:mm dd/MM", Vi);
    }

    private static string Money(decimal value) => value.ToString("N0", Vi) + "đ";
}

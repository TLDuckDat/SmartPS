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

/// <param name="Intent">Tên câu hỏi/ý định đã trả lời.</param>
/// <param name="NeedsLogin">Câu hỏi cần đăng nhập nhưng khách chưa đăng nhập.</param>
public sealed record ChatReply(string Intent, string Text, IReadOnlyList<ChatAction> Actions, bool NeedsLogin);

/// <summary>Khách chỉ chọn câu hỏi có sẵn trong menu; bot không nhận chữ tự gõ. <c>Lang</c>: vi/en/ja (rỗng = vi).</summary>
public sealed record AskChatbotQuery(string QuestionId, string? Lang = null);

public sealed class AskChatbotValidator : AbstractValidator<AskChatbotQuery>
{
    public AskChatbotValidator()
    {
        RuleFor(x => x.QuestionId).NotEmpty().MaximumLength(40).Must(id => ChatbotMenu.Find(id) is not null);
        RuleFor(x => x.Lang).Must(ChatLanguages.IsSupported);
    }
}

/// <summary>
/// Chatbot theo kịch bản, khách chọn câu hỏi trong <see cref="ChatbotMenu"/> và nhận câu trả lời theo ngôn ngữ giao diện (vi/en/ja).
/// Số tiền, hạn vé, chỗ trống luôn lấy từ cơ sở dữ liệu. Dữ liệu cá nhân chỉ đọc theo <c>accountId</c> của phiên (SEC-21),
/// không nhận từ nội dung chat; khách chưa đăng nhập chỉ được hỏi thông tin chung.
/// </summary>
public sealed class ChatbotService(
    IDbContextFactory<SmartPsDbContext> dbFactory, PublicQueries publicQueries, PortalQueries portalQueries,
    ChatbotContent baseContent, TimeProvider clock)
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    /// <summary>Ngôn ngữ và nội dung cấu hình của một lượt hỏi.</summary>
    private readonly record struct Ctx(ChatLang Lang, ChatbotContent Content)
    {
        public string T(string vi, string en, string ja) => Lang.Pick(vi, en, ja);
    }

    public async Task<ChatReply> AskAsync(int? accountId, AskChatbotQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        var question = ChatbotMenu.Find(query.QuestionId) ?? throw new ArgumentException("Unknown question id.", nameof(query));
        var lang = ChatLanguages.Parse(query.Lang);
        var x = new Ctx(lang, baseContent.For(lang));
        var c = x.Content;
        var intent = question.Intent;

        ChatReply Reply(string text, params ChatAction[] actions) => new(intent.ToString(), text, actions, false);

        switch (intent)
        {
            case ChatIntent.Pricing:
                return Reply(await PricingTextAsync(x, ct),
                    new ChatAction(x.T("Xem bảng giá", "View price list", "料金表を見る"), "/#pricing-heading"));
            case ChatIntent.Availability:
                return Reply(await AvailabilityTextAsync(x, ct));
            case ChatIntent.Contact:
                return Reply(ContactText(x));
            case ChatIntent.CounterVisit:
                return Reply(VisitText(x));
            case ChatIntent.LostCardInLot:
                return Reply(string.IsNullOrWhiteSpace(c.LostCardInLotGuide) ? NoInfo(x) : c.LostCardInLotGuide.Trim());
            case ChatIntent.ApprovalTime:
                return Reply(string.IsNullOrWhiteSpace(c.ApprovalTimeGuide) ? NoInfo(x) : c.ApprovalTimeGuide.Trim(),
                    new ChatAction(x.T("Xem đơn của tôi", "View my applications", "自分の申請を見る"), "/portal/registrations"));
            case ChatIntent.OtpNotReceived:
                return Reply(OtpText(x));
            case ChatIntent.ProxyVisit:
                return Reply(string.IsNullOrWhiteSpace(c.ProxyGuide) ? NoInfo(x) : c.ProxyGuide.Trim());
            case ChatIntent.LostDayCard:
                return Reply(LostCardText(x, x.T("thẻ ngày", "day card", "日額カード"), c.LostDayCardFee, string.Empty));
            case ChatIntent.LostMonthlyCard:
                return Reply(LostCardText(x, x.T("thẻ tháng", "monthly card", "月極カード"), c.LostMonthlyCardFee, c.LostMonthlyCardNote));
            case ChatIntent.RegisterTicket:
                return Reply(
                    x.T(
                        "Các bước đăng ký vé tháng online: 1) Tạo tài khoản bằng email và xác minh mã OTP. 2) Liên kết hồ sơ bằng CCCD hoặc biển số đã đăng ký tại quầy. "
                        + "3) Gửi đơn kèm ảnh giấy đăng ký xe. 4) Chờ ban quản lý duyệt. 5) Thanh toán trong 24 giờ sau khi đơn được duyệt.",
                        "Steps to register a monthly pass online: 1) Create an account with your email and verify the OTP code. 2) Link your profile with your ID number or a plate registered at the counter. "
                        + "3) Submit the application with a photo of the vehicle registration. 4) Wait for management to approve it. 5) Pay within 24 hours after approval.",
                        "月極券のオンライン登録手順：1) メールでアカウントを作成し、OTPコードを認証します。2) 身分証番号、または窓口で登録済みのナンバーでプロフィールを紐付けます。"
                        + "3) 車両登録証の写真を添えて申請します。4) 管理室の承認を待ちます。5) 承認後24時間以内に支払います。"),
                    new ChatAction(x.T("Đăng ký xe", "Register a vehicle", "車両を登録する"), "/portal/registrations/new"));
            case ChatIntent.MyTicketExpiry or ChatIntent.MyQuota or ChatIntent.MyYesterdaySessions:
                if (accountId is not { } id)
                {
                    return new ChatReply(intent.ToString(),
                        x.T("Bạn cần đăng nhập để mình xem dữ liệu của bạn.", "Please sign in so I can look up your data.", "ご自身のデータを確認するにはログインが必要です。"),
                        [new ChatAction(x.T("Đăng nhập", "Sign in", "ログイン"), "/login")], true);
                }

                return await PersonalAsync(x, intent, id, ct);
            default:
                return Reply(NoInfo(x));
        }
    }

    private static string ContactText(Ctx x)
    {
        var c = x.Content;
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(c.WorkingHours))
        {
            sb.Append(x.T("Ban quản lý làm việc ", "Management works ", "管理室の営業時間：")).Append(c.WorkingHours.Trim()).Append(x.T(". ", ". ", "。"));
        }

        if (!string.IsNullOrWhiteSpace(c.ManagementPhone))
        {
            sb.Append(x.T("Số điện thoại: ", "Phone: ", "電話番号：")).Append(c.ManagementPhone.Trim()).Append('.');
        }

        return sb.Length == 0 ? NoInfo(x) : sb.ToString().Trim();
    }

    private static string LostCardText(Ctx x, string cardName, decimal fee, string note)
    {
        var c = x.Content;
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(c.LostCardGuide))
        {
            sb.Append(c.LostCardGuide.Trim()).Append(x.T(" ", " ", string.Empty));
        }

        if (fee > 0)
        {
            sb.Append(x.T("Phí làm lại ", "Reissue fee for ", "再発行手数料（")).Append(cardName)
                .Append(x.T(": ", ": ", "）：")).Append(Money(fee)).Append(x.T(". ", ". ", "。"));
        }

        if (!string.IsNullOrWhiteSpace(note))
        {
            sb.Append(note.Trim()).Append(x.T(" ", " ", string.Empty));
        }

        sb.Append(x.T("Chi tiết vui lòng liên hệ trực tiếp quầy.", "For details, please contact the counter directly.", "詳細は窓口に直接お問い合わせください。"));
        return sb.ToString();
    }

    private static string OtpText(Ctx x)
    {
        var c = x.Content;
        var ways = new List<string>();
        if (!string.IsNullOrWhiteSpace(c.ManagementPhone))
        {
            ways.Add(x.T($"gọi trực tiếp số điện thoại {c.ManagementPhone.Trim()}", $"call {c.ManagementPhone.Trim()} directly", $"{c.ManagementPhone.Trim()} に直接電話する"));
        }

        if (!string.IsNullOrWhiteSpace(c.ManagementEmail))
        {
            ways.Add(x.T($"liên hệ qua email {c.ManagementEmail.Trim()}", $"email {c.ManagementEmail.Trim()}", $"{c.ManagementEmail.Trim()} にメールする"));
        }

        ways.Add(x.T("đến quầy quản lý bãi xe", "visit the parking management counter", "駐車場の管理窓口に行く"));
        return x.T("Nếu không nhận được mã OTP, bạn có thể ", "If you do not receive the OTP code, you can ", "OTPコードが届かない場合は、")
            + string.Join(x.T(", hoặc ", ", or ", "、または"), ways)
            + x.T(".", ".", "ことができます。");
    }

    private static string VisitText(Ctx x)
    {
        var c = x.Content;
        var hours = c.WorkingHours.Trim();
        if (hours.Length == 0)
        {
            return NoInfo(x);
        }

        var always = string.Equals(hours, "24/7", StringComparison.OrdinalIgnoreCase);
        var phone = string.IsNullOrWhiteSpace(c.ManagementPhone) ? string.Empty : x.T($"Số điện thoại: {c.ManagementPhone.Trim()}.", $"Phone: {c.ManagementPhone.Trim()}.", $"電話番号：{c.ManagementPhone.Trim()}。");
        var open = always
            ? x.T("Ban quản lý làm việc 24/7 nên bạn có thể đến quầy bất cứ lúc nào. ", "Management is open 24/7, so you can visit the counter at any time. ", "管理室は24時間年中無休のため、いつでも窓口にお越しいただけます。")
            : x.T($"Ban quản lý làm việc {hours}. ", $"Management works {hours}. ", $"管理室の営業時間：{hours}。");
        return open + phone;
    }

    private static string NoInfo(Ctx x)
    {
        var phone = string.IsNullOrWhiteSpace(x.Content.ManagementPhone) ? string.Empty : $" ({x.Content.ManagementPhone.Trim()})";
        return x.T($"Vui lòng liên hệ quầy quản lý bãi xe{phone} để được hỗ trợ.",
            $"Please contact the parking management counter{phone} for help.",
            $"駐車場の管理窓口{phone}までお問い合わせください。");
    }

    private async Task<string> PricingTextAsync(Ctx x, CancellationToken ct)
    {
        var prices = await publicQueries.GetPricingAsync(ct);
        if (prices.Count == 0)
        {
            return NoInfo(x);
        }

        var sb = new StringBuilder(x.T("Bảng giá hiện hành:", "Current price list:", "現行の料金表："));
        foreach (var p in prices)
        {
            var name = x.Lang.CatalogName(p.VehicleTypeName);
            var grace = p.GracePeriodMinutes.ToString(Vi);
            sb.Append("\n• ").Append(name).Append(": ");
            sb.Append(x.T(
                $"mỗi 4 giờ {Money(p.Block4hPrice)}, theo ngày {Money(p.DailyPrice)}, vé tháng 1/3/6 tháng {Money(p.Monthly1Price)} / {Money(p.Monthly3Price)} / {Money(p.Monthly6Price)}, miễn phí {grace} phút đầu",
                $"{Money(p.Block4hPrice)} per 4 hours, {Money(p.DailyPrice)} per day, monthly pass 1/3/6 months {Money(p.Monthly1Price)} / {Money(p.Monthly3Price)} / {Money(p.Monthly6Price)}, first {grace} minutes free",
                $"4時間ごと {Money(p.Block4hPrice)}、1日 {Money(p.DailyPrice)}、月極券 1/3/6か月 {Money(p.Monthly1Price)} / {Money(p.Monthly3Price)} / {Money(p.Monthly6Price)}、最初の{grace}分無料"));
            if (p.OvernightSurcharge > 0)
            {
                sb.Append(x.T(", phụ phí qua đêm ", ", overnight surcharge ", "、夜間割増 ")).Append(Money(p.OvernightSurcharge));
            }

            sb.Append(x.T(".", ".", "。"));
        }

        return sb.ToString();
    }

    private async Task<string> AvailabilityTextAsync(Ctx x, CancellationToken ct)
    {
        var zones = await publicQueries.GetAvailabilityAsync(ct);
        if (zones.Count == 0)
        {
            return NoInfo(x);
        }

        var sb = new StringBuilder(x.T("Chỗ trống hiện tại:", "Free slots right now:", "現在の空き状況："));
        foreach (var z in zones)
        {
            sb.Append("\n• ").Append(x.Lang.CatalogName(z.ZoneName));
            if (z.VehicleTypeName is not null)
            {
                sb.Append(" (").Append(x.Lang.CatalogName(z.VehicleTypeName)).Append(')');
            }

            var free = z.Available.ToString(Vi);
            var total = z.Total.ToString(Vi);
            sb.Append(x.T($": còn {free}/{total} chỗ", $": {free}/{total} free", $"：空き {free}/{total}"));
        }

        return sb.ToString();
    }

    private async Task<ChatReply> PersonalAsync(Ctx x, ChatIntent intent, int accountId, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var customerId = await db.CustomerAccounts.Where(a => a.CustomerAccountId == accountId)
            .Select(a => a.CustomerId).FirstOrDefaultAsync(ct);
        if (customerId is null)
        {
            return new ChatReply(intent.ToString(),
                x.T("Tài khoản của bạn chưa liên kết hồ sơ khách hàng nên mình chưa có dữ liệu để trả lời. Hãy liên kết hồ sơ bằng CCCD hoặc biển số đã đăng ký tại quầy.",
                    "Your account is not linked to a customer profile yet, so I have no data to answer with. Link your profile with your ID number or a plate registered at the counter.",
                    "アカウントが顧客プロフィールに紐付いていないため、回答できるデータがありません。身分証番号、または窓口で登録済みのナンバーでプロフィールを紐付けてください。"),
                [new ChatAction(x.T("Liên kết hồ sơ", "Link my profile", "プロフィールを紐付ける"), "/portal/account")], false);
        }

        return intent switch
        {
            ChatIntent.MyTicketExpiry => await TicketsAsync(x, accountId, ct),
            ChatIntent.MyQuota => await QuotaAsync(x, db, customerId.Value, ct),
            _ => await YesterdayAsync(x, db, customerId.Value, ct),
        };
    }

    private async Task<ChatReply> TicketsAsync(Ctx x, int accountId, CancellationToken ct)
    {
        var tickets = await portalQueries.GetTicketsAsync(accountId, ct);
        var name = nameof(ChatIntent.MyTicketExpiry);
        if (tickets.Count == 0)
        {
            return new ChatReply(name, x.T("Bạn chưa có vé tháng nào.", "You do not have any monthly pass yet.", "月極券はまだありません。"),
                [new ChatAction(x.T("Đăng ký xe", "Register a vehicle", "車両を登録する"), "/portal/registrations/new")], false);
        }

        var today = VietnamTime.FromUtc(clock.GetUtcNow().UtcDateTime).Date;
        var sb = new StringBuilder();
        var actions = new List<ChatAction>();
        foreach (var t in tickets.Take(5))
        {
            var end = VietnamTime.FromUtc(t.EndDate).Date;
            var endText = end.ToString("dd/MM/yyyy", Vi);
            sb.Append(x.T("• Vé ", "• Pass ", "• 月極券 ")).Append(t.TicketCode).Append(" (").Append(t.LicensePlate).Append("): ");
            switch (t.Status)
            {
                case MonthlyTicketStatus.Active:
                    var left = (end - today).Days;
                    sb.Append(x.T($"hết hạn ngày {endText}", $"expires on {endText}", $"有効期限は{endText}"))
                        .Append(left >= 0 ? x.T($" (còn {left} ngày).", $" ({left} days left).", $"（残り{left}日）。") : ".");
                    actions.Add(new ChatAction(x.T($"Gia hạn vé {t.TicketCode}", $"Renew pass {t.TicketCode}", $"月極券 {t.TicketCode} を更新"), $"/portal/registrations/new?type=Renew&ticket={t.TicketCode}"));
                    break;
                case MonthlyTicketStatus.Expired:
                    sb.Append(x.T($"đã hết hạn ngày {endText}.", $"expired on {endText}.", $"{endText}に期限切れになりました。"));
                    actions.Add(new ChatAction(x.T($"Gia hạn vé {t.TicketCode}", $"Renew pass {t.TicketCode}", $"月極券 {t.TicketCode} を更新"), $"/portal/registrations/new?type=Renew&ticket={t.TicketCode}"));
                    break;
                default:
                    sb.Append(x.T("thẻ đã khoá. ", "the card is locked. ", "カードはロックされています。")).Append(NoInfo(x));
                    break;
            }

            sb.Append('\n');
        }

        var days = RegistrationMaintenance.ReminderDays.OrderByDescending(d => d).Where(d => d > 0).ToList();
        var daysText = string.Join(x.T(", ", ", ", "、"), days.Select(d => x.T($"{d} ngày", $"{d} days", $"{d}日")));
        var onDay = RegistrationMaintenance.ReminderDays.Contains(0);
        sb.Append(x.T(
            $"Hệ thống tự nhắc trong mục Thông báo (và email nếu bạn bật) trước hạn {daysText}{(onDay ? " và vào ngày hết hạn" : string.Empty)}.",
            $"The system reminds you in Notifications (and by email if enabled) {daysText} before expiry{(onDay ? " and on the expiry day" : string.Empty)}.",
            $"期限の{daysText}前{(onDay ? "と期限当日" : string.Empty)}に、お知らせ（有効にしていればメールも）で自動的にお知らせします。"));
        actions.Add(new ChatAction(x.T("Xem thông báo", "View notifications", "お知らせを見る"), "/portal/notifications"));
        return new ChatReply(name, sb.ToString(), actions, false);
    }

    private static async Task<ChatReply> QuotaAsync(Ctx x, SmartPsDbContext db, int customerId, CancellationToken ct)
    {
        var name = nameof(ChatIntent.MyQuota);
        var household = await db.Customers.Where(c => c.CustomerId == customerId && c.HouseholdId != null)
            .Select(c => new { c.HouseholdId, c.Household!.ApartmentCode, c.Household.MaxVehicles }).FirstOrDefaultAsync(ct);
        if (household is null)
        {
            return new ChatReply(name,
                x.T("Hồ sơ của bạn chưa gắn với hộ nào nên không có hạn mức xe theo hộ.",
                    "Your profile is not attached to a household, so there is no household vehicle limit.",
                    "プロフィールが世帯に紐付いていないため、世帯ごとの車両枠はありません。"), [], false);
        }

        var max = household.MaxVehicles
            ?? await db.ParkingSettings.Select(s => (int?)s.DefaultMaxVehiclesPerHousehold).FirstOrDefaultAsync(ct);
        if (max is null)
        {
            return new ChatReply(name, x.T("Chưa có thông tin hạn mức xe của hộ.", "There is no vehicle limit information for the household yet.", "世帯の車両枠の情報がまだありません。"), [], false);
        }

        var count = await db.Vehicles.CountAsync(v => v.IsActive && db.Customers.Any(c => c.CustomerId == v.OwnerCustomerId && c.HouseholdId == household.HouseholdId), ct);
        var left = Math.Max(max.Value - count, 0);
        var apt = household.ApartmentCode;
        return new ChatReply(name,
            x.T($"Hộ {apt} đang đăng ký {count}/{max} xe, còn {left} xe trong hạn mức.",
                $"Household {apt} has {count}/{max} vehicles registered, {left} more within the limit.",
                $"世帯 {apt} は {count}/{max} 台登録済みで、あと {left} 台登録できます。"),
            [new ChatAction(x.T("Xem xe của tôi", "View my vehicles", "自分の車両を見る"), "/portal/vehicles")], false);
    }

    private async Task<ChatReply> YesterdayAsync(Ctx x, SmartPsDbContext db, int customerId, CancellationToken ct)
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

        var actions = new[] { new ChatAction(x.T("Tra cứu lượt gửi", "View parking history", "駐車履歴を見る"), "/portal/sessions") };
        var day = yesterday.ToString("dd/MM/yyyy", Vi);
        if (sessions.Count == 0)
        {
            return new ChatReply(name,
                x.T($"Không có lượt vào/ra nào của bạn trong ngày {day}.", $"You have no entries or exits on {day}.", $"{day}の入出庫記録はありません。"), actions, false);
        }

        var sb = new StringBuilder(x.T($"Lượt gửi ngày {day}:", $"Parking visits on {day}:", $"{day}の駐車記録："));
        foreach (var s in sessions)
        {
            sb.Append("\n• ").Append(s.LicensePlate).Append(x.T(": vào ", ": in ", "：入庫 ")).Append(Hour(s.CheckInTime, from, to));
            sb.Append(s.CheckOutTime is { } o
                ? x.T(", ra ", ", out ", "、出庫 ") + Hour(o, from, to)
                : x.T(", chưa ra", ", not out yet", "、未出庫"));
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

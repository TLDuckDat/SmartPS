using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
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

/// <param name="Intent">Tên ý định đã nhận diện (để giao diện xử lý riêng, vd Careers lấy nội dung từ trang Tuyển dụng).</param>
/// <param name="NeedsLogin">Ý định cần đăng nhập nhưng khách chưa đăng nhập.</param>
public sealed record ChatReply(
    string Intent, string Text, IReadOnlyList<ChatAction> Actions, IReadOnlyList<string> Suggestions, bool NeedsLogin);

public sealed record AskChatbotQuery(string Message);

public sealed class AskChatbotValidator : AbstractValidator<AskChatbotQuery>
{
    public const int MaxLength = 300;

    public AskChatbotValidator()
    {
        RuleFor(x => x.Message).NotEmpty().MaximumLength(MaxLength);
    }
}

/// <summary>
/// Chatbot theo kịch bản: nhận diện ý định bằng từ khoá, mỗi ý định đọc dữ liệu có sẵn rồi trả câu mẫu.
/// Số tiền, hạn vé, chỗ trống luôn lấy từ cơ sở dữ liệu. Dữ liệu cá nhân chỉ đọc theo <c>accountId</c> của phiên (SEC-21),
/// không nhận từ nội dung chat; khách chưa đăng nhập chỉ được hỏi thông tin chung.
/// </summary>
public sealed class ChatbotService(
    IDbContextFactory<SmartPsDbContext> dbFactory, PublicQueries publicQueries, PortalQueries portalQueries,
    ChatbotContent content, TimeProvider clock, IChatAiClient? ai = null)
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    private static readonly string[] AllSuggestions =
    [
        "Giá gửi xe và vé tháng", "Còn chỗ trống không", "Thủ tục đăng ký vé tháng", "Giờ hoạt động và số điện thoại",
        "Vé tháng của tôi hết hạn khi nào", "Hộ tôi còn mấy xe trong hạn mức", "Hôm qua xe tôi vào ra lúc mấy giờ",
        "Mất thẻ phải làm gì", "Thông tin tuyển dụng",
    ];

    private static readonly string[] GuestSuggestions =
        ["Giá gửi xe và vé tháng", "Còn chỗ trống không", "Thủ tục đăng ký vé tháng", "Giờ hoạt động và số điện thoại", "Mất thẻ phải làm gì", "Thông tin tuyển dụng"];

    public async Task<ChatReply> AskAsync(int? accountId, AskChatbotQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        var intent = ChatIntentDetector.Detect(query.Message);
        var loggedIn = accountId is not null;
        // Gợi ý chung chỉ hiện ở câu chào; sau khi khách đã hỏi thì ẩn (riêng câu hỏi loại thẻ có nút chọn riêng)
        IReadOnlyList<string> suggestions = intent == ChatIntent.Greeting ? (loggedIn ? AllSuggestions : GuestSuggestions) : [];

        ChatReply Reply(string text, params ChatAction[] actions) => new(intent.ToString(), text, actions, suggestions, false);

        // Câu hỏi có điều kiện/có-không ("không cần ... được không", "có phải ...") về chủ đề chung: câu mẫu thường lạc trọng tâm,
        // nên nhờ AI trả lời đúng ý; AI tắt/lỗi thì rơi xuống câu mẫu như cũ.
        var general = intent is ChatIntent.RegisterTicket or ChatIntent.Availability or ChatIntent.Contact or ChatIntent.CounterVisit
            or ChatIntent.LostCard or ChatIntent.LostCardInLot;
        var specificPricing = intent == ChatIntent.Pricing && IsSpecificPricingQuestion(query.Message);
        var guestPersonal = !loggedIn && intent is ChatIntent.MyTicketExpiry or ChatIntent.MyQuota && IsConditionalQuestion(query.Message);
        if (ai is not null && (specificPricing || guestPersonal || (general && IsConditionalQuestion(query.Message))))
        {
            var aiAnswer = await ai.AnswerAsync(ChatLogMasker.Mask(query.Message), await KnowledgeAsync(ct), ct);
            if (aiAnswer is not null)
            {
                return new ChatReply("Ai", aiAnswer, [], suggestions, false);
            }
        }

        switch (intent)
        {
            case ChatIntent.Greeting:
                return Reply("Xin chào, tôi có thể giúp gì cho bạn?");
            case ChatIntent.Identity:
                return Reply("Mình là trợ lý tự động của ban quản lý bãi xe SmartPS. Mình có thể giúp bạn xem giá gửi xe, chỗ trống, thủ tục đăng ký vé tháng, cách xử lý khi mất thẻ và thông tin liên hệ.");
            case ChatIntent.Acknowledge:
                return Reply("Dạ, bạn cần mình hỗ trợ thêm gì về bãi giữ xe không ạ?");
            case ChatIntent.Thanks:
                return Reply("Không có gì ạ! Nếu cần hỗ trợ thêm về bãi giữ xe, bạn cứ hỏi mình nhé.");
            case ChatIntent.Goodbye:
                return Reply("Cảm ơn bạn đã liên hệ ban quản lý bãi xe SmartPS. Chúc bạn một ngày tốt lành, hẹn gặp lại!");
            case ChatIntent.Pricing:
                return Reply(await PricingTextAsync(ct), new ChatAction("Xem bảng giá", "/services"));
            case ChatIntent.Availability:
                return Reply(await AvailabilityTextAsync(ct));
            case ChatIntent.Contact:
                return Reply(ContactText());
            case ChatIntent.CounterVisit:
                return Reply(VisitText());
            case ChatIntent.CounterLocation:
                return Reply(string.IsNullOrWhiteSpace(content.CounterLocation)
                    ? "Mình chưa có thông tin vị trí quầy. " + NoInfo()
                    : content.CounterLocation.Trim());
            case ChatIntent.LostCard:
                // Hỏi loại thẻ trước khi báo phí (mức phí khác nhau theo loại thẻ)
                return new ChatReply(intent.ToString(), "Bạn mất thẻ ngày hay thẻ tháng? Mình sẽ báo mức phí làm lại tương ứng.",
                    [], ["Mất thẻ ngày", "Mất thẻ tháng"], false);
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
            case ChatIntent.Careers:
                return Reply(string.Empty, new ChatAction("Mở trang Tuyển dụng", "/careers"));
            case ChatIntent.MyTicketExpiry or ChatIntent.MyQuota or ChatIntent.MyYesterdaySessions:
                if (accountId is not { } id)
                {
                    return new ChatReply(intent.ToString(), "Bạn cần đăng nhập để mình xem dữ liệu của bạn.",
                        [new ChatAction("Đăng nhập", "/login")], suggestions, true);
                }

                return await PersonalAsync(intent, id, suggestions, ct);
            default:
                // Câu hỏi ngoài kịch bản: nhờ AI trả lời dựa trên tài liệu của ban quản lý; AI tắt/lỗi thì dùng câu mặc định
                if (ai is not null)
                {
                    var answer = await ai.AnswerAsync(ChatLogMasker.Mask(query.Message), await KnowledgeAsync(ct), ct);
                    if (answer is not null)
                    {
                        return new ChatReply("Ai", answer, [], suggestions, false);
                    }
                }

                return new ChatReply(nameof(ChatIntent.Unknown),
                    "Mình chưa có thông tin chính xác về câu hỏi này. " + ContactText(), [], suggestions, false);
        }
    }

    private static readonly string[] ConditionalMarkers =
        ["khong can", "co duoc khong", "duoc khong", "co can", "co phai", "co the", "neu ", "thay vi", "mang gi", "can gi", "can chuan bi", "giay to gi", "can mang", "khong can phai", "bat buoc", "co cho", "co nhan"];

    private static readonly string[] PricingDetailMarkers =
        ["xe may", "o to", "oto", "xe dien", "xe dap", "ngay", "thang", "tieng", "gio", "phut", "qua dem", "mien phi", "tuan", "nam"];

    /// <summary>Hỏi giá cụ thể (loại xe, thời gian gửi) thì trả lời gọn bằng AI thay vì đổ cả bảng giá.</summary>
    internal static bool IsSpecificPricingQuestion(string message)
    {
        var text = " " + ChatIntentDetector.Normalize(message) + " ";
        return !text.Contains("bang gia", StringComparison.Ordinal) && PricingDetailMarkers.Any(m => text.Contains(" " + m + " ", StringComparison.Ordinal) || text.Contains(" " + m, StringComparison.Ordinal));
    }

    internal static bool IsConditionalQuestion(string message)
    {
        var text = ChatIntentDetector.Normalize(message);
        // Câu dài (từ 9 từ) thường là tình huống riêng, câu mẫu khó đúng ý nên cũng nhờ AI
        return text.Split(' ').Length >= 9 || ConditionalMarkers.Any(text.Contains)
            || text.EndsWith(" khong", StringComparison.Ordinal) || text.EndsWith(" chua", StringComparison.Ordinal);
    }

    /// <summary>Tài liệu đưa cho AI: chỉ thông tin chung do ban quản lý cấu hình + giá và chỗ trống hiện hành; không có dữ liệu cá nhân.</summary>
    private async Task<string> KnowledgeAsync(CancellationToken ct)
    {
        var sb = new StringBuilder();
        sb.AppendLine(ContactText());
        void Add(string label, string value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                sb.Append("- ").Append(label).Append(": ").AppendLine(value.Trim());
            }
        }

        Add("Mất thẻ", content.LostCardGuide);
        if (content.LostDayCardFee > 0)
        {
            Add("Phí làm lại thẻ ngày/lượt", Money(content.LostDayCardFee));
        }

        if (content.LostMonthlyCardFee > 0)
        {
            Add("Phí làm lại thẻ tháng", Money(content.LostMonthlyCardFee));
        }

        Add("Ghi chú thẻ tháng", content.LostMonthlyCardNote);
        Add("Mất thẻ khi xe còn trong bãi", content.LostCardInLotGuide);
        Add("Thời gian duyệt đơn", content.ApprovalTimeGuide);
        Add("Nhờ người khác đến quầy", content.ProxyGuide);
        Add("Email hỗ trợ", content.ManagementEmail);
        Add("Vị trí quầy", content.CounterLocation);
        sb.AppendLine("- Đăng ký vé tháng online: tạo tài khoản bằng email và xác minh OTP; liên kết hồ sơ bằng CCCD hoặc biển số đã đăng ký tại quầy (người chưa từng đăng ký tại quầy thì CHƯA liên kết được nên chưa đăng ký online được: cần đến quầy hoặc liên hệ ban quản lý); gửi đơn kèm ảnh giấy đăng ký xe; chờ ban quản lý duyệt; thanh toán trong 24 giờ sau khi được duyệt.");
        // Quy tắc tính cước lấy từ PricingEngine (không bịa): bãi nhận gửi xe qua đêm
        sb.AppendLine("- Bãi có nhận giữ xe qua đêm. Cách tính cước: chia thành các chu kỳ 24 giờ kể từ lúc vào; mỗi chu kỳ tính theo số khung 4 giờ nhân giá khung nhưng không vượt giá theo ngày; "
            + "mỗi lần xe ở qua mốc 0 giờ thì cộng phụ phí qua đêm nếu bảng giá có quy định phụ phí này. Vé tháng còn hạn thì không tính tiền phần trong hạn. Giá cụ thể xem bảng giá bên dưới.");
        sb.AppendLine("- Cổng cư dân (web) có các mục: Tổng quan, Vé tháng, Đơn đăng ký, Xe của tôi, Lịch sử gửi xe, Thông báo, Tài khoản. Tạo tài khoản bằng email và xác minh mã OTP. Quên mật khẩu: dùng mục Quên mật khẩu ở trang đăng nhập. Gia hạn vé tháng: đăng nhập cổng cư dân, mục Vé tháng, chọn Gia hạn. Muốn thêm hoặc đổi xe thì liên hệ quầy quản lý bãi xe.");
        sb.AppendLine("- Miễn phí vài phút đầu theo bảng giá bên dưới. Giá theo khung 4 giờ nhưng tối đa bằng giá theo ngày cho mỗi chu kỳ 24 giờ.");
        sb.AppendLine(await PricingTextAsync(ct));
        sb.AppendLine(await AvailabilityTextAsync(ct));
        return sb.ToString();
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

    private async Task<ChatReply> PersonalAsync(ChatIntent intent, int accountId, IReadOnlyList<string> suggestions, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var customerId = await db.CustomerAccounts.Where(a => a.CustomerAccountId == accountId)
            .Select(a => a.CustomerId).FirstOrDefaultAsync(ct);
        if (customerId is null)
        {
            return new ChatReply(intent.ToString(),
                "Tài khoản của bạn chưa liên kết hồ sơ khách hàng nên mình chưa có dữ liệu để trả lời. Hãy liên kết hồ sơ bằng CCCD hoặc biển số đã đăng ký tại quầy.",
                [new ChatAction("Liên kết hồ sơ", "/portal/account")], suggestions, false);
        }

        return intent switch
        {
            ChatIntent.MyTicketExpiry => await TicketsAsync(accountId, suggestions, ct),
            ChatIntent.MyQuota => await QuotaAsync(db, customerId.Value, suggestions, ct),
            _ => await YesterdayAsync(db, customerId.Value, suggestions, ct),
        };
    }

    private async Task<ChatReply> TicketsAsync(int accountId, IReadOnlyList<string> suggestions, CancellationToken ct)
    {
        var tickets = await portalQueries.GetTicketsAsync(accountId, ct);
        var name = nameof(ChatIntent.MyTicketExpiry);
        if (tickets.Count == 0)
        {
            return new ChatReply(name, "Bạn chưa có vé tháng nào.", [new ChatAction("Đăng ký xe", "/portal/registrations/new")], suggestions, false);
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
        return new ChatReply(name, sb.ToString(), actions, suggestions, false);
    }

    private static async Task<ChatReply> QuotaAsync(SmartPsDbContext db, int customerId, IReadOnlyList<string> suggestions, CancellationToken ct)
    {
        var name = nameof(ChatIntent.MyQuota);
        var household = await db.Customers.Where(c => c.CustomerId == customerId && c.HouseholdId != null)
            .Select(c => new { c.HouseholdId, c.Household!.ApartmentCode, c.Household.MaxVehicles }).FirstOrDefaultAsync(ct);
        if (household is null)
        {
            return new ChatReply(name, "Hồ sơ của bạn chưa gắn với hộ nào nên không có hạn mức xe theo hộ.", [], suggestions, false);
        }

        var max = household.MaxVehicles
            ?? await db.ParkingSettings.Select(s => (int?)s.DefaultMaxVehiclesPerHousehold).FirstOrDefaultAsync(ct);
        if (max is null)
        {
            return new ChatReply(name, "Chưa có thông tin hạn mức xe của hộ.", [], suggestions, false);
        }

        var count = await db.Vehicles.CountAsync(v => v.IsActive && db.Customers.Any(c => c.CustomerId == v.OwnerCustomerId && c.HouseholdId == household.HouseholdId), ct);
        var left = Math.Max(max.Value - count, 0);
        return new ChatReply(name,
            $"Hộ {household.ApartmentCode} đang đăng ký {count}/{max} xe, còn {left} xe trong hạn mức.",
            [new ChatAction("Xem xe của tôi", "/portal/vehicles")], suggestions, false);
    }

    private async Task<ChatReply> YesterdayAsync(SmartPsDbContext db, int customerId, IReadOnlyList<string> suggestions, CancellationToken ct)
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
            return new ChatReply(name, $"Không có lượt vào/ra nào của bạn trong ngày {yesterday:dd/MM/yyyy}.", actions, suggestions, false);
        }

        var sb = new StringBuilder($"Lượt gửi ngày {yesterday.ToString("dd/MM/yyyy", Vi)}:");
        foreach (var s in sessions)
        {
            sb.Append("\n• ").Append(s.LicensePlate).Append(": vào ").Append(Hour(s.CheckInTime, from, to));
            sb.Append(s.CheckOutTime is { } o ? ", ra " + Hour(o, from, to) : ", chưa ra");
        }

        return new ChatReply(name, sb.ToString(), actions, suggestions, false);
    }

    /// <summary>Giờ:phút theo giờ Việt Nam; nếu rơi ngoài "hôm qua" thì kèm ngày.</summary>
    private static string Hour(DateTime utc, DateTime from, DateTime to)
    {
        var local = VietnamTime.FromUtc(utc);
        return utc >= from && utc < to ? local.ToString("HH:mm", Vi) : local.ToString("HH:mm dd/MM", Vi);
    }

    private static string Money(decimal value) => value.ToString("N0", Vi) + "đ";
}

/// <summary>Che số điện thoại và biển số trước khi ghi nhật ký câu hỏi.</summary>
public static partial class ChatLogMasker
{
    public static string Mask(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var masked = PhoneRegex().Replace(text, "[SĐT]");
        masked = IdRegex().Replace(masked, "[SỐ]");
        return PlateRegex().Replace(masked, "[BIỂN SỐ]");
    }

    [GeneratedRegex(@"(?<!\d)(\+?84|0)(?:[ .-]?\d){8,10}(?!\d)")]
    private static partial Regex PhoneRegex();

    [GeneratedRegex(@"\d{9,}")]
    private static partial Regex IdRegex();

    [GeneratedRegex(@"\b\d{2}[A-Za-z]{1,2}\d?[ -]?\d{3,5}([ .]\d{2})?\b", RegexOptions.IgnoreCase)]
    private static partial Regex PlateRegex();
}

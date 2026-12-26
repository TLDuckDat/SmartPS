using System.Globalization;
using System.Text;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SmartPS.Data;
using SmartPS.Models.Parking;
using SmartPS.Models.Portal;
using SmartPS.Services.Common;
using SmartPS.Services.Localization;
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

/// <summary>
/// Khách chọn câu hỏi trong menu (<c>QuestionId</c>) hoặc tự gõ (<c>Message</c>, tối đa <see cref="AskChatbotValidator.MaxLength"/> ký tự),
/// đúng một trong hai. <c>Lang</c>: vi/en/ja (rỗng = vi). <c>History</c>: vài tin gần nhất để hiểu câu hỏi nối tiếp, server không lưu.
/// </summary>
public sealed record AskChatbotQuery(string? QuestionId = null, string? Message = null, string? Lang = null)
{
    public IReadOnlyList<ChatTurn> History { get; init; } = [];
}

/// <param name="From">"user" hoặc "bot".</param>
public sealed record ChatTurn(string From, string Text);

public sealed class AskChatbotValidator : AbstractValidator<AskChatbotQuery>
{
    public const int MaxLength = 300;
    public const int MaxHistory = 6;
    public const int MaxTurnLength = 800;

    public AskChatbotValidator()
    {
        RuleFor(x => x).Must(x => string.IsNullOrWhiteSpace(x.QuestionId) != string.IsNullOrWhiteSpace(x.Message))
            .WithMessage("Provide either a menu question or a typed message.");
        RuleFor(x => x.QuestionId).MaximumLength(40).Must(id => ChatbotMenu.Find(id) is not null).When(x => !string.IsNullOrWhiteSpace(x.QuestionId));
        RuleFor(x => x.Message).MaximumLength(MaxLength);
        RuleFor(x => x.Lang).Must(ChatLanguages.IsSupported);
        RuleFor(x => x.History).Must(h => h is null || (h.Count <= MaxHistory
            && h.All(t => t is { From: "user" or "bot", Text.Length: <= MaxTurnLength })));
    }
}

/// <summary>
/// Chatbot lai (hybrid): câu hỏi trong menu và câu gõ khớp kịch bản đọc dữ liệu có sẵn rồi trả câu mẫu; câu ngoài kịch bản
/// hoặc dạng có điều kiện nhờ AI trả lời dựa trên tài liệu của ban quản lý (AI tắt/lỗi thì dùng câu mặc định).
/// Trả lời theo ngôn ngữ giao diện (vi/en/ja). Số tiền, hạn vé, chỗ trống luôn lấy từ cơ sở dữ liệu. Dữ liệu cá nhân chỉ đọc theo
/// <c>accountId</c> của phiên (SEC-21), không nhận từ nội dung chat; khách chưa đăng nhập chỉ được hỏi thông tin chung.
/// Mỗi câu hỏi được ghi vào <c>ChatQuestionLogs</c>.
/// </summary>
public sealed partial class ChatbotService(
    IDbContextFactory<SmartPsDbContext> dbFactory, PublicQueries publicQueries, PortalQueries portalQueries,
    ChatbotContent baseContent, TimeProvider clock, ILogger<ChatbotService> logger, IChatAiClient? ai = null)
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    /// <summary>Ngôn ngữ và nội dung cấu hình của một lượt hỏi.</summary>
    private readonly record struct Ctx(ChatLang Lang, ChatbotContent Content)
    {
        public string T(string vi, string en, string ja) => Lang.Pick(vi, en, ja);

        /// <summary>Giá thu thật là VND; câu trả lời tiếng Anh, Nhật kèm số quy đổi khi đã có tỷ giá.</summary>
        public string Money(decimal value)
        {
            var vnd = ChatbotService.Money(value);
            var code = Lang.Pick("VND", "USD", "JPY");
            return CurrencyRates.VndPer(code) is not { } rate ? vnd
                : code == "USD" ? string.Create(CultureInfo.InvariantCulture, $"{vnd} (≈ ${value / rate:N2})")
                : string.Create(CultureInfo.InvariantCulture, $"{vnd}（約¥{value / rate:N0}）");
        }
    }

    public async Task<ChatReply> AskAsync(int? accountId, AskChatbotQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        var lang = ChatLanguages.Parse(query.Lang);
        var x = new Ctx(lang, baseContent.For(lang));
        var typed = !string.IsNullOrWhiteSpace(query.Message);

        ChatReply reply;
        ChatAnsweredBy by = ChatAnsweredBy.Script;
        string logText;
        if (typed)
        {
            var message = query.Message!.Trim();
            logText = ChatLogMasker.Mask(message);
            (reply, by) = await AnswerTypedAsync(accountId, x, message, logText, HistoryText(x, query.History), ct);
        }
        else
        {
            var question = ChatbotMenu.Find(query.QuestionId) ?? throw new ArgumentException("Unknown question id.", nameof(query));
            logText = question.Text;
            reply = await ScriptAsync(accountId, x, question.Intent, ct);
        }

        await LogAsync(accountId, lang, typed, logText, reply.Intent, by);
        return reply;
    }

    /// <summary>Câu tự gõ: nhận diện từ khoá → kịch bản; không khớp hoặc dạng có điều kiện thì nhờ AI.</summary>
    private async Task<(ChatReply Reply, ChatAnsweredBy By)> AnswerTypedAsync(
        int? accountId, Ctx x, string message, string masked, string? history, CancellationToken ct)
    {
        var intent = ChatIntentDetector.Detect(message);
        if (intent is ChatIntent.LostCard or ChatIntent.Pricing or ChatIntent.RegisterTicket or ChatIntent.MyTicketExpiry or ChatIntent.Unknown
            && ChatIntentDetector.UnsupportedCard(message) is { } kind)
        {
            return (new ChatReply(intent == ChatIntent.LostCard ? "UnsupportedLostCard" : "UnsupportedCard", UnsupportedCardText(x, kind, intent == ChatIntent.LostCard),
                intent == ChatIntent.LostCard ? [] : [new ChatAction(x.T("Đăng ký vé tháng", "Register a monthly pass", "月極券を申請する"), "/portal/registrations/new")], false), ChatAnsweredBy.Script);
        }

        var loggedIn = accountId is not null;
        var scripted = intent is not (ChatIntent.Unknown or ChatIntent.Careers);
        var general = intent is ChatIntent.RegisterTicket or ChatIntent.Availability or ChatIntent.Contact or ChatIntent.CounterVisit
            or ChatIntent.LostCard or ChatIntent.LostCardInLot;
        var specificPricing = intent == ChatIntent.Pricing && IsSpecificPricingQuestion(message);
        var guestPersonal = !loggedIn && intent is ChatIntent.MyTicketExpiry or ChatIntent.MyQuota && IsConditionalQuestion(message);

        // Câu có điều kiện/có-không ("không cần ... được không") về chủ đề chung: câu mẫu thường lạc trọng tâm nên ưu tiên AI
        // "Còn chỗ không" hỏi chung thì bảng chỗ trống đã trả lời đúng, chỉ nhờ AI khi hỏi riêng loại xe/khu
        var conditional = general && IsConditionalQuestion(message) && (intent != ChatIntent.Availability || IsSpecificAvailabilityQuestion(message));
        // Câu mẫu cố định chỉ dùng khi khách hỏi đúng ý chung; có thêm chi tiết riêng thì nhờ AI trả lời đúng chi tiết đó
        var extraDetail = intent is ChatIntent.LostCard or ChatIntent.LostDayCard or ChatIntent.LostMonthlyCard or ChatIntent.LostCardInLot
            or ChatIntent.RegisterTicket or ChatIntent.ProxyVisit or ChatIntent.ApprovalTime or ChatIntent.OtpNotReceived or ChatIntent.Pricing
            && ChatIntentDetector.HasExtraDetail(message, intent);
        // Câu nối tiếp ("z phí nhiêu" sau khi nói về mất thẻ): từ khoá không đủ để hiểu, cần cả ngữ cảnh
        var followUp = history is not null && ChatIntentDetector.IsFollowUp(message)
            && intent is (ChatIntent.Pricing or ChatIntent.CounterVisit or ChatIntent.RegisterTicket or ChatIntent.ApprovalTime or ChatIntent.ProxyVisit);
        var preferAi = specificPricing || guestPersonal || conditional || extraDetail || followUp;
        if (!scripted || preferAi)
        {
            if (ai is not null)
            {
                var aiAnswer = await ai.AnswerAsync(masked, await KnowledgeAsync(x, ct), ct, x.Lang.Pick("vi", "en", "ja"), history);
                if (aiAnswer is not null)
                {
                    return (new ChatReply("Ai", aiAnswer, [], false), ChatAnsweredBy.Ai);
                }
            }

            if (!scripted)
            {
                return (new ChatReply(nameof(ChatIntent.Unknown),
                    x.T("Dạ, câu này mình chưa có thông tin chính xác, bạn hỏi ban quản lý giúp mình nhé. ", "I do not have accurate information about this question. ",
                        "この質問に関する正確な情報はありません。") + ContactText(x), [], false), ChatAnsweredBy.Fallback);
            }
        }

        return (await ScriptAsync(accountId, x, intent, ct), ChatAnsweredBy.Script);
    }

    /// <summary>Các tin gần nhất cho AI hiểu ngữ cảnh; che số điện thoại, biển số, mã vé của khách (giữ số của ban quản lý).</summary>
    private static string? HistoryText(Ctx x, IReadOnlyList<ChatTurn>? history)
    {
        if (history is not { Count: > 0 })
        {
            return null;
        }

        const string marker = "{BQL}";
        var phone = x.Content.ManagementPhone.Trim();
        var sb = new StringBuilder();
        foreach (var turn in history)
        {
            var text = phone.Length > 0 ? turn.Text.Replace(phone, marker, StringComparison.Ordinal) : turn.Text;
            sb.Append(turn.From == "user" ? "Khách: " : "Trợ lý: ")
                .AppendLine(ChatLogMasker.Mask(text).Replace(marker, phone, StringComparison.Ordinal).ReplaceLineEndings(" "));
        }

        return sb.ToString();
    }

    private async Task<ChatReply> ScriptAsync(int? accountId, Ctx x, ChatIntent intent, CancellationToken ct)
    {
        var c = x.Content;
        ChatReply Reply(string text, params ChatAction[] actions) => new(intent.ToString(), text, actions, false);

        switch (intent)
        {
            case ChatIntent.Greeting:
                return Reply(x.T("Dạ chào bạn, mình có thể giúp gì cho bạn ạ?", "Hello, how can I help you?", "こんにちは。ご用件をお聞かせください。"));
            case ChatIntent.Identity:
                return Reply(x.T(
                    "Dạ, mình là trợ lý tự động của ban quản lý bãi xe SmartPS. Mình có thể giúp bạn xem giá gửi xe, chỗ trống, thủ tục đăng ký vé tháng, cách xử lý khi mất thẻ và thông tin liên hệ.",
                    "I am the automatic assistant of the SmartPS parking management. I can help with parking prices, free slots, monthly pass registration, what to do if you lose a card, and contact details.",
                    "私はSmartPS駐車場管理室の自動アシスタントです。駐車料金、空き状況、月極券の登録手順、カード紛失時の対応、連絡先をご案内できます。"));
            case ChatIntent.Acknowledge:
                return Reply(x.T("Dạ vâng, cần gì thêm bạn cứ nhắn mình nhé.", "Is there anything else I can help you with about the parking lot?", "駐車場について、ほかにお手伝いできることはありますか？"));
            case ChatIntent.Thanks:
                return Reply(x.T("Dạ không có gì ạ! Cần gì về chuyện gửi xe bạn cứ nhắn mình nhé.", "You are welcome! If you need more help with the parking lot, just ask.", "どういたしまして。駐車場についてほかにもご質問があれば、お気軽にどうぞ。"));
            case ChatIntent.Goodbye:
                return Reply(x.T("Cảm ơn bạn đã liên hệ ban quản lý bãi xe SmartPS. Chúc bạn một ngày tốt lành, hẹn gặp lại!", "Thank you for contacting SmartPS parking management. Have a great day!", "SmartPS駐車場管理室にご連絡いただきありがとうございました。良い一日をお過ごしください。"));
            case ChatIntent.CounterLocation:
                return Reply(string.IsNullOrWhiteSpace(c.CounterLocation)
                    ? x.T("Dạ, mình chưa có thông tin vị trí quầy. ", "I do not have the counter location. ", "窓口の場所の情報はありません。") + NoInfo(x)
                    : c.CounterLocation.Trim());
            case ChatIntent.LostCard:
                // Gõ chung "mất thẻ": nêu hướng dẫn và phí cả hai loại thẻ
                return Reply(LostCardGeneralText(x));
            case ChatIntent.Pricing:
                return Reply(await PricingTextAsync(x, ct),
                    new ChatAction(x.T("Xem bảng giá", "View price list", "料金表を見る"), "/#pricing-heading"));
            case ChatIntent.ChangePlate:
                return Reply(
                    x.T(
                        "Dạ, đổi biển số cho vé tháng được miễn phí ạ. Bạn đăng nhập cổng cư dân, vào mục Vé tháng, chọn Đổi biển số rồi gửi đơn nhé.",
                        "Changing the plate on a monthly pass is free of charge. Sign in to the resident portal, open Monthly passes, choose Change plate and submit the request.",
                        "月極券のナンバー変更は無料です。住民ポータルにログインし、月極券の画面でナンバー変更を選んで申請してください。"),
                    new ChatAction(x.T("Vé tháng của tôi", "My monthly passes", "自分の月極券"), "/portal/tickets"));
            case ChatIntent.Availability:
                return Reply(await AvailabilityTextAsync(x, ct));
            case ChatIntent.Contact:
                return Reply(x.T("Dạ, ", string.Empty, string.Empty) + (x.Lang == ChatLang.Vi ? LowerFirst(ContactText(x)) : ContactText(x)));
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
                        "Dạ, đăng ký vé tháng online gồm các bước sau ạ: 1) Tạo tài khoản bằng email và xác minh mã OTP. 2) Liên kết hồ sơ bằng CCCD hoặc biển số đã đăng ký tại quầy. "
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
                        x.T("Dạ, bạn đăng nhập giúp mình để mình xem dữ liệu của bạn nhé.", "Please sign in so I can look up your data.", "ご自身のデータを確認するにはログインが必要です。"),
                        [new ChatAction(x.T("Đăng nhập", "Sign in", "ログイン"), "/login")], true);
                }

                return await PersonalAsync(x, intent, id, ct);
            default:
                return Reply(NoInfo(x));
        }
    }

    /// <summary>Ghi câu hỏi vào danh sách; lỗi ghi nhật ký không được làm hỏng câu trả lời.</summary>
    private async Task LogAsync(int? accountId, ChatLang lang, bool typed, string question, string intent, ChatAnsweredBy by)
    {
        try
        {
            await using var db = await dbFactory.CreateDbContextAsync(CancellationToken.None);
            db.ChatQuestionLogs.Add(new ChatQuestionLog
            {
                AskedAt = clock.GetUtcNow().UtcDateTime,
                CustomerAccountId = accountId,
                Language = lang.Pick("vi", "en", "ja"),
                Source = typed ? ChatQuestionSource.Typed : ChatQuestionSource.Menu,
                Question = question.Length > AskChatbotValidator.MaxLength ? question[..AskChatbotValidator.MaxLength] : question,
                Intent = intent.Length > 40 ? intent[..40] : intent,
                AnsweredBy = by,
            });
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex) when (ex is DbUpdateException or InvalidOperationException)
        {
            LogFailed(logger, ex.GetType().Name);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not save the chatbot question log ({Error}).")]
    private static partial void LogFailed(ILogger logger, string error);

    private static readonly string[] ConditionalMarkers =
        ["khong can", "co duoc khong", "duoc khong", "co can", "co phai", "co the", "neu ", "thay vi", "mang gi", "can gi", "can chuan bi", "giay to gi", "can mang", "khong can phai", "bat buoc", "co cho", "co nhan"];

    private static readonly string[] PricingDetailMarkers =
        ["xe may", "o to", "oto", "xe dien", "xe dap", "ngay", "thang", "tieng", "gio", "phut", "qua dem", "mien phi", "tuan", "nam",
         "motorbike", "bike", "car ", "hour", "day", "night", "week", "month"];

    // Tiếng Nhật viết liền, không có khoảng trắng giữa các từ
    private static readonly string[] PricingDetailMarkersJa = ["バイク", "自動車", "自転車", "時間", "1日", "月極", "か月"];

    /// <summary>Hỏi giá cụ thể (loại xe, thời gian gửi) thì trả lời gọn bằng AI thay vì đổ cả bảng giá.</summary>
    internal static bool IsSpecificPricingQuestion(string message)
    {
        var text = " " + ChatIntentDetector.NormalizeExpanded(message) + " ";
        return !text.Contains("bang gia", StringComparison.Ordinal) && (PricingDetailMarkers.Any(m => text.Contains(" " + m, StringComparison.Ordinal))
                || PricingDetailMarkersJa.Any(m => text.Contains(ChatIntentDetector.Normalize(m), StringComparison.Ordinal)));
    }

    internal static bool IsSpecificAvailabilityQuestion(string message)
    {
        var text = " " + ChatIntentDetector.NormalizeExpanded(message) + " ";
        return text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length >= 9
            || AvailabilityDetailMarkers.Any(m => text.Contains(m, StringComparison.Ordinal));
    }

    private static readonly string[] AvailabilityDetailMarkers =
        [" xe may ", " o to ", " xe hoi ", " xe dien ", " xe dap ", " xe tai ", " khu ", " tang ", " khuyet tat "];

    internal static bool IsConditionalQuestion(string message)
    {
        var text = ChatIntentDetector.NormalizeExpanded(message);
        // Câu dài (từ 9 từ) thường là tình huống riêng, câu mẫu khó đúng ý nên cũng nhờ AI
        return text.Split(' ').Length >= 9 || ConditionalMarkers.Any(text.Contains)
            || text.EndsWith(" khong", StringComparison.Ordinal) || text.EndsWith(" chua", StringComparison.Ordinal);
    }

    /// <summary>Tài liệu đưa cho AI: chỉ thông tin chung do ban quản lý cấu hình + giá và chỗ trống hiện hành; không có dữ liệu cá nhân.</summary>
    private async Task<string> KnowledgeAsync(Ctx x, CancellationToken ct)
    {
        // Giá, chỗ trống và hướng dẫn lấy đúng ngôn ngữ khách chọn để AI không chép lẫn tiếng Việt vào câu trả lời
        var c = x.Content;
        var sb = new StringBuilder();
        sb.AppendLine(ContactText(x));
        void Add(string label, string value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                sb.Append("- ").Append(label).Append(": ").AppendLine(value.Trim());
            }
        }

        sb.AppendLine("- Các loại thẻ/vé: thẻ ngày/lượt và thẻ tháng (gói 1, 3, 6 tháng). Không có loại nào khác (không có thẻ tuần, thẻ quý, thẻ năm).");
        Add("Mất thẻ", c.LostCardGuide);
        if (c.LostDayCardFee > 0)
        {
            Add("Phí làm lại thẻ ngày/lượt", x.Money(c.LostDayCardFee));
        }

        if (c.LostMonthlyCardFee > 0)
        {
            Add("Phí làm lại thẻ tháng", x.Money(c.LostMonthlyCardFee));
        }

        Add("Ghi chú thẻ tháng", c.LostMonthlyCardNote);
        Add("Mất thẻ khi xe còn trong bãi", c.LostCardInLotGuide);
        Add("Thời gian duyệt đơn", c.ApprovalTimeGuide);
        Add("Nhờ người khác đến quầy", c.ProxyGuide);
        Add("Không nhận được mã OTP (chỉ hướng dẫn đúng các cách này)", OtpText(x));
        Add("Email hỗ trợ", c.ManagementEmail);
        Add("Vị trí quầy", c.CounterLocation);
        sb.AppendLine("- Đăng ký vé tháng online: tạo tài khoản bằng email và xác minh OTP; liên kết hồ sơ bằng CCCD hoặc biển số đã đăng ký tại quầy (người chưa có hồ sơ ở bãi xe thì không cần liên kết, vẫn gửi được đơn online với họ tên, CCCD, biển số và loại xe; nhân viên kiểm tra giấy tờ khi khách đến thanh toán); gửi đơn kèm ảnh giấy đăng ký xe; chờ ban quản lý duyệt; thanh toán trong 24 giờ sau khi được duyệt.");
        // Quy tắc tính cước lấy từ PricingEngine (không bịa): bãi nhận gửi xe qua đêm
        sb.AppendLine("- Bãi có nhận giữ xe qua đêm. Cách tính cước: chia thành các chu kỳ 24 giờ kể từ lúc vào; mỗi chu kỳ tính theo số khung 4 giờ nhân giá khung nhưng không vượt giá theo ngày; "
            + "mỗi lần xe ở qua mốc 0 giờ thì cộng phụ phí qua đêm nếu bảng giá có quy định phụ phí này. Vé tháng còn hạn thì không tính tiền phần trong hạn. Giá cụ thể xem bảng giá bên dưới.");
        sb.AppendLine("- Cổng cư dân (web) có các mục: Tổng quan, Vé tháng, Đơn đăng ký, Xe của tôi, Lịch sử gửi xe, Thông báo, Tài khoản. Tạo tài khoản bằng email và xác minh mã OTP. Quên mật khẩu: dùng mục Quên mật khẩu ở trang đăng nhập. Gia hạn vé tháng: đăng nhập cổng cư dân, mục Vé tháng, chọn Gia hạn. Đổi biển số của vé tháng (miễn phí): đăng nhập cổng cư dân, mục Vé tháng, chọn Đổi biển số rồi gửi đơn. Đăng ký vé tháng cho xe khác: gửi đơn đăng ký vé tháng mới và nhập biển số xe đó.");
        sb.AppendLine("- Hình thức thanh toán tại bãi: tiền mặt hoặc chuyển khoản/quét mã VietQR.");
        sb.AppendLine("- Miễn phí vài phút đầu theo bảng giá bên dưới. Giá theo khung 4 giờ nhưng tối đa bằng giá theo ngày cho mỗi chu kỳ 24 giờ.");
        if (x.Lang != ChatLang.Vi)
        {
            sb.AppendLine("- Khi nêu số tiền, ghi đúng cả số VND lẫn số quy đổi trong ngoặc ngay sau nó như trong tài liệu; không tự quy đổi.");
        }

        sb.AppendLine(await PricingTextAsync(x, ct));
        sb.AppendLine(PriceByDuration(await publicQueries.GetPricingAsync(ct), x.Money));
        sb.AppendLine(await AvailabilityTextAsync(x, ct));
        return sb.ToString();
    }

    /// <summary>Tiền gửi tính sẵn theo thời gian (cùng công thức PricingEngine) để AI chỉ tra, không tự làm phép tính.</summary>
    internal static string PriceByDuration(IReadOnlyList<PublicPrice> prices, Func<decimal, string>? money = null)
    {
        money ??= Money;
        const int blockHours = 4;
        var sb = new StringBuilder("TIỀN GỬI THEO THỜI GIAN (khách không có vé tháng):");
        foreach (var p in prices)
        {
            sb.Append("\n- ").Append(p.VehicleTypeName).Append(": đến ").Append(p.GracePeriodMinutes.ToString(Vi)).Append(" phút: miễn phí");
            for (var hours = blockHours; hours <= 24; hours += blockHours)
            {
                var amount = hours / blockHours * p.Block4hPrice;
                var last = amount >= p.DailyPrice || hours == 24;
                var from = hours == blockHours ? string.Empty : $"trên {hours - blockHours} giờ ";
                sb.Append("; ").Append(from).Append("đến ").Append(last ? 24 : hours).Append(" giờ: ").Append(money(Math.Min(amount, p.DailyPrice)));
                if (last)
                {
                    break;
                }
            }

            // Mỗi chu kỳ 24 giờ trọn vẹn = 6 khung, không vượt giá ngày
            var day = Math.Min(24 / blockHours * p.Block4hPrice, p.DailyPrice);
            sb.Append("; đủ 2 ngày: ").Append(money(2 * day)).Append("; đủ 3 ngày: ").Append(money(3 * day)).Append("; đủ 7 ngày: ").Append(money(7 * day));
            sb.Append(p.OvernightSurcharge > 0
                ? $"; cộng thêm {money(p.OvernightSurcharge)} mỗi lần qua mốc 0 giờ."
                : "; không có phụ phí qua đêm.");
        }

        return sb.ToString();
    }

    private static string LowerFirst(string text) => text.Length == 0 ? text : char.ToLowerInvariant(text[0]) + text[1..];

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
                .Append(x.T(" là ", ": ", "）：")).Append(x.Money(fee)).Append(x.T(". ", ". ", "。"));
        }

        if (!string.IsNullOrWhiteSpace(note))
        {
            sb.Append(note.Trim()).Append(x.T(" ", " ", string.Empty));
        }

        sb.Append(x.T("Cần rõ hơn thì bạn hỏi trực tiếp quầy giúp mình nhé.", "For details, please contact the counter directly.", "詳細は窓口に直接お問い合わせください。"));
        return sb.ToString();
    }

    private static string LostCardGeneralText(Ctx x)
    {
        var c = x.Content;
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(c.LostCardGuide))
        {
            sb.Append(c.LostCardGuide.Trim()).Append(x.T(" ", " ", string.Empty));
        }

        if (c.LostDayCardFee > 0)
        {
            sb.Append(x.T("Phí làm lại thẻ ngày là ", "Day card reissue fee: ", "日額カード再発行手数料：")).Append(x.Money(c.LostDayCardFee)).Append(x.T(". ", ". ", "。"));
        }

        if (c.LostMonthlyCardFee > 0)
        {
            sb.Append(x.T("Phí làm lại thẻ tháng là ", "Monthly card reissue fee: ", "月極カード再発行手数料：")).Append(x.Money(c.LostMonthlyCardFee)).Append(x.T(". ", ". ", "。"));
        }

        if (!string.IsNullOrWhiteSpace(c.LostMonthlyCardNote))
        {
            sb.Append(c.LostMonthlyCardNote.Trim()).Append(x.T(" ", " ", string.Empty));
        }

        sb.Append(x.T("Cần rõ hơn thì bạn hỏi trực tiếp quầy giúp mình nhé.", "For details, please contact the counter directly.", "詳細は窓口に直接お問い合わせください。"));
        return sb.ToString();
    }

    /// <summary>
    /// Khách nhắc loại thẻ/vé bãi không có (năm, tuần). Hỏi mua thì gợi ý loại đang có; báo mất thì không thể mất thẻ không tồn tại,
    /// nên hỏi lại đúng loại thẻ trước khi hướng dẫn.
    /// </summary>
    private static string UnsupportedCardText(Ctx x, string kind, bool lost)
    {
        var year = kind == "year";
        if (lost)
        {
            return x.T(
                $"Dạ, bên mình không có thẻ {(year ? "năm" : "tuần")} ạ, chắc bạn nhầm với loại khác rồi. Thẻ bạn bị mất là thẻ ngày/lượt hay thẻ tháng ạ? Bạn cho mình biết để mình hướng dẫn đúng nhé.",
                $"We do not have a {(year ? "yearly" : "weekly")} card, so it may be a different one. Did you lose a day/single-visit card or a monthly card? Let me know and I will guide you.",
                $"当駐車場に{(year ? "年間" : "週間")}カードはございませんので、別のカードかもしれません。紛失されたのは日額・1回券カードと月極カードのどちらでしょうか？");
        }

        return x.T(
            $"Dạ, bãi xe mình không có vé {(year ? "năm" : "tuần")}, chỉ có vé ngày/lượt và vé tháng (gói 1, 3 hoặc 6 tháng) ạ. Nếu gửi thường xuyên thì bạn chọn vé tháng gói {(year ? 6 : 1)} tháng, còn thỉnh thoảng mới gửi thì cứ gửi theo lượt hoặc theo ngày nhé.",
            $"The parking lot has no {(year ? "yearly" : "weekly")} pass, only day/single-visit parking and monthly passes (1, 3 or 6 months). If you park regularly you can take the {(year ? 6 : 1)}-month pass; if you only park now and then, just pay per visit or per day.",
            $"当駐車場に{(year ? "年間" : "週間")}パスはありません。日額・1回券と月極券（1・3・6か月）のみです。定期的なご利用なら{(year ? 6 : 1)}か月の月極券、たまのご利用なら1回ごと・日額でのご利用がおすすめです。");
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
        return x.T("Dạ, nếu chưa nhận được mã OTP thì bạn có thể ", "If you do not receive the OTP code, you can ", "OTPコードが届かない場合は、")
            + string.Join(x.T(", hoặc ", ", or ", "、または"), ways)
            + x.T(" để được hỗ trợ nhé.", ".", "ことができます。");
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
            ? x.T("Dạ, ban quản lý làm việc 24/7 nên bạn đến quầy lúc nào cũng được ạ. ", "Management is open 24/7, so you can visit the counter at any time. ", "管理室は24時間年中無休のため、いつでも窓口にお越しいただけます。")
            : x.T($"Ban quản lý làm việc {hours}. ", $"Management works {hours}. ", $"管理室の営業時間：{hours}。");
        return open + phone;
    }

    private static string NoInfo(Ctx x)
    {
        var phone = string.IsNullOrWhiteSpace(x.Content.ManagementPhone) ? string.Empty : $" ({x.Content.ManagementPhone.Trim()})";
        return x.T($"Bạn liên hệ quầy quản lý bãi xe{phone} để được hỗ trợ nhé.",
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

        var sb = new StringBuilder(x.T("Dạ, bảng giá hiện hành đây ạ:", "Current price list:", "現行の料金表："));
        foreach (var p in prices)
        {
            var name = x.Lang.CatalogName(p.VehicleTypeName);
            var grace = p.GracePeriodMinutes.ToString(Vi);
            sb.Append("\n• ").Append(name).Append(": ");
            sb.Append(x.T(
                $"mỗi 4 giờ {x.Money(p.Block4hPrice)}, theo ngày {x.Money(p.DailyPrice)}, vé tháng 1/3/6 tháng {x.Money(p.Monthly1Price)} / {x.Money(p.Monthly3Price)} / {x.Money(p.Monthly6Price)}, miễn phí {grace} phút đầu",
                $"{x.Money(p.Block4hPrice)} per 4 hours, {x.Money(p.DailyPrice)} per day, monthly pass 1/3/6 months {x.Money(p.Monthly1Price)} / {x.Money(p.Monthly3Price)} / {x.Money(p.Monthly6Price)}, first {grace} minutes free",
                $"4時間ごと {x.Money(p.Block4hPrice)}、1日 {x.Money(p.DailyPrice)}、月極券 1/3/6か月 {x.Money(p.Monthly1Price)} / {x.Money(p.Monthly3Price)} / {x.Money(p.Monthly6Price)}、最初の{grace}分無料"));
            if (p.OvernightSurcharge > 0)
            {
                sb.Append(x.T(", phụ phí qua đêm ", ", overnight surcharge ", "、夜間割増 ")).Append(x.Money(p.OvernightSurcharge));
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

        var sb = new StringBuilder(x.T("Dạ, chỗ trống hiện tại đây ạ:", "Free slots right now:", "現在の空き状況："));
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

        var count = await db.MonthlyTickets.CountAsync(t => t.Customer!.HouseholdId == household.HouseholdId &&
            (t.Status == MonthlyTicketStatus.Active || t.Status == MonthlyTicketStatus.Suspended) && t.EndDate > DateTime.UtcNow, ct);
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

namespace SmartPS.Web.Application.Features.Chatbot;

/// <summary>
/// Nội dung do ban quản lý cung cấp, cấu hình ở mục "Chatbot" của appsettings (không hardcode trong mã).
/// Mục để trống thì bot không nêu và chuyển khách sang ban quản lý.
/// </summary>
public sealed class ChatbotContent
{
    public const string SectionName = "Chatbot";

    public string ManagementPhone { get; set; } = string.Empty;

    public string WorkingHours { get; set; } = string.Empty;

    /// <summary>Địa chỉ hoặc cách tìm quầy quản lý. Để trống thì bot nói chưa có thông tin và nêu số điện thoại.</summary>
    public string CounterLocation { get; set; } = string.Empty;

    /// <summary>Hướng dẫn chung khi mất thẻ (nơi báo, giấy tờ).</summary>
    public string LostCardGuide { get; set; } = string.Empty;

    /// <summary>Phí làm lại thẻ ngày (đồng); 0 = chưa cấu hình, bot không nêu phí.</summary>
    public decimal LostDayCardFee { get; set; }

    /// <summary>Phí làm lại thẻ tháng (đồng); 0 = chưa cấu hình, bot không nêu phí.</summary>
    public decimal LostMonthlyCardFee { get; set; }

    /// <summary>Thời gian và cách làm lại thẻ tháng (vd cấp lại trong bao lâu, làm ở đâu).</summary>
    /// <summary>Trả lời khi hỏi nhờ người khác đến quầy làm thay.</summary>
    /// <summary>Trả lời khi mất thẻ lúc xe còn trong bãi.</summary>
    public string LostCardInLotGuide { get; set; } = string.Empty;

    /// <summary>Trả lời khi hỏi bao lâu đơn đăng ký vé tháng được duyệt.</summary>
    public string ApprovalTimeGuide { get; set; } = string.Empty;

    /// <summary>Email hỗ trợ của ban quản lý (dùng khi hướng dẫn liên hệ qua email).</summary>
    public string ManagementEmail { get; set; } = string.Empty;

    public string ProxyGuide { get; set; } = string.Empty;

    public string LostMonthlyCardNote { get; set; } = string.Empty;

    /// <summary>Bản dịch tiếng Anh các đoạn hướng dẫn (mục nào để trống thì dùng bản tiếng Việt ở trên).</summary>
    public ChatbotContent? En { get; set; }

    /// <summary>Bản dịch tiếng Nhật các đoạn hướng dẫn (mục nào để trống thì dùng bản tiếng Việt ở trên).</summary>
    public ChatbotContent? Ja { get; set; }

    /// <summary>Nội dung theo ngôn ngữ: chữ lấy từ bản dịch nếu có, số liệu (số điện thoại, phí, email) dùng chung.</summary>
    public ChatbotContent For(ChatLang lang)
    {
        var t = lang switch { ChatLang.En => En, ChatLang.Ja => Ja, _ => null };
        if (t is null)
        {
            return this;
        }

        static string Or(string translated, string fallback) => string.IsNullOrWhiteSpace(translated) ? fallback : translated;
        return new ChatbotContent
        {
            ManagementPhone = Or(t.ManagementPhone, ManagementPhone),
            WorkingHours = Or(t.WorkingHours, WorkingHours),
            CounterLocation = Or(t.CounterLocation, CounterLocation),
            LostCardGuide = Or(t.LostCardGuide, LostCardGuide),
            LostDayCardFee = t.LostDayCardFee > 0 ? t.LostDayCardFee : LostDayCardFee,
            LostMonthlyCardFee = t.LostMonthlyCardFee > 0 ? t.LostMonthlyCardFee : LostMonthlyCardFee,
            LostCardInLotGuide = Or(t.LostCardInLotGuide, LostCardInLotGuide),
            ApprovalTimeGuide = Or(t.ApprovalTimeGuide, ApprovalTimeGuide),
            ManagementEmail = Or(t.ManagementEmail, ManagementEmail),
            ProxyGuide = Or(t.ProxyGuide, ProxyGuide),
            LostMonthlyCardNote = Or(t.LostMonthlyCardNote, LostMonthlyCardNote),
        };
    }
}

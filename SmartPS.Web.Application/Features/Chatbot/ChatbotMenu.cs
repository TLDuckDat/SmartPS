namespace SmartPS.Web.Application.Features.Chatbot;

/// <summary>Chủ đề mà một câu hỏi trong menu dẫn tới (mỗi câu hỏi có một câu trả lời kịch bản).</summary>
public enum ChatIntent
{
    Pricing,
    Availability,
    Contact,
    CounterVisit,
    RegisterTicket,
    ProxyVisit,
    OtpNotReceived,
    ApprovalTime,
    LostCardInLot,
    LostDayCard,
    LostMonthlyCard,
    MyTicketExpiry,
    MyQuota,
    MyYesterdaySessions,
}

/// <param name="Id">Mã ổn định gửi lên server; giao diện dịch nhãn theo mã này.</param>
/// <param name="Text">Câu hỏi tiếng Việt (dùng khi giao diện chưa có bản dịch).</param>
public sealed record ChatQuestion(string Id, string Text, ChatIntent Intent, bool RequiresLogin = false);

public sealed record ChatCategory(string Id, string Title, IReadOnlyList<ChatQuestion> Questions);

/// <summary>Bộ câu hỏi khách được chọn: nhóm theo chủ đề, câu hỏi về dữ liệu cá nhân nằm riêng và cần đăng nhập.</summary>
public static class ChatbotMenu
{
    public static IReadOnlyList<ChatCategory> Categories { get; } =
    [
        new("pricing", "Giá và chỗ trống",
        [
            new("pricing", "Bảng giá gửi xe và vé tháng", ChatIntent.Pricing),
            new("availability", "Hiện còn chỗ trống không", ChatIntent.Availability),
        ]),
        new("monthly", "Vé tháng",
        [
            new("register", "Thủ tục đăng ký vé tháng online", ChatIntent.RegisterTicket),
            new("approval", "Đơn đăng ký vé tháng bao lâu thì được duyệt", ChatIntent.ApprovalTime),
        ]),
        new("account", "Tài khoản",
        [
            new("otp", "Không nhận được mã OTP khi đăng ký tài khoản", ChatIntent.OtpNotReceived),
        ]),
        new("lostcard", "Mất thẻ",
        [
            new("lost-day", "Mất thẻ ngày (thẻ lượt)", ChatIntent.LostDayCard),
            new("lost-monthly", "Mất thẻ tháng", ChatIntent.LostMonthlyCard),
            new("lost-inlot", "Mất thẻ khi xe còn trong bãi", ChatIntent.LostCardInLot),
        ]),
        new("contact", "Liên hệ và quầy",
        [
            new("contact", "Giờ hoạt động và số điện thoại", ChatIntent.Contact),
            new("visit", "Khi nào có thể đến quầy", ChatIntent.CounterVisit),
            new("proxy", "Nhờ người khác đến quầy làm thay được không", ChatIntent.ProxyVisit),
        ]),
        new("mine", "Của tôi (cần đăng nhập)",
        [
            new("my-expiry", "Vé tháng của tôi hết hạn khi nào", ChatIntent.MyTicketExpiry, true),
            new("my-quota", "Hộ của tôi còn mấy xe trong hạn mức", ChatIntent.MyQuota, true),
            new("my-yesterday", "Hôm qua xe của tôi vào ra lúc mấy giờ", ChatIntent.MyYesterdaySessions, true),
        ]),
    ];

    public static ChatQuestion? Find(string? id)
        => string.IsNullOrEmpty(id) ? null : Categories.SelectMany(c => c.Questions).FirstOrDefault(q => q.Id == id);
}

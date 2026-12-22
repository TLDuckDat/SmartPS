using SmartPS.Web.Application.Features.Chatbot;
using Xunit;

namespace SmartPS.Web.Tests.Chatbot;

/// <summary>Bộ câu hỏi thực tế (gõ tắt, không dấu, sai chính tả) để chatbot không nhận nhầm ý định.</summary>
public sealed class ChatIntentCorpusTests
{
    [Theory]
    // Giá
    [InlineData("gửi xe máy 1 ngày bao nhiêu", ChatIntent.Pricing)]
    [InlineData("gui xe o to het bao nhieu tien", ChatIntent.Pricing)]
    [InlineData("phí gửi xe tháng", ChatIntent.Pricing)]
    [InlineData("bảng giá vé tháng xe ô tô", ChatIntent.Pricing)]
    [InlineData("giá cả thế nào", ChatIntent.Pricing)]
    [InlineData("tính tiền gửi xe ra sao", ChatIntent.Pricing)]
    [InlineData("gửi xe đạp điện mắc không", ChatIntent.Pricing)]
    [InlineData("xe đạp gửi tốn bao nhiêu", ChatIntent.Pricing)]
    [InlineData("cho hỏi phí", ChatIntent.Pricing)]
    // Chỗ trống
    [InlineData("còn chỗ đậu xe không", ChatIntent.Availability)]
    [InlineData("bãi còn trống k", ChatIntent.Availability)]
    [InlineData("hôm nay bãi đầy chưa", ChatIntent.Availability)]
    [InlineData("còn slot không ạ", ChatIntent.Availability)]
    [InlineData("khu a còn chỗ ko", ChatIntent.Availability)]
    [InlineData("bãi hết chỗ chưa", ChatIntent.Availability)]
    // Đăng ký
    [InlineData("làm vé tháng như nào", ChatIntent.RegisterTicket)]
    [InlineData("muốn đăng ký gửi xe tháng", ChatIntent.RegisterTicket)]
    [InlineData("thủ tục mua vé tháng", ChatIntent.RegisterTicket)]
    [InlineData("đăng kí vé thag", ChatIntent.RegisterTicket)]
    [InlineData("làm sao để có vé tháng", ChatIntent.RegisterTicket)]
    [InlineData("cần giấy tờ gì để đăng ký", ChatIntent.RegisterTicket)]
    // Liên hệ / giờ
    [InlineData("số điện thoại ban quản lý", ChatIntent.Contact)]
    [InlineData("hotline là gì", ChatIntent.Contact)]
    [InlineData("mấy giờ mở cửa", ChatIntent.Contact)]
    [InlineData("bãi mở cửa đến mấy giờ", ChatIntent.Contact)]
    [InlineData("liên hệ ban quản lý kiểu gì", ChatIntent.Contact)]
    [InlineData("cho xin sdt", ChatIntent.Contact)]
    [InlineData("bãi có làm việc ban đêm không", ChatIntent.Contact)]
    [InlineData("làm việc cả tuần à", ChatIntent.Contact)]
    // Mất thẻ
    [InlineData("tôi bị mất thẻ", ChatIntent.LostCard)]
    [InlineData("làm mất vé rồi phải làm sao", ChatIntent.LostCard)]
    [InlineData("mất thẻ ngày phí bao nhiêu", ChatIntent.LostDayCard)]
    [InlineData("mất thẻ tháng làm lại sao", ChatIntent.LostMonthlyCard)]
    [InlineData("mất thẻ xe vẫn còn trong bãi", ChatIntent.LostCardInLot)]
    [InlineData("không lấy được xe vì mất thẻ", ChatIntent.LostCardInLot)]
    // OTP
    [InlineData("không nhận được mã otp", ChatIntent.OtpNotReceived)]
    [InlineData("mã xác nhận chưa về mail", ChatIntent.OtpNotReceived)]
    [InlineData("otp k thấy", ChatIntent.OtpNotReceived)]
    // Duyệt đơn
    [InlineData("bao lâu thì đơn được duyệt", ChatIntent.ApprovalTime)]
    [InlineData("khi nào duyệt đơn", ChatIntent.ApprovalTime)]
    // Nhờ người khác
    [InlineData("nhờ người khác đến quầy được không", ChatIntent.ProxyVisit)]
    [InlineData("người nhà đi thay được ko", ChatIntent.ProxyVisit)]
    // Quầy
    [InlineData("quầy ở đâu", ChatIntent.CounterLocation)]
    [InlineData("địa chỉ quầy quản lý", ChatIntent.CounterLocation)]
    [InlineData("tôi muốn đến quầy lúc nào cũng được hả", ChatIntent.CounterVisit)]
    // Cá nhân
    [InlineData("vé tháng của tôi hết hạn khi nào", ChatIntent.MyTicketExpiry)]
    [InlineData("khi nào vé tôi hết hạn", ChatIntent.MyTicketExpiry)]
    [InlineData("gia hạn vé tháng", ChatIntent.MyTicketExpiry)]
    [InlineData("hộ tôi còn mấy xe trong hạn mức", ChatIntent.MyQuota)]
    [InlineData("nhà tôi đăng ký tối đa mấy xe", ChatIntent.MyQuota)]
    [InlineData("hôm qua xe tôi vào ra lúc mấy giờ", ChatIntent.MyYesterdaySessions)]
    [InlineData("xem lịch sử gửi xe hôm qua", ChatIntent.MyYesterdaySessions)]
    [InlineData("xe máy 1 ngày hết bao nhiêu", ChatIntent.Pricing)]
    [InlineData("bạn là ai", ChatIntent.Identity)]
    [InlineData("cảm ơn bạn nhiều", ChatIntent.Thanks)]
    [InlineData("tạm biệt nhé", ChatIntent.Goodbye)]
    [InlineData("ok", ChatIntent.Acknowledge)]
    [InlineData("vâng", ChatIntent.Acknowledge)]
    [InlineData("đơn đăng ký của mình bao giờ có kết quả", ChatIntent.ApprovalTime)]
    [InlineData("quầy quản lý ở khu nào", ChatIntent.CounterLocation)]
    // Viết tắt, viết thiếu
    [InlineData("xe t hqua vào lúc mấy h", ChatIntent.MyYesterdaySessions)]
    [InlineData("vé t hết hạn chưa", ChatIntent.MyTicketExpiry)]
    [InlineData("nhờ ng khác tới quầy đc k", ChatIntent.ProxyVisit)]
    [InlineData("nhờ bạn tôi đến quầy được không", ChatIntent.ProxyVisit)]
    [InlineData("hộ tôi đc mấy xe", ChatIntent.MyQuota)]
    [InlineData("gửi xe đạp 1 tháng nhiêu", ChatIntent.Pricing)]
    [InlineData("gui xm 5h bnh", ChatIntent.Pricing)]
    [InlineData("bãi mở cửa mấy h", ChatIntent.Contact)]
    [InlineData("dki ve thg", ChatIntent.RegisterTicket)]
    [InlineData("tks ad", ChatIntent.Thanks)]
    // Tiếng Anh, tiếng Nhật
    [InlineData("how much is parking", ChatIntent.Pricing)]
    [InlineData("I lost my card", ChatIntent.LostCard)]
    [InlineData("料金はいくらですか", ChatIntent.Pricing)]
    [InlineData("カードをなくしました", ChatIntent.LostCard)]
    // Khác
    [InlineData("thông tin tuyển dụng", ChatIntent.Careers)]
    [InlineData("bên mình có tuyển nhân viên không", ChatIntent.Careers)]
    [InlineData("xin chào", ChatIntent.Greeting)]
    [InlineData("hello bạn", ChatIntent.Greeting)]
    [InlineData("chào ad", ChatIntent.Greeting)]
    public void RealWorldQuestionsMapToExpectedIntent(string message, ChatIntent expected)
        => Assert.Equal(expected, ChatIntentDetector.Detect(message));

    [Theory]
    [InlineData("z giừo làm saoi", true)]
    [InlineData("z phí nhiêu", true)]
    [InlineData("bao nhiêu tiền", true)]
    [InlineData("còn thẻ tháng thì sao", true)]
    [InlineData("giá", false)]
    [InlineData("giá gửi xe máy", false)]
    [InlineData("thẻ tháng của tôi đăng ký thế nào", false)]
    public void RecognisesFollowUpQuestions(string message, bool expected)
        => Assert.Equal(expected, ChatIntentDetector.IsFollowUp(message));

    [Theory]
    [InlineData("nma tui mất thẻ năm", "year")]
    [InlineData("vé năm bao nhiêu tiền", "year")]
    [InlineData("có thẻ tuần k", "week")]
    [InlineData("I lost my yearly card", "year")]
    [InlineData("mất thẻ tháng", null)]
    [InlineData("mất vé năm ngoái", null)]
    [InlineData("vé nằm ở đâu", null)]
    public void RecognisesCardTypesTheLotDoesNotHave(string message, string? expected)
        => Assert.Equal(expected, ChatIntentDetector.UnsupportedCard(message));

    [Theory]
    [InlineData("tôi bị mất thẻ", ChatIntent.LostCard, false)]
    [InlineData("mất thẻ r làm s", ChatIntent.LostCard, false)]
    [InlineData("mất thẻ tháng mất bn", ChatIntent.LostMonthlyCard, false)]
    [InlineData("k nhận đc otp", ChatIntent.OtpNotReceived, false)]
    [InlineData("đky vé tháng onl ntn", ChatIntent.RegisterTicket, false)]
    [InlineData("xem bảng giá", ChatIntent.Pricing, false)]
    [InlineData("tìm lại đc thẻ mất rồi có đc trả lại phí k", ChatIntent.Pricing, true)]
    [InlineData("mất thẻ mà k mang cccd", ChatIntent.LostCard, true)]
    [InlineData("mất thẻ chủ nhật có làm lại k", ChatIntent.LostCard, true)]
    public void DetectsDetailsTheCannedAnswerWouldIgnore(string message, ChatIntent intent, bool expected)
        => Assert.Equal(expected, ChatIntentDetector.HasExtraDetail(message, intent));

    [Theory]
    [InlineData("hôm nay trời đẹp không")]
    [InlineData("kể chuyện cười đi")]
    [InlineData("giá bitcoin hôm nay")]
    [InlineData("thủ đô nước pháp là gì")]
    [InlineData("tôi buồn quá")]
    [InlineData("bạn bao nhiêu tuổi")]
    [InlineData("lương nhân viên bao nhiêu")]
    [InlineData("lương bảo vệ bao nhiêu")]
    [InlineData("nhờ bạn tư vấn giúp")]
    [InlineData("bãi có camera không")]
    [InlineData("xe tải vào được không")]
    [InlineData("có chỗ cho người khuyết tật không")]
    [InlineData("thanh toán bằng gì")]
    public void OffTopicQuestionsAreNotMistakenForParkingIntents(string message)
        => Assert.Equal(ChatIntent.Unknown, ChatIntentDetector.Detect(message));
}

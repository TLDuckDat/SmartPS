using SmartPS.Web.Application.Features.Chatbot;
using Xunit;

namespace SmartPS.Web.Tests.Chatbot;

public sealed class ChatIntentDetectorTests
{
    [Theory]
    [InlineData("xin chào", ChatIntent.Greeting)]
    [InlineData("Giá gửi xe máy bao nhiêu tiền?", ChatIntent.Pricing)]
    [InlineData("khu nào còn chỗ trống", ChatIntent.Availability)]
    [InlineData("số điện thoại ban quản lý", ChatIntent.Contact)]
    [InlineData("bql làm việc mấy giờ", ChatIntent.Contact)]
    [InlineData("tối tui qua có đc k", ChatIntent.CounterVisit)]
    [InlineData("quầy ở đâu", ChatIntent.CounterLocation)]
    [InlineData("thủ tục đăng ký vé tháng", ChatIntent.RegisterTicket)]
    [InlineData("nhờ người khác đến thay được không", ChatIntent.ProxyVisit)]
    [InlineData("không nhận được mã OTP", ChatIntent.OtpNotReceived)]
    [InlineData("bao lâu thì đơn được duyệt", ChatIntent.ApprovalTime)]
    [InlineData("mất thẻ lúc xe còn trong bãi", ChatIntent.LostCardInLot)]
    [InlineData("mất thẻ ngày thì sao", ChatIntent.LostDayCard)]
    [InlineData("mất thẻ tháng", ChatIntent.LostMonthlyCard)]
    [InlineData("tôi bị mất thẻ", ChatIntent.LostCard)]
    [InlineData("vé của tôi bao giờ hết hạn", ChatIntent.MyTicketExpiry)]
    [InlineData("hộ tôi còn mấy xe được đăng ký", ChatIntent.MyQuota)]
    [InlineData("hôm qua xe tôi vào lúc mấy giờ", ChatIntent.MyYesterdaySessions)]
    [InlineData("bên mình đang tuyển dụng không", ChatIntent.Careers)]
    [InlineData("đổi biển số có tốn phí ko", ChatIntent.ChangePlate)]
    [InlineData("mình hỏi biển số, kh phải giá vé", ChatIntent.ChangePlate)]
    [InlineData("đổi biển số xe bao nhiêu tiền", ChatIntent.ChangePlate)]
    [InlineData("How much to change my license plate?", ChatIntent.ChangePlate)]
    [InlineData("ナンバー変更はいくらですか", ChatIntent.ChangePlate)]
    [InlineData("đăng ký vé tháng bằng biển số", ChatIntent.RegisterTicket)]
    public void DetectRoutesKnownQuestionsToTheRightIntent(string message, ChatIntent expected)
    {
        Assert.Equal(expected, ChatIntentDetector.Detect(message));
    }

    [Theory]
    [InlineData("đky vé tháng ở đâu á", ChatIntent.RegisterTicket)]
    [InlineData("dk ve thang onl dc ko", ChatIntent.RegisterTicket)]
    [InlineData("giá gx bn vậy", ChatIntent.Pricing)]
    [InlineData("sdt bql là j", ChatIntent.Contact)]
    [InlineData("lh nv quầy kh", ChatIntent.Contact)]
    [InlineData("kiểm tra tui có vé tháng chauw abf", ChatIntent.MyTicketExpiry)]
    [InlineData("tôi đã có vé tháng chưa", ChatIntent.MyTicketExpiry)]
    [InlineData("vé của mình còn hạn không", ChatIntent.MyTicketExpiry)]
    [InlineData("giá vé tháng bao nhiêu", ChatIntent.Pricing)]
    public void AbbreviationsAreUnderstood(string message, ChatIntent expected)
        => Assert.Equal(expected, ChatIntentDetector.Detect(message));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("hôm nay trời đẹp quá")]
    [InlineData("asdkjhqwe zxcmnb")]
    public void DetectUnrelatedOrEmptyTextIsUnknown(string message)
    {
        Assert.Equal(ChatIntent.Unknown, ChatIntentDetector.Detect(message));
    }

    [Theory]
    [InlineData("MẤT THẺ THÁNG")]
    [InlineData("mat the thang")]
    [InlineData("Mất  thẻ   tháng ")]
    public void DetectIgnoresCaseDiacriticsAndExtraSpaces(string message)
    {
        Assert.Equal(ChatIntent.LostMonthlyCard, ChatIntentDetector.Detect(message));
    }

    [Fact]
    public void DetectToleratesOneTypoInLongPhrases()
    {
        Assert.Equal(ChatIntent.Availability, ChatIntentDetector.Detect("còn chổ trống không"));
    }

    [Fact]
    public void DetectSpecificIntentWinsOverGeneralOne()
    {
        // "mất thẻ tháng" chứa "thẻ tháng" nhưng phải ra LostMonthlyCard chứ không phải Pricing/LostCard.
        Assert.Equal(ChatIntent.LostMonthlyCard, ChatIntentDetector.Detect("mất thẻ tháng thì làm sao"));
    }

    [Theory]
    [InlineData("Đặng Đình", "dang dinh")]
    [InlineData("  XIN   CHÀO ", "xin chao")]
    [InlineData(null, "")]
    public void NormalizeLowercasesStripsDiacriticsAndCollapsesSpaces(string? input, string expected)
    {
        Assert.Equal(expected, ChatIntentDetector.Normalize(input));
    }
}

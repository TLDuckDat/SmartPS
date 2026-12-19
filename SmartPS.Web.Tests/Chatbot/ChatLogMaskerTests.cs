using SmartPS.Web.Application.Features.Chatbot;
using Xunit;

namespace SmartPS.Web.Tests.Chatbot;

public sealed class ChatLogMaskerTests
{
    [Theory]
    [InlineData("gọi 0961934724 giúp tôi", "[SĐT]")]
    [InlineData("sdt +84 961 934 724", "[SĐT]")]
    [InlineData("xe 51K1-123.45 của tôi", "[BIỂN SỐ]")]
    [InlineData("cccd 079123456789", "[SỐ]")]
    public void MaskHidesPersonalData(string text, string expectedMarker)
    {
        var masked = ChatLogMasker.Mask(text);

        Assert.Contains(expectedMarker, masked, StringComparison.Ordinal);
        Assert.DoesNotContain("0961934724", masked, StringComparison.Ordinal);
        Assert.DoesNotContain("079123456789", masked, StringComparison.Ordinal);
        Assert.DoesNotContain("51K1", masked, StringComparison.Ordinal);
    }

    [Fact]
    public void MaskKeepsOrdinaryQuestionUntouched()
    {
        const string text = "giá gửi xe máy bao nhiêu";

        Assert.Equal(text, ChatLogMasker.Mask(text));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void MaskEmptyInputGivesEmptyString(string? text)
    {
        Assert.Equal(string.Empty, ChatLogMasker.Mask(text));
    }
}

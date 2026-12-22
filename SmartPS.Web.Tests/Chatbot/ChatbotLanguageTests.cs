using SmartPS.Web.Application.Features.Chatbot;
using Xunit;

namespace SmartPS.Web.Tests.Chatbot;

/// <summary>Chọn ngôn ngữ trả lời của chatbot và gộp nội dung cấu hình theo ngôn ngữ.</summary>
public sealed class ChatbotLanguageTests
{
    [Theory]
    [InlineData(null, ChatLang.Vi)]
    [InlineData("vi", ChatLang.Vi)]
    [InlineData("en", ChatLang.En)]
    [InlineData("EN", ChatLang.En)]
    [InlineData("ja", ChatLang.Ja)]
    [InlineData("fr", ChatLang.Vi)]
    public void ParseFallsBackToVietnamese(string? code, ChatLang expected)
        => Assert.Equal(expected, ChatLanguages.Parse(code));

    [Fact]
    public void OnlySupportedCodesPassValidation()
    {
        var validator = new AskChatbotValidator();

        Assert.True(validator.Validate(new AskChatbotQuery("pricing", null, "ja")).IsValid);
        Assert.True(validator.Validate(new AskChatbotQuery("pricing")).IsValid);
        Assert.True(validator.Validate(new AskChatbotQuery(null, "giá gửi xe", "en")).IsValid);
        Assert.False(validator.Validate(new AskChatbotQuery("pricing", null, "xx")).IsValid);
    }

    [Fact]
    public void ContentForLanguageUsesTranslationAndFallsBackForTheRest()
    {
        var content = new ChatbotContent
        {
            ManagementPhone = "0900000000",
            ProxyGuide = "vi-text",
            LostCardGuide = "vi-lost",
            LostMonthlyCardFee = 200000,
            En = new ChatbotContent { ProxyGuide = "en-text" },
        };

        var en = content.For(ChatLang.En);

        Assert.Equal("en-text", en.ProxyGuide);
        Assert.Equal("vi-lost", en.LostCardGuide);
        Assert.Equal("0900000000", en.ManagementPhone);
        Assert.Equal(200000, en.LostMonthlyCardFee);
        Assert.Same(content, content.For(ChatLang.Vi));
        Assert.Equal("vi-text", content.For(ChatLang.Ja).ProxyGuide);
    }

    [Fact]
    public void CatalogNamesAreTranslatedOnlyWhenKnown()
    {
        Assert.Equal("Car", ChatLang.En.CatalogName("Xe ô tô"));
        Assert.Equal("乗用車", ChatLang.Ja.CatalogName("Xe Ô Tô"));
        Assert.Equal("Xe ô tô", ChatLang.Vi.CatalogName("Xe ô tô"));
        Assert.Equal("Khu mới", ChatLang.En.CatalogName("Khu mới"));
    }
}

using SmartPS.Web.Application.Features.Chatbot;
using Xunit;

namespace SmartPS.Web.Tests.Chatbot;

/// <summary>Bộ câu hỏi cố định: mã duy nhất, mỗi chủ đề đều có câu hỏi, id lạ bị từ chối.</summary>
public sealed class ChatbotMenuTests
{
    private static readonly string[] s_unknownIds = ["", "xin chao", "../etc", "PRICING-X"];

    [Fact]
    public void QuestionIdsAreUniqueAcrossCategories()
    {
        var ids = ChatbotMenu.Categories.SelectMany(c => c.Questions).Select(q => q.Id).ToList();

        Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void EveryCategoryHasQuestionsAndNoIntentIsListedTwice()
    {
        var intents = ChatbotMenu.Categories.SelectMany(c => c.Questions).Select(q => q.Intent).ToList();

        Assert.All(ChatbotMenu.Categories, c => Assert.NotEmpty(c.Questions));
        Assert.Equal(intents.Count, intents.Distinct().Count());
    }

    [Fact]
    public void OnlyPersonalQuestionsRequireLogin()
    {
        var personal = new[] { ChatIntent.MyTicketExpiry, ChatIntent.MyQuota, ChatIntent.MyYesterdaySessions };

        Assert.All(ChatbotMenu.Categories.SelectMany(c => c.Questions),
            q => Assert.Equal(personal.Contains(q.Intent), q.RequiresLogin));
    }

    [Fact]
    public void FindReturnsQuestionForKnownIdAndNullOtherwise()
    {
        Assert.Equal(ChatIntent.Pricing, ChatbotMenu.Find("pricing")!.Intent);
        Assert.All(s_unknownIds, id => Assert.Null(ChatbotMenu.Find(id)));
        Assert.Null(ChatbotMenu.Find(null));
    }

    [Fact]
    public void ValidatorAcceptsOnlyMenuIds()
    {
        var validator = new AskChatbotValidator();

        Assert.True(validator.Validate(new AskChatbotQuery("lost-day")).IsValid);
        Assert.False(validator.Validate(new AskChatbotQuery("tell me a joke")).IsValid);
        Assert.True(validator.Validate(new AskChatbotQuery(null, "z phí nhiêu") { History = [new ChatTurn("user", "mất thẻ")] }).IsValid);
        Assert.False(validator.Validate(new AskChatbotQuery(null, "a") { History = [new ChatTurn("system", "x")] }).IsValid);
        Assert.False(validator.Validate(new AskChatbotQuery(null, "a") { History = [.. Enumerable.Repeat(new ChatTurn("user", "x"), 7)] }).IsValid);
        Assert.False(validator.Validate(new AskChatbotQuery()).IsValid);
        Assert.False(validator.Validate(new AskChatbotQuery("pricing", "also typed")).IsValid);
    }
}

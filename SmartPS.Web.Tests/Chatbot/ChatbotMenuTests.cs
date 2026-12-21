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
    public void EveryIntentHasExactlyOneQuestionAndEveryCategoryIsNotEmpty()
    {
        var questions = ChatbotMenu.Categories.SelectMany(c => c.Questions).ToList();

        Assert.All(ChatbotMenu.Categories, c => Assert.NotEmpty(c.Questions));
        Assert.All(Enum.GetValues<ChatIntent>(), intent => Assert.Single(questions, q => q.Intent == intent));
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
        Assert.False(validator.Validate(new AskChatbotQuery(string.Empty)).IsValid);
    }
}

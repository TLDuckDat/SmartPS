using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using SmartPS.Web.Application.Features.Chatbot;
using Xunit;

namespace SmartPS.Web.Tests.Chatbot;

public sealed class GeminiClientTests
{
    private const string Key = "test-key-not-real";

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }

        public string? Body { get; private set; }

        /// <summary>Phần chữ của yêu cầu sau khi giải mã JSON (tiếng Việt bị escape \uXXXX trong thân gốc).</summary>
        public string DecodedText => Body is null ? string.Empty : string.Concat(
            System.Text.Json.JsonDocument.Parse(Body).RootElement.EnumerateObject().SelectMany(Texts));

        private static IEnumerable<string> Texts(System.Text.Json.JsonProperty p) => Flatten(p.Value);

        private static IEnumerable<string> Flatten(System.Text.Json.JsonElement e) => e.ValueKind switch
        {
            System.Text.Json.JsonValueKind.String => [e.GetString()!],
            System.Text.Json.JsonValueKind.Object => e.EnumerateObject().SelectMany(x => Flatten(x.Value)),
            System.Text.Json.JsonValueKind.Array => e.EnumerateArray().SelectMany(Flatten),
            _ => [],
        };

        public int Calls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Request = request;
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return respond(request);
        }
    }

    private static HttpResponseMessage Json(HttpStatusCode code, string json) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static string Reply(string text) =>
        "{\"candidates\":[{\"content\":{\"parts\":[{\"text\":" + System.Text.Json.JsonSerializer.Serialize(text) + "}]}}]}";

    private static GeminiClient Make(FakeHandler handler, GeminiOptions? options = null) =>
        new(new HttpClient(handler), options ?? new GeminiOptions { ApiKey = Key, CacheMinutes = 0 }, NullLogger<GeminiClient>.Instance);

    [Fact]
    public async Task ReturnsNullWithoutCallingWhenApiKeyMissing()
    {
        var handler = new FakeHandler(_ => Json(HttpStatusCode.OK, Reply("x")));
        var result = await Make(handler, new GeminiOptions()).AnswerAsync("câu hỏi", "tài liệu", CancellationToken.None);
        Assert.Null(result);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task ReturnsTrimmedTextOnSuccess()
    {
        var handler = new FakeHandler(_ => Json(HttpStatusCode.OK, Reply("  Bãi mở cửa 24/7.  ")));
        var result = await Make(handler).AnswerAsync("câu hỏi", "tài liệu", CancellationToken.None);
        Assert.Equal("Bãi mở cửa 24/7.", result);
    }

    [Fact]
    public async Task SendsKeyInHeaderNotUrlAndIncludesKnowledgeAndQuestion()
    {
        var handler = new FakeHandler(_ => Json(HttpStatusCode.OK, Reply("ok")));
        await Make(handler).AnswerAsync("gửi qua đêm được không", "SĐT 0961934724", CancellationToken.None);
        Assert.NotNull(handler.Request);
        Assert.Equal(Key, handler.Request!.Headers.GetValues("x-goog-api-key").Single());
        Assert.DoesNotContain(Key, handler.Request.RequestUri!.ToString(), StringComparison.Ordinal);
        Assert.Contains("generateContent", handler.Request.RequestUri.ToString(), StringComparison.Ordinal);
        Assert.Contains("SĐT 0961934724", handler.DecodedText, StringComparison.Ordinal);
        Assert.Contains("gửi qua đêm được không", handler.DecodedText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InstructionForbidsInventingAndHandlesOffTopicAndSecrets()
    {
        var handler = new FakeHandler(_ => Json(HttpStatusCode.OK, Reply("ok")));
        await Make(handler).AnswerAsync("q", "k", CancellationToken.None);
        Assert.Contains("Không bịa", handler.DecodedText, StringComparison.Ordinal);
        Assert.Contains("Không trả lời nội dung ngoài phạm vi", handler.DecodedText, StringComparison.Ordinal);
        Assert.Contains("thông tin bảo mật", handler.DecodedText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task ReturnsNullOnHttpError(HttpStatusCode code)
    {
        var handler = new FakeHandler(_ => Json(code, "{\"error\":{}}"));
        Assert.Null(await Make(handler).AnswerAsync("q", "k", CancellationToken.None));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("{\"candidates\":[]}")]
    [InlineData("{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"   \"}]}}]}")]
    public async Task ReturnsNullOnUnusableBody(string body)
    {
        var handler = new FakeHandler(_ => Json(HttpStatusCode.OK, body));
        Assert.Null(await Make(handler).AnswerAsync("q", "k", CancellationToken.None));
    }

    [Fact]
    public async Task RetriesWhenRateLimitedThenSucceeds()
    {
        var calls = 0;
        var handler = new FakeHandler(_ => ++calls < 2 ? Json(HttpStatusCode.TooManyRequests, "{}") : Json(HttpStatusCode.OK, Reply("Xong.")));
        var result = await Make(handler).AnswerAsync("q", "k", CancellationToken.None);
        Assert.Equal("Xong.", result);
        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task ReusesCachedAnswerForSameQuestion()
    {
        var handler = new FakeHandler(_ => Json(HttpStatusCode.OK, Reply("Một lần.")));
        var client = Make(handler, new GeminiOptions { ApiKey = Key, CacheMinutes = 5 });
        var question = "câu hỏi riêng cho test bộ nhớ " + Guid.NewGuid();
        Assert.Equal("Một lần.", await client.AnswerAsync(question, "k", CancellationToken.None));
        Assert.Equal("Một lần.", await client.AnswerAsync(question, "k", CancellationToken.None));
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task ReturnsNullWhenNetworkFails()
    {
        var handler = new FakeHandler(_ => throw new HttpRequestException("down"));
        Assert.Null(await Make(handler).AnswerAsync("q", "k", CancellationToken.None));
    }

    [Fact]
    public async Task CapsVeryLongAnswers()
    {
        var handler = new FakeHandler(_ => Json(HttpStatusCode.OK, Reply(string.Concat(Enumerable.Repeat("Câu này dài. ", 400)))));
        var result = await Make(handler).AnswerAsync("q", "k", CancellationToken.None);
        Assert.InRange(result!.Length, 600, 700);
        Assert.EndsWith(".", result, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RetriesOnceWhenAnswerIsCutOff()
    {
        var calls = 0;
        var handler = new FakeHandler(_ => Json(HttpStatusCode.OK, Reply(++calls < 2 ? "Dữ" : "Bạn đăng nhập để xem nhé.")));
        Assert.Equal("Bạn đăng nhập để xem nhé.", await Make(handler).AnswerAsync("q", "k", CancellationToken.None));
        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task ReturnsNullWhenAnswerStaysCutOff()
    {
        var handler = new FakeHandler(_ => Json(HttpStatusCode.OK, Reply("Dữ")));
        Assert.Null(await Make(handler).AnswerAsync("q", "k", CancellationToken.None));
    }

    [Theory]
    [InlineData("The fee is 75.000đ.", "en", true)]
    [InlineData("Dạ, xe ô tô gửi 10 giờ có tổng tiền là 75.000đ nhé bạn.", "en", false)]
    [InlineData("料金は75.000đです。", "ja", true)]
    [InlineData("Dạ, chuyện thời tiết thì mình không hỗ trợ được ạ.", "ja", false)]
    public async Task RejectsAnswersInTheWrongLanguage(string raw, string language, bool accepted)
    {
        var handler = new FakeHandler(_ => Json(HttpStatusCode.OK, Reply(raw)));
        var result = await Make(handler).AnswerAsync("q", "k", CancellationToken.None, language);
        Assert.Equal(accepted ? raw : null, result);
    }

    [Fact]
    public async Task SendsConversationContextWithTheQuestion()
    {
        var handler = new FakeHandler(_ => Json(HttpStatusCode.OK, Reply("Ok.")));
        await Make(handler).AnswerAsync("z giờ làm sao", "k", CancellationToken.None, "vi", "Khách: mất thẻ năm\n");
        Assert.Contains("Khách: mất thẻ năm", handler.DecodedText, StringComparison.Ordinal);
        Assert.Contains("z giờ làm sao", handler.DecodedText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task JoinsAllPartsAndSkipsThoughts()
    {
        const string body = "{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"suy nghĩ\",\"thought\":true},{\"text\":\"Mở cửa \"},{\"text\":\"24/7.\"}]}}]}";
        var handler = new FakeHandler(_ => Json(HttpStatusCode.OK, body));
        Assert.Equal("Mở cửa 24/7.", await Make(handler).AnswerAsync("q", "k", CancellationToken.None));
    }

    [Theory]
    [InlineData("Chào bạn, phí là 25.000đ mỗi ngày. Bạn cần mình hỗ trợ gì thêm không?", "Phí là 25.000đ mỗi ngày.")]
    [InlineData("Phí là 25.000đ. Vui lòng gọi 0961934724 để được hỗ trợ chi", "Phí là 25.000đ.")]
    [InlineData("Xe máy: 25.000đ", "Xe máy: 25.000đ")]
    [InlineData("Bạn cần hỗ trợ gì liên quan đến bãi giữ xe ạ?", "Bạn cần hỗ trợ gì liên quan đến bãi giữ xe ạ?")]
    [InlineData("24時間営業です。駐輪場に関して", "24時間営業です。")]
    public void CleanDropsGreetingCutTailAndExtraQuestion(string raw, string expected)
        => Assert.Equal(expected, ChatAnswerText.Clean(raw, 700));

    [Fact]
    public void PriceByDurationMatchesPricingEngine()
    {
        var price = new SmartPS.Web.Application.Features.Public.PublicPrice(1, "Xe ô tô", 25000m, 100000m, 0m, 0m, 0m, 15, 0m);
        var text = ChatbotService.PriceByDuration([price]);
        var policy = new SmartPS.Services.Pricing.PricingPolicy { BlockHours = 4, Block4hPrice = 25000m, DailyPrice = 100000m, GracePeriodMinutes = 15 };
        Assert.Contains("trên 8 giờ đến 12 giờ: 75.000đ; trên 12 giờ đến 24 giờ: 100.000đ; đủ 2 ngày: 200.000đ", text, StringComparison.Ordinal);
        var entry = new DateTime(2026, 12, 1, 1, 0, 0, DateTimeKind.Utc);
        decimal Fee(double hours) => new SmartPS.Services.Pricing.PricingEngine()
            .Calculate(new SmartPS.Services.Pricing.PricingRequest { Policy = policy, EntryUtc = entry, ExitUtc = entry.AddHours(hours) }).Total;
        Assert.Equal(75000m, Fee(10));
        Assert.Equal(100000m, Fee(13));
        Assert.Equal(200000m, Fee(48));
    }

    [Theory]
    [InlineData("còn chỗ k", false)]
    [InlineData("con cho oto ko", true)]
    [InlineData("khu a còn chỗ ko", true)]
    public void SpecificAvailabilityQuestionIsRecognised(string message, bool expected)
        => Assert.Equal(expected, ChatbotService.IsSpecificAvailabilityQuestion(message));

    [Theory]
    [InlineData("đki xe cho vợ đc hong", true)]
    [InlineData("đăng ký vé tháng", false)]
    public void ConditionalQuestionUnderstandsSlang(string message, bool expected)
        => Assert.Equal(expected, ChatbotService.IsConditionalQuestion(message));

    [Fact]
    public async Task PropagatesCancellationFromCaller()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        var handler = new FakeHandler(_ => Json(HttpStatusCode.OK, Reply("x")));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Make(handler).AnswerAsync("q", "k", cts.Token));
    }

    [Fact]
    public void EnabledOnlyWhenKeyPresent()
    {
        Assert.False(new GeminiOptions().Enabled);
        Assert.False(new GeminiOptions { ApiKey = "  " }.Enabled);
        Assert.True(new GeminiOptions { ApiKey = Key }.Enabled);
    }
}

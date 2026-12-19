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
        var handler = new FakeHandler(_ => Json(HttpStatusCode.OK, Reply("  Xin chào  ")));
        var result = await Make(handler).AnswerAsync("câu hỏi", "tài liệu", CancellationToken.None);
        Assert.Equal("Xin chào", result);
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
        Assert.Contains("Bạn cần hỗ trợ gì liên quan đến bãi giữ xe ạ?", handler.DecodedText, StringComparison.Ordinal);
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
        var handler = new FakeHandler(_ => ++calls < 2 ? Json(HttpStatusCode.TooManyRequests, "{}") : Json(HttpStatusCode.OK, Reply("xong")));
        var result = await Make(handler).AnswerAsync("q", "k", CancellationToken.None);
        Assert.Equal("xong", result);
        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task ReusesCachedAnswerForSameQuestion()
    {
        var handler = new FakeHandler(_ => Json(HttpStatusCode.OK, Reply("một lần")));
        var client = Make(handler, new GeminiOptions { ApiKey = Key, CacheMinutes = 5 });
        var question = "câu hỏi riêng cho test bộ nhớ " + Guid.NewGuid();
        Assert.Equal("một lần", await client.AnswerAsync(question, "k", CancellationToken.None));
        Assert.Equal("một lần", await client.AnswerAsync(question, "k", CancellationToken.None));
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
        var handler = new FakeHandler(_ => Json(HttpStatusCode.OK, Reply(new string('a', 5000))));
        var result = await Make(handler).AnswerAsync("q", "k", CancellationToken.None);
        Assert.Equal(700, result!.Length);
    }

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

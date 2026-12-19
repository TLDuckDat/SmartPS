using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http.HttpResults;
using SmartPS.Web.Api.Http;
using SmartPS.Web.Api.Security;
using SmartPS.Web.Application.Features.Chatbot;

namespace SmartPS.Web.Api.Endpoints;

/// <summary>
/// Chatbot theo kịch bản (/api/v1/chatbot). Công khai: khách chưa đăng nhập chỉ nhận câu trả lời chung; khi có phiên khách
/// hợp lệ, <c>accountId</c> lấy từ phiên (không bao giờ từ nội dung chat) nên bot chỉ đọc dữ liệu của chính người hỏi.
/// </summary>
internal static partial class ChatbotEndpoints
{
    public static RouteGroupBuilder MapChatbotEndpoints(this RouteGroupBuilder api)
    {
        api.MapPost("/chatbot/ask", async Task<Results<Ok<ChatReply>, ProblemHttpResult>> (
                AskChatbotQuery request, HttpContext context, RequestValidator validator, ChatbotService chatbot,
                ILoggerFactory loggers, CancellationToken ct) =>
            {
                if (await validator.ValidateAsync(request, ct) is { } invalid)
                {
                    return invalid;
                }

                int? accountId = null;
                if (await context.AuthenticateAsync(AuthSchemes.Customer) is { Succeeded: true } customer
                    && CustomerPrincipal.TryGetAccountId(customer.Principal, out var id))
                {
                    accountId = id;
                }

                var reply = await chatbot.AskAsync(accountId, request, ct);

                // Nhật ký câu hỏi + ý định để biết cư dân hỏi gì nhiều; số điện thoại, biển số đã được che
                Log(loggers.CreateLogger("Chatbot"), reply.Intent, accountId, request.Message);
                return TypedResults.Ok(reply);
            })
            .WithName("AskChatbot").AllowAnonymous().RequireRateLimiting(RateLimitPolicies.Chat)
            .WithSummary("Ask the scripted chatbot; personal answers only for the signed-in customer.");
        return api;
    }

    private static void Log(ILogger logger, string intent, int? accountId, string message)
    {
        var signedIn = accountId is not null;
        var masked = ChatLogMasker.Mask(message);
        LogAsked(logger, intent, signedIn, masked);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Chatbot intent {Intent} signedIn={SignedIn}: {Question}")]
    private static partial void LogAsked(ILogger logger, string intent, bool signedIn, string question);
}

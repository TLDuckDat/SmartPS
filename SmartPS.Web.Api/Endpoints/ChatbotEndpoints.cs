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

                // Nhật ký câu hỏi được chọn để biết cư dân hỏi gì nhiều (không có chữ tự gõ nên không lộ dữ liệu cá nhân)
                Log(loggers.CreateLogger("Chatbot"), reply.Intent, accountId);
                return TypedResults.Ok(reply);
            })
            .WithName("AskChatbot").AllowAnonymous().RequireRateLimiting(RateLimitPolicies.Chat)
            .WithSummary("Answer a question picked from the menu; personal answers only for the signed-in customer.");

        api.MapGet("/chatbot/menu", () => TypedResults.Ok(ChatbotMenu.Categories))
            .WithName("GetChatbotMenu").AllowAnonymous().RequireRateLimiting(RateLimitPolicies.Chat)
            .WithSummary("The fixed list of questions a visitor can pick from.");
        return api;
    }

    private static void Log(ILogger logger, string intent, int? accountId) => LogAsked(logger, intent, accountId is not null);

    [LoggerMessage(Level = LogLevel.Information, Message = "Chatbot intent {Intent} signedIn={SignedIn}")]
    private static partial void LogAsked(ILogger logger, string intent, bool signedIn);
}

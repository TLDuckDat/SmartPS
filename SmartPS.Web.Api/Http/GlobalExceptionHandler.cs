using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using SmartPS.Services.Authorization;

namespace SmartPS.Web.Api.Http;

/// <summary>
/// Lỗi không bắt được trả ProblemDetails chung chung (SEC-66): không lộ stack trace, câu SQL hay đường dẫn;
/// chi tiết chỉ ghi vào log kèm traceId để tra cứu.
/// </summary>
internal sealed partial class GlobalExceptionHandler(IProblemDetailsService problemDetails, ILogger<GlobalExceptionHandler> logger)
    : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var (status, code, title) = exception switch
        {
            // Guard của Core đã ghi ACCESS_DENIED vào nhật ký kiểm toán
            PermissionDeniedException => (StatusCodes.Status403Forbidden, "Security.Forbidden", "You do not have permission to perform this action."),
            // Body/JSON hỏng hoặc tham số sai kiểu: lỗi của client, không phải lỗi máy chủ
            BadHttpRequestException bad => (bad.StatusCode, "Request.Malformed", "The request could not be read."),
            OperationCanceledException when httpContext.RequestAborted.IsCancellationRequested
                => (StatusCodes.Status499ClientClosedRequest, "Request.Cancelled", "The request was cancelled."),
            _ => (StatusCodes.Status500InternalServerError, "Server.Unexpected", "An unexpected error occurred."),
        };

        if (status == StatusCodes.Status500InternalServerError)
        {
            LogUnhandled(logger, exception, httpContext.TraceIdentifier);
        }

        httpContext.Response.StatusCode = status;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = new ProblemDetails
            {
                Status = status,
                Title = title,
                Extensions = { ["code"] = code },
            },
        });
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled exception (traceId {TraceId})")]
    private static partial void LogUnhandled(ILogger logger, Exception exception, string traceId);
}

using Microsoft.AspNetCore.Http.HttpResults;
using SmartPS.Web.Application.Common.Results;

namespace SmartPS.Web.Api.Http;

/// <summary>Ánh xạ <see cref="Error"/> của use case sang ProblemDetails (RFC 9457) với mã lỗi ổn định trong "code".</summary>
internal static class ResultHttpExtensions
{
    public static ProblemHttpResult ToProblem(this Error error)
    {
        ArgumentNullException.ThrowIfNull(error);

        var extensions = new Dictionary<string, object?> { ["code"] = error.Code };
        if (error.Fields is { Count: > 0 })
        {
            extensions["errors"] = error.Fields;
        }

        return TypedResults.Problem(title: error.Message, detail: error.Detail, statusCode: StatusCode(error.Type), extensions: extensions);
    }

    public static int StatusCode(ErrorType type) => type switch
    {
        ErrorType.Validation => StatusCodes.Status400BadRequest,
        ErrorType.Unauthorized => StatusCodes.Status401Unauthorized,
        ErrorType.Forbidden => StatusCodes.Status403Forbidden,
        ErrorType.NotFound => StatusCodes.Status404NotFound,
        ErrorType.Conflict => StatusCodes.Status409Conflict,
        ErrorType.Locked => StatusCodes.Status423Locked,
        _ => StatusCodes.Status500InternalServerError,
    };
}

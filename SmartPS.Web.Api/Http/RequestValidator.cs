using FluentValidation;
using Microsoft.AspNetCore.Http.HttpResults;

namespace SmartPS.Web.Api.Http;

/// <summary>Chạy validator FluentValidation của lệnh trước khi gọi handler (SEC-37).</summary>
internal sealed class RequestValidator(IServiceProvider services)
{
    /// <summary>Trả ProblemDetails 400 khi không hợp lệ, null khi hợp lệ (hoặc lệnh không có validator).</summary>
    public async Task<ProblemHttpResult?> ValidateAsync<T>(T request, CancellationToken ct)
    {
        var validator = services.GetService<IValidator<T>>();
        if (validator is null)
        {
            return null;
        }

        var result = await validator.ValidateAsync(request, ct);
        if (result.IsValid)
        {
            return null;
        }

        var errors = result.Errors
            .GroupBy(e => string.IsNullOrEmpty(e.PropertyName) ? "request" : ToCamelCase(e.PropertyName))
            .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorCode).Distinct(StringComparer.Ordinal).ToArray());

        return TypedResults.Problem(
            title: "The request is not valid.",
            statusCode: StatusCodes.Status400BadRequest,
            extensions: new Dictionary<string, object?> { ["code"] = "Validation", ["errors"] = errors });
    }

    private static string ToCamelCase(string name) => name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name[1..];
}

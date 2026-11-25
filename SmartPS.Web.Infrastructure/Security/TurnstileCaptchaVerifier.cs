using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SmartPS.Web.Application.Abstractions;

namespace SmartPS.Web.Infrastructure.Security;

/// <summary>Cấu hình "Captcha": khoá bí mật Turnstile để ở secrets (SEC-61).</summary>
public sealed class CaptchaOptions
{
    public const string SectionName = "Captcha";

    /// <summary>false chỉ dùng khi phát triển/test – production phải bật.</summary>
    public bool Enabled { get; set; }

    /// <summary>Khoá công khai – trả cho trình duyệt để hiện widget.</summary>
    public string? SiteKey { get; set; }

    public string? SecretKey { get; set; }
}

/// <summary>Xác minh token Cloudflare Turnstile phía server (siteverify) – SECURITY.md §4.6.</summary>
internal sealed partial class TurnstileCaptchaVerifier(
    HttpClient http, IOptions<CaptchaOptions> options, ILogger<TurnstileCaptchaVerifier> logger) : ICaptchaVerifier
{
    public const string HttpClientName = "Turnstile";

    public async Task<bool> VerifyAsync(string? token, string? remoteIp, CancellationToken cancellationToken)
    {
        if (!options.Value.Enabled)
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(token) || token.Length > 4096 || string.IsNullOrEmpty(options.Value.SecretKey))
        {
            return false;
        }

        var form = new Dictionary<string, string> { ["secret"] = options.Value.SecretKey, ["response"] = token };
        if (!string.IsNullOrEmpty(remoteIp))
        {
            form["remoteip"] = remoteIp;
        }

        try
        {
            using var content = new FormUrlEncodedContent(form);
            using var response = await http.PostAsync(new Uri("turnstile/v0/siteverify", UriKind.Relative), content, cancellationToken);
            var result = await response.Content.ReadFromJsonAsync<SiteVerifyResponse>(cancellationToken);
            return result?.Success == true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            LogUnavailable(logger, ex.GetType().Name);
            return false;
        }
    }

    private sealed record SiteVerifyResponse([property: JsonPropertyName("success")] bool Success);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Turnstile verification unavailable ({ErrorType}); request refused.")]
    private static partial void LogUnavailable(ILogger logger, string errorType);
}

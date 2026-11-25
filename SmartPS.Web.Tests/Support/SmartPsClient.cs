using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;

namespace SmartPS.Web.Tests.Support;

/// <summary>
/// Trình duyệt giả: giữ cookie như trình duyệt (HTTPS, Secure, SameSite) và gửi header X-XSRF-TOKEN đọc từ cookie
/// giống interceptor XSRF của Angular.
/// </summary>
public sealed class SmartPsClient : IDisposable
{
    public static readonly Uri BaseAddress = new("https://localhost/");

    private readonly HttpClient _http;

    public SmartPsClient(WebAppFactory factory)
    {
        _http = factory.CreateDefaultClient(BaseAddress, new CookieContainerHandler(Cookies));
    }

    public CookieContainer Cookies { get; } = new();

    public bool SendXsrfHeader { get; set; } = true;

    public string? XsrfToken => Cookies.GetCookies(BaseAddress)["__Host-XSRF-TOKEN"]?.Value;

    public Task<HttpResponseMessage> GetAsync(string path) => _http.GetAsync(new Uri(path, UriKind.Relative));

    public Task<HttpResponseMessage> PostAsync(string path, object? body = null) => SendJsonAsync(HttpMethod.Post, path, body);

    public Task<HttpResponseMessage> SendJsonAsync(HttpMethod method, string path, object? body = null)
        => SendContentAsync(method, path, JsonContent.Create(body ?? new { }));

    /// <summary>Gửi nội dung bất kỳ (JSON, multipart…) kèm header XSRF như Angular.</summary>
    public async Task<HttpResponseMessage> SendContentAsync(HttpMethod method, string path, HttpContent content)
    {
        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative))
        {
            Content = content,
        };

        if (SendXsrfHeader && XsrfToken is { } token)
        {
            request.Headers.Add("X-XSRF-TOKEN", token);
        }

        return await _http.SendAsync(request);
    }

    /// <summary>Mở trang: lấy phiên hiện tại và token XSRF như Angular làm khi khởi động.</summary>
    public async Task<JsonElement> GetSessionAsync()
    {
        using var response = await GetAsync("/api/v1/auth/session");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    public void Dispose() => _http.Dispose();
}

public static class HttpResponseExtensions
{
    public static async Task<JsonElement> JsonAsync(this HttpResponseMessage response)
        => await response.Content.ReadFromJsonAsync<JsonElement>();

    public static async Task<string?> ProblemCodeAsync(this HttpResponseMessage response)
    {
        var json = await response.JsonAsync();
        return json.TryGetProperty("code", out var code) ? code.GetString() : null;
    }
}

using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SmartPS.DTOs.Payment;
using SmartPS.Models.Payment;
using SmartPS.Services.Payment;
using SmartPS.Services.Payment.Webhook;

namespace SmartPS.Tests.Unit;

/// <summary>
/// Máy chủ nhận webhook thanh toán chạy cục bộ (cổng loopback ngẫu nhiên, không ra mạng): kiểm tra sức khoẻ, đường dẫn,
/// truyền chữ ký / nhà cung cấp, mã trạng thái do dịch vụ quyết định, lỗi nội bộ và dừng/khởi động lại.
/// </summary>
[Collection(GlobalStateCollection.Name)]
public class PaymentWebhookServerTests : IAsyncLifetime
{
    private sealed class WebhookStub : IPaymentService
    {
        public List<(string Payload, string? Signature, string Provider)> Calls { get; } = new();
        public WebhookProcessResult Result { get; set; } = new() { Accepted = true, PaymentPaid = true, HttpStatusCode = 200, Message = "ok" };
        public Exception? Failure { get; set; }

        public Task<WebhookProcessResult> ProcessWebhookAsync(string rawPayload, string? signature, string provider, CancellationToken cancellationToken = default)
        {
            Calls.Add((rawPayload, signature, provider));
            return Failure is null ? Task.FromResult(Result) : Task.FromException<WebhookProcessResult>(Failure);
        }

        public Task<PaymentCreationResult> CreatePaymentAsync(CreatePaymentRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PaymentStatusResult> GetPaymentStatusAsync(int paymentId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PaymentStatusResult> RefreshFromGatewayAsync(int paymentId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PaymentStatusResult> CancelPaymentAsync(int paymentId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PaymentStatusResult> ConfirmPaymentReceivedAsync(int paymentId, int actorUserId = 0, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PaymentStatusResult> ConfirmManualRefundAsync(int paymentId, string? reason = null, int actorUserId = 0, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<List<PaymentHistoryItem>> GetPaymentHistoryAsync(PaymentHistoryFilterRequest? filter = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PaymentDetailsResult?> GetPaymentDetailsAsync(int paymentId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private readonly WebhookStub _payments = new();
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private PaymentWebhookServer _server = null!;
    private string _baseUrl = null!;

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private PaymentWebhookServer NewServer(string prefix)
    {
        var services = new ServiceCollection().AddSingleton<IPaymentService>(_payments).BuildServiceProvider();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["PaymentWebhook:Prefix"] = prefix })
            .Build();
        return new PaymentWebhookServer(services, config);
    }

    public async ValueTask InitializeAsync()
    {
        var port = FreePort();
        _baseUrl = $"http://localhost:{port}";
        _server = NewServer(_baseUrl + "/");
        await _server.StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        _http.Dispose();
        await _server.StopAsync();
    }

    private Task<HttpResponseMessage> PostAsync(string path, string body, Action<HttpRequestMessage>? configure = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, _baseUrl + path)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        configure?.Invoke(request);
        return _http.SendAsync(request);
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }

    // ---- configuration ------------------------------------------------------------------------------------------

    [Fact]
    public void Constructor_rejects_null_dependencies()
    {
        var config = new ConfigurationBuilder().Build();
        Assert.Throws<ArgumentNullException>(() => new PaymentWebhookServer(null!, config));
        Assert.ThrowsAny<Exception>(() => new PaymentWebhookServer(new ServiceCollection().BuildServiceProvider(), null!));
    }

    [Theory]
    [InlineData("http://localhost:5005", "http://localhost:5005/")]
    [InlineData("http://localhost:5005/", "http://localhost:5005/")]
    public void Prefix_always_ends_with_a_slash(string configured, string expected)
    {
        var server = NewServer(configured);
        Assert.Equal(expected, server.ListeningUrl);
        Assert.False(server.IsRunning);
    }

    [Fact]
    public void Prefix_falls_back_to_payos_setting_then_to_the_default()
    {
        var services = new ServiceCollection().BuildServiceProvider();
        var payos = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["PayOS:WebhookPrefix"] = "http://localhost:6001" }).Build();
        var primary = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["PayOS:WebhookPrefix"] = "http://localhost:6001",
                ["PaymentWebhook:Prefix"] = "http://localhost:6002/"
            }).Build();

        Assert.Equal("http://localhost:6001/", new PaymentWebhookServer(services, payos).ListeningUrl);
        Assert.Equal("http://localhost:6002/", new PaymentWebhookServer(services, primary).ListeningUrl);
        Assert.Equal("http://localhost:5005/", new PaymentWebhookServer(services, new ConfigurationBuilder().Build()).ListeningUrl);
    }

    // ---- lifecycle ----------------------------------------------------------------------------------------------

    [Fact]
    public async Task Started_server_reports_running_and_stop_closes_the_port()
    {
        Assert.True(_server.IsRunning);

        await _server.StopAsync();

        Assert.False(_server.IsRunning);
        await Assert.ThrowsAnyAsync<HttpRequestException>(() => _http.GetAsync(_baseUrl + "/health"));
    }

    [Fact]
    public async Task Starting_twice_keeps_a_single_running_listener()
    {
        await _server.StartAsync();

        Assert.True(_server.IsRunning);
        using var response = await _http.GetAsync(_baseUrl + "/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Stop_without_start_is_harmless()
    {
        var idle = NewServer("http://localhost:6010/");
        await idle.StopAsync();
        Assert.False(idle.IsRunning);
    }

    [Fact]
    public async Task Server_can_be_started_again_after_stopping()
    {
        await _server.StopAsync();

        await _server.StartAsync();

        Assert.True(_server.IsRunning);
        using var response = await _http.GetAsync(_baseUrl + "/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Port_already_in_use_does_not_throw_and_second_server_is_not_running()
    {
        var second = NewServer(_baseUrl + "/");

        await second.StartAsync();

        Assert.False(second.IsRunning);
        Assert.True(_server.IsRunning);
    }

    // ---- health & routing ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData("/health")]
    [InlineData("/api/payment/health")]
    [InlineData("/health/")]
    public async Task Health_endpoints_answer_healthy_json(string path)
    {
        using var response = await _http.GetAsync(_baseUrl + path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("application/json", response.Content.Headers.ContentType!.ToString());
        var json = await JsonAsync(response);
        Assert.Equal("healthy", json.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Unknown_path_is_404_with_the_path_echoed()
    {
        using var response = await _http.GetAsync(_baseUrl + "/nope");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("/nope", (await JsonAsync(response)).GetProperty("path").GetString());
    }

    [Fact]
    public async Task Webhook_path_does_not_accept_get_and_health_path_does_not_accept_post()
    {
        using var get = await _http.GetAsync(_baseUrl + "/api/payment/webhook");
        using var post = await PostAsync("/health", "{}");

        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
        Assert.Empty(_payments.Calls);
    }

    // ---- webhook ------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("/api/payment/webhook")]
    [InlineData("/payos/webhook")]
    [InlineData("/webhook")]
    [InlineData("/webhook/")]
    public async Task Webhook_paths_forward_the_raw_payload_to_the_payment_service(string path)
    {
        const string Body = "{\"orderCode\":123,\"amount\":5000}";

        using var response = await PostAsync(path, Body);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var call = Assert.Single(_payments.Calls);
        Assert.Equal(Body, call.Payload);
        Assert.Null(call.Signature);
        Assert.Equal("PayOS", call.Provider);
        var json = await JsonAsync(response);
        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.True(json.GetProperty("paymentPaid").GetBoolean());
        Assert.Equal("ok", json.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Signature_header_takes_precedence_over_alternative_header_and_query()
    {
        using var response = await PostAsync("/webhook?signature=fromquery&provider=QueryProv", "{}", r =>
        {
            r.Headers.Add("x-signature", "fromheader");
            r.Headers.Add("signature", "fromsig");
            r.Headers.Add("x-provider", "HeaderProv");
        });

        var call = Assert.Single(_payments.Calls);
        Assert.Equal("fromheader", call.Signature);
        Assert.Equal("HeaderProv", call.Provider);
    }

    [Fact]
    public async Task Signature_and_provider_can_come_from_the_query_string()
    {
        using var response = await PostAsync("/webhook?signature=abc123&provider=Other", "{}");

        var call = Assert.Single(_payments.Calls);
        Assert.Equal("abc123", call.Signature);
        Assert.Equal("Other", call.Provider);
    }

    [Fact]
    public async Task Alternative_signature_header_is_used_when_the_primary_one_is_absent()
    {
        using var response = await PostAsync("/webhook", "{}", r => r.Headers.Add("signature", "fromsig"));

        Assert.Equal("fromsig", Assert.Single(_payments.Calls).Signature);
    }

    [Fact]
    public async Task Status_code_and_flags_come_from_the_service_result()
    {
        _payments.Result = new WebhookProcessResult { Accepted = false, IsDuplicate = false, HttpStatusCode = 401, Message = "chữ ký sai" };

        using var response = await PostAsync("/webhook", "{}");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var json = await JsonAsync(response);
        Assert.False(json.GetProperty("success").GetBoolean());
        Assert.False(json.GetProperty("accepted").GetBoolean());
        Assert.Equal("chữ ký sai", json.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Duplicate_webhook_is_reported_as_duplicate()
    {
        _payments.Result = new WebhookProcessResult { Accepted = true, IsDuplicate = true, HttpStatusCode = 200, Message = "dup" };

        using var response = await PostAsync("/webhook", "{}");

        Assert.True((await JsonAsync(response)).GetProperty("isDuplicate").GetBoolean());
    }

    [Fact]
    public async Task Unhandled_service_exception_gives_500_without_leaking_details()
    {
        _payments.Failure = new InvalidOperationException("SECRET-DETAIL connection string");

        using var response = await PostAsync("/webhook", "{}");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("SECRET-DETAIL", text);
        Assert.False(JsonDocument.Parse(text).RootElement.GetProperty("success").GetBoolean());
    }

    [Fact]
    public async Task Server_keeps_serving_after_a_failed_request()
    {
        _payments.Failure = new InvalidOperationException("boom");
        using var failed = await PostAsync("/webhook", "{}");
        _payments.Failure = null;

        using var ok = await PostAsync("/webhook", "{\"n\":1}");

        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
    }

    [Fact]
    public async Task Vietnamese_utf8_payload_arrives_intact()
    {
        const string Body = "{\"description\":\"Thanh toán vé tháng cho xe\"}";

        using var response = await PostAsync("/webhook", Body);

        Assert.Equal(Body, Assert.Single(_payments.Calls).Payload);
    }
}

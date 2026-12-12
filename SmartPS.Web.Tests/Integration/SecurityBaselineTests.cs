using System.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using SmartPS.Web.Tests.Support;

namespace SmartPS.Web.Tests.Integration;

/// <summary>Kiểm tra nền tảng bảo mật của host (SECURITY.md §10).</summary>
[Trait("Category", "Integration")]
public sealed class SecurityBaselineTests(WebAppFactory factory) : IClassFixture<WebAppFactory>
{
    [Fact]
    public void T_SEC_01_every_api_endpoint_declares_authorization_or_anonymous_access()
    {
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText?.StartsWith("/api/", StringComparison.OrdinalIgnoreCase) == true)
            .ToList();

        endpoints.ShouldNotBeEmpty();
        var undeclared = endpoints
            .Where(e => e.Metadata.GetMetadata<IAuthorizeData>() is null && e.Metadata.GetMetadata<IAllowAnonymous>() is null)
            .Select(e => e.RoutePattern.RawText)
            .ToList();

        undeclared.ShouldBeEmpty();
    }

    [Fact]
    public async Task T_SEC_03_admin_area_requires_a_staff_session()
    {
        using var client = factory.CreateSmartPsClient();

        using var response = await client.GetAsync("/api/v1/admin/me");

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/api/v1/auth/session")]
    public async Task T_SEC_10_security_headers_are_present(string path)
    {
        using var client = factory.CreateSmartPsClient();

        using var response = await client.GetAsync(path);

        response.Headers.GetValues("X-Content-Type-Options").ShouldContain("nosniff");
        response.Headers.GetValues("X-Frame-Options").ShouldContain("DENY");
        response.Headers.GetValues("Content-Security-Policy").Single().ShouldContain("frame-ancestors 'none'");
        response.Headers.GetValues("Strict-Transport-Security").ShouldNotBeEmpty();
        response.Headers.Contains("Server").ShouldBeFalse();
    }

    [Fact]
    public async Task Api_responses_are_not_cached()
    {
        using var client = factory.CreateSmartPsClient();

        using var response = await client.GetAsync("/api/v1/auth/session");

        response.Headers.CacheControl!.NoStore.ShouldBeTrue();
    }

    [Fact]
    public async Task Health_live_supports_head_requests_for_uptime_monitors()
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Head, new Uri("/health/live", UriKind.Relative));

        using var response = await client.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.GetValues("X-Content-Type-Options").ShouldContain("nosniff");
    }

    [Fact]
    public async Task Unknown_api_route_returns_404_not_the_spa()
    {
        using var client = factory.CreateSmartPsClient();

        using var response = await client.GetAsync("/api/v1/does-not-exist");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task SignalR_operations_hub_requires_staff_authentication()
    {
        using var anonymous = factory.CreateSmartPsClient();
        using var response = await anonymous.PostAsync("/hubs/operations/negotiate?negotiateVersion=1");

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task T_SEC_13_validation_errors_do_not_leak_internals()
    {
        using var client = factory.CreateSmartPsClient();
        await client.GetSessionAsync();

        using var response = await client.PostAsync("/api/v1/auth/staff/login", new { Username = "", Password = "" });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var body = await response.Content.ReadAsStringAsync();
        body.ShouldNotContain("Exception");
        body.ShouldNotContain("   at ");
        (await response.ProblemCodeAsync()).ShouldBe("Validation");
    }
}

/// <summary>Host có giới hạn đăng nhập thấp để kiểm tra rate limit.</summary>
public sealed class LowRateLimitWebAppFactory : WebAppFactory
{
    protected override IReadOnlyDictionary<string, string?> ExtraSettings { get; } =
        new Dictionary<string, string?>
        {
            ["WebSecurity:LoginPermitPerMinute"] = "2",
            ["WebSecurity:SessionActionPermitPerMinute"] = "2",
        };
}

[Trait("Category", "Integration")]
public sealed class RateLimitTests(LowRateLimitWebAppFactory factory) : IClassFixture<LowRateLimitWebAppFactory>
{
    [Fact]
    public async Task T_SEC_11_too_many_sign_in_attempts_get_429_with_retry_after()
    {
        using var client = factory.CreateSmartPsClient();
        await client.GetSessionAsync();

        for (var i = 0; i < 2; i++)
        {
            using var allowed = await client.PostAsync("/api/v1/auth/staff/login", new { Username = "someone", Password = "Whatever-123" });
            allowed.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        using var limited = await client.PostAsync("/api/v1/auth/staff/login", new { Username = "someone", Password = "Whatever-123" });

        limited.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        limited.Headers.RetryAfter.ShouldNotBeNull();
    }

    [Fact]
    public async Task Logout_all_uses_dedicated_session_action_rate_limit_not_shared_with_auth()
    {
        // Tạo host riêng có giới hạn Auth thấp (LoginPermitPerMinute = 2) để kiểm chứng logout-all dùng bucket tài khoản riêng.
        await using var customerFactory = new LowRateLimitWebAppFactory();
        await customerFactory.InitializeAsync();
        using var client = await CustomerSession.RegisterAndSignInAsync(
            customerFactory, CustomerSession.UniqueEmail(), CustomerSession.UniquePhone());

        // Đốt hết hạn mức Auth (LoginPermitPerMinute = 2; bước verify khi đăng ký đã dùng 1 lượt)
        using (var probe = customerFactory.CreateSmartPsClient())
        {
            await probe.GetSessionAsync();
            HttpStatusCode lastStatus = HttpStatusCode.OK;
            for (var i = 0; i < 3; i++)
            {
                using var attempt = await probe.PostAsync("/api/v1/auth/staff/login", new { Username = "probe", Password = "Wrong-Password-1" });
                lastStatus = attempt.StatusCode;
                if (lastStatus == HttpStatusCode.TooManyRequests)
                {
                    break;
                }
            }

            lastStatus.ShouldBe(HttpStatusCode.TooManyRequests);
        }

        // Dù bucket Auth theo IP đã cạn, khách đã đăng nhập vẫn gọi được logout-all (không bị 429 oan)
        using var revoke = await client.PostAsync("/api/v1/auth/customer/logout-all");
        revoke.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }
}

/// <summary>
/// Host cấu hình như production phía sau Cloudflare Tunnel: mọi kết nối đến từ cloudflared trên 127.0.0.1 qua http.
/// </summary>
public sealed class CloudflareWebAppFactory : WebAppFactory
{
    protected override IReadOnlyDictionary<string, string?> ExtraSettings { get; } =
        new Dictionary<string, string?> { ["WebSecurity:BehindCloudflare"] = "true" };

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(services => services.AddTransient<IStartupFilter, LoopbackConnectionStartupFilter>());
    }

    /// <summary>TestServer không có IP kết nối; giả lập cloudflared kết nối từ localhost.</summary>
    private sealed class LoopbackConnectionStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                context.Connection.RemoteIpAddress = IPAddress.Loopback;
                return nextMiddleware(context);
            });
            next(app);
        };
    }
}

[Trait("Category", "Integration")]
public sealed class CloudflareOnlyTests(CloudflareWebAppFactory factory) : IClassFixture<CloudflareWebAppFactory>
{
    [Fact]
    public async Task T_SEC_18_requests_that_bypass_cloudflare_are_refused()
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://localhost") });

        using var response = await client.GetAsync(new Uri("/api/v1/auth/session", UriKind.Relative));

        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Requests_through_cloudflare_over_internal_http_get_secure_cookies_and_xsrf()
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://localhost") });
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/api/v1/auth/session", UriKind.Relative));
        request.Headers.Add("CF-Connecting-IP", "203.0.113.7");

        using var response = await client.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var cookies = response.Headers.GetValues("Set-Cookie").ToList();
        cookies.ShouldContain(c => c.StartsWith("__Host-XSRF-TOKEN=", StringComparison.Ordinal) && c.Contains("secure", StringComparison.OrdinalIgnoreCase));
        cookies.ShouldContain(c => c.StartsWith("__Host-smartps.af=", StringComparison.Ordinal) && c.Contains("httponly", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Health_check_from_the_server_itself_works_without_cloudflare()
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://localhost") });

        using var response = await client.GetAsync(new Uri("/health/ready", UriKind.Relative));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}

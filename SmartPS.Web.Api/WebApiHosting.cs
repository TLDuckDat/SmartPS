using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Timeouts;
using Scalar.AspNetCore;
using Serilog;
using SmartPS.Services.Authorization;
using SmartPS.Web.Api.Endpoints;
using SmartPS.Web.Api.Http;
using SmartPS.Web.Api.Realtime;
using SmartPS.Web.Api.Security;
using SmartPS.Web.Application;
using SmartPS.Web.Application.Features.Auth.Staff;
using SmartPS.Web.Infrastructure;

namespace SmartPS.Web.Api;

/// <summary>Tên chính sách timeout theo từng loại request.</summary>
internal static class RequestTimeoutPolicies
{
    /// <summary>Tải lên tệp đính kèm cần thêm thời gian để Microsoft Defender quét virus (tối đa 60 giây).</summary>
    public const string Upload = "upload";
}

/// <summary>Cấu hình service và pipeline HTTP của cổng web; Program.cs chỉ gọi hai hàm này.</summary>
internal static partial class WebApiHosting
{
    public static WebApplicationBuilder ConfigureSmartPsWeb(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        var configuration = builder.Configuration;

        builder.Host.UseWindowsService(o => o.ServiceName = "SmartPSWeb");
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.AddServerHeader = false;
            k.Limits.MaxRequestBodySize = 1 * 1024 * 1024;
        });

        ConfigureLogging(builder);

        services.AddOptions<WebSecurityOptions>()
            .Bind(configuration.GetSection(WebSecurityOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        var security = configuration.GetSection(WebSecurityOptions.SectionName).Get<WebSecurityOptions>() ?? new WebSecurityOptions();

        // Lõi nghiệp vụ: mỗi request một người dùng → các service phụ thuộc người dùng là Scoped
        services.AddSmartPsCore(configuration, ServiceLifetime.Scoped);
        services.AddScoped<ICurrentUserContext, CurrentUserContext>();
        services.AddWebApplication();
        services.AddSingleton(configuration.GetSection(SmartPS.Web.Application.Features.Chatbot.ChatbotContent.SectionName)
            .Get<SmartPS.Web.Application.Features.Chatbot.ChatbotContent>() ?? new SmartPS.Web.Application.Features.Chatbot.ChatbotContent());
        var gemini = configuration.GetSection(SmartPS.Web.Application.Features.Chatbot.GeminiOptions.SectionName)
            .Get<SmartPS.Web.Application.Features.Chatbot.GeminiOptions>() ?? new SmartPS.Web.Application.Features.Chatbot.GeminiOptions();
        services.AddSingleton(gemini);
        services.AddHttpClient<SmartPS.Web.Application.Features.Chatbot.IChatAiClient, SmartPS.Web.Application.Features.Chatbot.GeminiClient>();
        services.AddWebInfrastructure(configuration);
        // Công cụ sinh OpenAPI lúc build (GetDocument.Insider) chạy app không có cấu hình thật – không áp kiểm tra này
        var isOpenApiGeneration = System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider";
        if (builder.Environment.IsProduction() && !isOpenApiGeneration)
        {
            WebInfrastructureServiceCollectionExtensions.EnsureProductionSecurity(configuration);
        }

        services.AddSingleton(TimeProvider.System);
        services.AddMemoryCache();

        services.ConfigureHttpJsonOptions(o =>
        {
            // Enum dạng chuỗi theo đúng tên C# (PascalCase) – cùng quy ước với query string, nơi Minimal API so tên
            // enum có phân biệt hoa thường; số không được gửi dưới dạng chuỗi (kiểu TypeScript sinh ra chặt hơn)
            o.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
            o.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
        });
        services.AddProblemDetails(o => o.CustomizeProblemDetails = ctx =>
            ctx.ProblemDetails.Extensions["traceId"] = ctx.HttpContext.TraceIdentifier);
        services.AddExceptionHandler<GlobalExceptionHandler>();
        services.AddRequestTimeouts(o =>
        {
            o.DefaultPolicy = new RequestTimeoutPolicy { Timeout = TimeSpan.FromSeconds(30) };
            o.AddPolicy(RequestTimeoutPolicies.Upload, TimeSpan.FromSeconds(65));
        });
        services.AddOpenApi();

        AddAuthentication(services);
        AddAuthorization(services);
        services.AddAntiforgery(o =>
        {
            o.HeaderName = AuthSchemes.XsrfHeader;
            o.Cookie.Name = AuthSchemes.AntiforgeryCookie;
            o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            o.Cookie.SameSite = SameSiteMode.Strict;
            o.Cookie.HttpOnly = true;
            o.Cookie.Path = "/";
        });
        services.AddSmartPsRateLimiting(security);
        services.AddOutputCache();
        services.AddOptions<Jobs.JobOptions>().Bind(builder.Configuration.GetSection(Jobs.JobOptions.SectionName));
        services.AddHostedService<Jobs.PortalJobs>();
        services.AddHttpClient(SmartPS.Services.Currency.ExchangeRateClient.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(10));
        services.AddHostedService<Jobs.ExchangeRateJob>();
        services.AddSignalR();
        services.AddSingleton<OperationsHubTracker>();
        services.AddOptions<RealtimeOptions>().Bind(builder.Configuration.GetSection(RealtimeOptions.SectionName));
        services.AddHostedService<OperationsChangeMonitor>();

        services.AddScoped<RequestValidator>();
        services.AddScoped<XsrfTokens>();
        services.AddScoped<StaffSignInService>();
        services.AddScoped<StaffSessionValidator>();
        services.AddScoped<CustomerSessionValidator>();
        services.AddScoped<CustomerSignInService>();
        services.AddHttpContextAccessor();
        services.AddScoped<SmartPS.Web.Application.Abstractions.IRequestContext, HttpRequestContext>();
        services.AddScoped<AntiforgeryValidationFilter>();

        return builder;
    }

    public static WebApplication UseSmartPsWeb(this WebApplication app)
    {
        WebInfrastructureServiceCollectionExtensions.LoadStringCatalog(AppContext.BaseDirectory);

        app.UseMiddleware<CloudflareClientIpMiddleware>();
        app.UseExceptionHandler();
        app.UseStatusCodePages();
        app.UseMiddleware<SecurityHeadersMiddleware>();
        app.UseSerilogRequestLogging(o =>
            o.MessageTemplate = "HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed:0} ms");

        app.UseDefaultFiles();
        app.UseStaticFiles(new StaticFileOptions
        {
            OnPrepareResponse = ctx =>
            {
                var name = ctx.File.Name;
                if (name.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
                {
                    ctx.Context.Response.Headers.CacheControl = "no-cache";
                }
                else if (HashedBundleRegex().IsMatch(name))
                {
                    ctx.Context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
                }
            },
        });

        app.UseAuthentication();
        app.UseMiddleware<CurrentUserMiddleware>();
        // Sau xác thực để giới hạn theo tài khoản dùng được người dùng hiện tại; trước phân quyền để mọi request đều bị đếm
        app.UseRateLimiter();
        app.UseAuthorization();
        // Sau phân quyền theo khuyến nghị ASP.NET Core; chính sách mặc định chỉ cache GET công khai của người ẩn danh
        app.UseOutputCache();
        app.UseRequestTimeouts();

        if (app.Environment.IsDevelopment())
        {
            app.MapOpenApi().AllowAnonymous();
            app.MapScalarApiReference().AllowAnonymous();
        }

        var api = app.MapGroup("/api/v1").AddEndpointFilter<AntiforgeryValidationFilter>();
        api.MapAuthEndpoints();
        api.MapAdminEndpoints();
        api.MapCustomerEndpoints();
        api.MapChatbotEndpoints();
        api.MapRegistrationEndpoints();
        api.MapAdminCommandEndpoints();
        api.MapStaffAdminEndpoints();

        app.MapHealthEndpoints();
        app.MapPaymentWebhook();
        app.MapHub<OperationsHub>("/hubs/operations")
            .RequireAuthorization(Policies.AdminPortal)
            .DisableRequestTimeout();

        // Đường dẫn /api không tồn tại trả 404 JSON; mọi đường dẫn còn lại là route của Angular
        app.MapFallback("/api/{**rest}", () => TypedResults.NotFound()).AllowAnonymous();
        app.MapFallbackToFile("index.html").AllowAnonymous();

        return app;
    }

    private static void ConfigureLogging(WebApplicationBuilder builder)
    {
        var logDirectory = builder.Configuration["Web:LogPath"];
        if (string.IsNullOrWhiteSpace(logDirectory))
        {
            logDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SmartPS", "logs");
        }

        builder.Host.UseSerilog((context, logger) => logger
            .ReadFrom.Configuration(context.Configuration)
            .Enrich.FromLogContext()
            .WriteTo.Console(formatProvider: System.Globalization.CultureInfo.InvariantCulture)
            .WriteTo.File(
                Path.Combine(logDirectory, "web-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 90,
                formatProvider: System.Globalization.CultureInfo.InvariantCulture));
    }

    private static void AddAuthentication(IServiceCollection services)
    {
        services.AddAuthentication(AuthSchemes.Staff)
            .AddCookie(AuthSchemes.Staff, o =>
            {
                o.Cookie.Name = AuthSchemes.StaffCookie;
                o.Cookie.Path = "/";
                ConfigureCookie(o);
                o.ExpireTimeSpan = AuthSchemes.StaffIdleTimeout;
                o.SlidingExpiration = true;
                o.Events.OnValidatePrincipal = ctx =>
                    ctx.HttpContext.RequestServices.GetRequiredService<StaffSessionValidator>().ValidateAsync(ctx);
            })
            .AddCookie(AuthSchemes.Customer, o =>
            {
                o.Cookie.Name = AuthSchemes.CustomerCookie;
                o.Cookie.Path = "/";
                ConfigureCookie(o);
                o.ExpireTimeSpan = AuthSchemes.CustomerIdleTimeout;
                o.SlidingExpiration = true;
                o.Events.OnValidatePrincipal = ctx =>
                    ctx.HttpContext.RequestServices.GetRequiredService<CustomerSessionValidator>().ValidateAsync(ctx);
            })
            .AddCookie(AuthSchemes.StaffPending, o =>
            {
                o.Cookie.Name = AuthSchemes.StaffPendingCookie;
                o.Cookie.Path = AuthSchemes.StaffPendingCookiePath;
                ConfigureCookie(o);
                o.ExpireTimeSpan = AuthSchemes.StaffPendingLifetime;
                o.SlidingExpiration = false;
            });
    }

    /// <summary>Cookie chỉ gửi qua HTTPS, JavaScript không đọc được, không gửi kèm request từ site khác (SEC-02).</summary>
    private static void ConfigureCookie(CookieAuthenticationOptions o)
    {
        o.Cookie.HttpOnly = true;
        o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
        o.Cookie.SameSite = SameSiteMode.Strict;
        o.Cookie.IsEssential = true;

        // API trả 401/403 thay vì chuyển hướng tới trang đăng nhập (SEC-05)
        o.Events.OnRedirectToLogin = ctx =>
        {
            ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        };
        o.Events.OnRedirectToAccessDenied = ctx =>
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        };
    }

    private static void AddAuthorization(IServiceCollection services)
    {
        services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
        services.AddScoped<IAuthorizationHandler, PermissionAuthorizationHandler>();

        services.AddAuthorizationBuilder()
            // Mặc định từ chối: endpoint không khai báo gì phải có phiên nhân viên đầy đủ + quyền web (SEC-20)
            .SetFallbackPolicy(AdminPortalPolicy())
            .AddPolicy(Policies.AdminPortal, AdminPortalPolicy())
            .AddPolicy(Policies.StaffPasswordChange, p => p
                .AddAuthenticationSchemes(AuthSchemes.Staff, AuthSchemes.StaffPending)
                .RequireAuthenticatedUser()
                .RequireAssertion(ctx =>
                    ctx.User.Identities.Any(i => i is { IsAuthenticated: true, AuthenticationType: AuthSchemes.Staff })
                    || ctx.User.HasClaim(SmartPsClaims.Stage, nameof(StaffSignInStage.ChangePassword))))
            .AddPolicy(Policies.Customer, p => p.AddAuthenticationSchemes(AuthSchemes.Customer).RequireAuthenticatedUser())
            .AddPolicy(Policies.PendingSetupMfa, PendingStage(StaffSignInStage.SetupMfa))
            .AddPolicy(Policies.PendingVerifyMfa, PendingStage(StaffSignInStage.VerifyMfa));
    }

    private static AuthorizationPolicy AdminPortalPolicy()
        => new AuthorizationPolicyBuilder(AuthSchemes.Staff)
            .RequireAuthenticatedUser()
            .AddRequirements(new PermissionRequirement(SmartPS.Constants.Permissions.WebAdminPortal))
            .Build();

    private static AuthorizationPolicy PendingStage(StaffSignInStage stage)
        => new AuthorizationPolicyBuilder(AuthSchemes.StaffPending)
            .RequireAuthenticatedUser()
            .RequireClaim(SmartPsClaims.Stage, stage.ToString())
            .Build();

    [GeneratedRegex(@"-[A-Z0-9]{8}\.(js|css)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HashedBundleRegex();
}

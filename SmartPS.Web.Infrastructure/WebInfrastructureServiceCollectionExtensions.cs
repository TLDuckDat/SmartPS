using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SmartPS.Services.Localization;
using SmartPS.Web.Application.Abstractions;
using SmartPS.Web.Infrastructure.Localization;
using SmartPS.Web.Infrastructure.Messaging;
using SmartPS.Web.Infrastructure.Security;

namespace SmartPS.Web.Infrastructure;

/// <summary>Đăng ký adapter hạ tầng của cổng web.</summary>
public static class WebInfrastructureServiceCollectionExtensions
{
    public static IServiceCollection AddWebInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        AddDataProtection(services, configuration);

        services.AddSingleton<ITotpAuthenticator, TotpAuthenticator>();
        services.AddSingleton<ISecretProtector, DataProtectionSecretProtector>();
        services.AddSingleton<IQrCodeRenderer, SvgQrCodeRenderer>();
        services.AddSingleton<ILocalizationService, WebLocalizationService>();

        AddPortalServices(services, configuration);

        services.AddHttpClient<IPasswordBreachChecker, PwnedPasswordChecker>(client =>
        {
            client.BaseAddress = new Uri(configuration["Security:PwnedPasswordsBaseUrl"] ?? "https://api.pwnedpasswords.com/");
            client.Timeout = TimeSpan.FromSeconds(3);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("SmartPS-Web");
        });

        return services;
    }

    /// <summary>Email (OTP, thông báo), captcha Turnstile và băm OTP cho cổng khách hàng (giai đoạn 3).</summary>
    private static void AddPortalServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<EmailOptions>().Bind(configuration.GetSection(EmailOptions.SectionName)).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<CaptchaOptions>().Bind(configuration.GetSection(CaptchaOptions.SectionName));
        services.AddOptions<OtpOptions>().Bind(configuration.GetSection(OtpOptions.SectionName));

        var mode = configuration.GetSection(EmailOptions.SectionName).GetValue<EmailMode?>(nameof(EmailOptions.Mode)) ?? EmailMode.File;
        if (mode == EmailMode.Smtp)
        {
            services.AddScoped<IEmailSender, SmtpEmailSender>();
        }
        else
        {
            services.AddScoped<IEmailSender, FileEmailSender>();
        }

        services.AddSingleton<IOtpCodeHasher, HmacOtpCodeHasher>();
        services.AddSingleton<IReceiptRenderer, Documents.QuestPdfReceiptRenderer>();
        services.AddSingleton<IUploadSanitizer, Storage.UploadSanitizer>();
        services.AddSingleton<IAttachmentStore, Storage.FileAttachmentStore>();
        // Production bắt buộc Defender (EnsureProductionSecurity); "None" chỉ dùng cho test/dev không có Defender
        if (string.Equals(configuration["Security:MalwareScanner"], "None", StringComparison.OrdinalIgnoreCase))
        {
            services.AddSingleton<IMalwareScanner, NoMalwareScanner>();
        }
        else
        {
            services.AddSingleton<IMalwareScanner, Storage.DefenderMalwareScanner>();
        }
        services.AddSingleton<IPaymentAvailability>(new ConfiguredPaymentAvailability(configuration.GetValue<bool>("Payments:OnlineEnabled")));
        services.AddHttpClient<ICaptchaVerifier, TurnstileCaptchaVerifier>(client =>
        {
            client.BaseAddress = new Uri("https://challenges.cloudflare.com/");
            client.Timeout = TimeSpan.FromSeconds(5);
        });
    }

    /// <summary>
    /// Kiểm tra cấu hình bảo mật bắt buộc khi chạy thật: captcha bật, có khoá HMAC cho OTP, email gửi qua SMTP.
    /// Thiếu thì không khởi động (an toàn hơn chạy với cấu hình yếu).
    /// </summary>
    public static void EnsureProductionSecurity(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var problems = new List<string>();
        if (configuration.GetValue<bool>("Captcha:Enabled") is false || string.IsNullOrWhiteSpace(configuration["Captcha:SecretKey"]))
        {
            problems.Add("Captcha:Enabled must be true with Captcha:SecretKey set");
        }

        if (string.IsNullOrWhiteSpace(configuration["Otp:HmacKey"]))
        {
            problems.Add("Otp:HmacKey must be set (base64, 32+ bytes)");
        }

        if (string.Equals(configuration["Security:MalwareScanner"], "None", StringComparison.OrdinalIgnoreCase))
        {
            problems.Add("Security:MalwareScanner must not be None (uploads are scanned by Microsoft Defender)");
        }

        if (!string.Equals(configuration["Email:Mode"], nameof(EmailMode.Smtp), StringComparison.OrdinalIgnoreCase))
        {
            problems.Add("Email:Mode must be Smtp");
        }

        if (problems.Count > 0)
        {
            throw new InvalidOperationException("Insecure production configuration: " + string.Join("; ", problems));
        }
    }

    /// <summary>Nạp chuỗi giao diện (dùng chung với desktop) cho các thông báo do service của Core sinh ra.</summary>
    public static void LoadStringCatalog(string contentRoot) => WebLocalizationService.LoadDefaultCatalog(contentRoot);

    /// <summary>
    /// Khoá Data Protection (mã hoá cookie, secret TOTP) lưu trong thư mục của server và được mã hoá DPAPI theo máy
    /// (SEC-03). Server chỉ có một máy (ADR-011) nên không cần lưu khoá trong DB.
    /// </summary>
    private static void AddDataProtection(IServiceCollection services, IConfiguration configuration)
    {
        var keysPath = configuration["Web:DataProtectionKeysPath"];
        if (string.IsNullOrWhiteSpace(keysPath))
        {
            keysPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SmartPS", "keys", "dataprotection");
        }

        var builder = services.AddDataProtection()
            .SetApplicationName("SmartPS.Web")
            .PersistKeysToFileSystem(new DirectoryInfo(keysPath));

        if (OperatingSystem.IsWindows())
        {
            builder.ProtectKeysWithDpapi(protectToLocalMachine: true);
        }
    }
}

/// <summary>Cờ Payments:OnlineEnabled (mặc định tắt – chưa có PayOS, Q22).</summary>
internal sealed record ConfiguredPaymentAvailability(bool OnlineEnabled) : IPaymentAvailability;

/// <summary>Không quét virus – chỉ cho test/dev (Production bị EnsureProductionSecurity chặn).</summary>
internal sealed class NoMalwareScanner : IMalwareScanner
{
    public Task<bool> IsCleanAsync(byte[] content, string extension, CancellationToken cancellationToken) => Task.FromResult(true);
}

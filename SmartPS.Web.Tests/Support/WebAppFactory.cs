using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SmartPS.Data;
using SmartPS.Services.Security;
using SmartPS.Web.Application.Abstractions;

namespace SmartPS.Web.Tests.Support;

/// <summary>
/// Host web thật trên một database LocalDB tạm (migrate + seed như production), tự xoá khi xong.
/// Đặt biến môi trường SMARTPS_WEB_TEST_SERVER để dùng SQL Server khác.
/// </summary>
public class WebAppFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _databaseName = $"smartps_webtest_{Guid.NewGuid():N}"[..32];
    private readonly string _workDirectory = Path.Combine(Path.GetTempPath(), "smartps-webtest", Guid.NewGuid().ToString("N"));

    public FakeBreachChecker BreachChecker { get; } = new();

    public FakeEmailSender Emails { get; } = new();

    public string ConnectionString => new SqlConnectionStringBuilder(ServerConnectionString)
    {
        InitialCatalog = _databaseName,
    }.ConnectionString;

    private static string ServerConnectionString =>
        Environment.GetEnvironmentVariable("SMARTPS_WEB_TEST_SERVER")
        ?? @"Server=(localdb)\MSSQLLocalDB;Trusted_Connection=True;TrustServerCertificate=True";

    /// <summary>Cấu hình thêm cho từng lớp test (vd giới hạn tần suất thấp).</summary>
    protected virtual IReadOnlyDictionary<string, string?> ExtraSettings { get; } = new Dictionary<string, string?>();

    public SmartPsDbContext CreateDbContext()
        => new(new DbContextOptionsBuilder<SmartPsDbContext>().UseSqlServer(ConnectionString).Options);

    public async ValueTask InitializeAsync()
    {
        await using var db = CreateDbContext();
        await DbInitializer.InitializeAsync(db);
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        SqlConnection.ClearAllPools();
        await using var connection = new SqlConnection(ServerConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"IF DB_ID(N'{_databaseName}') IS NOT NULL BEGIN ALTER DATABASE [{_databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_databaseName}]; END";
        await command.ExecuteNonQueryAsync();
        TryDeleteDirectory(_workDirectory);
        GC.SuppressFinalize(this);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:DefaultConnection", ConnectionString);
        builder.UseSetting("Web:DataProtectionKeysPath", Path.Combine(_workDirectory, "keys"));
        builder.UseSetting("Web:LogPath", Path.Combine(_workDirectory, "logs"));
        builder.UseSetting("WebSecurity:LoginPermitPerMinute", "1000");
        builder.UseSetting("WebSecurity:GlobalPermitPerMinute", "10000");
        builder.UseSetting("WebSecurity:OtpPermitPerHour", "10000");
        // Test gọi job trực tiếp (RegistrationMaintenance) để kiểm soát thời điểm
        builder.UseSetting("Jobs:Enabled", "false");
        builder.UseSetting("Realtime:Enabled", "false");
        builder.UseSetting("Security:MalwareScanner", "None");
        builder.UseSetting("Storage:AttachmentsPath", Path.Combine(Path.GetTempPath(), "smartps-test-attachments"));
        builder.UseSetting("WebSecurity:PublicLookupPermitPerMinute", "10000");
        builder.UseSetting("WebSecurity:PublicReadPermitPerMinute", "10000");
        builder.UseSetting("WebSecurity:PortalWritePermitPerMinute", "10000");
        builder.UseSetting("WebSecurity:SessionActionPermitPerMinute", "10000");
        foreach (var (key, value) in ExtraSettings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IPasswordBreachChecker>();
            services.AddSingleton<IPasswordBreachChecker>(BreachChecker);

            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(Emails);

            // Khoá CCCD tạm trong bộ nhớ – không đụng tới file khoá của máy
            services.RemoveAll<IIdentityCardKeyStore>();
            services.AddSingleton<IIdentityCardKeyStore>(new InMemoryIdentityCardKeyStore());
        });
    }

    public SmartPsClient CreateSmartPsClient() => new(this);

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
            // Log file còn bị giữ: thư mục tạm, hệ điều hành tự dọn
        }
    }
}

/// <summary>Không gọi Internet trong test: mật khẩu chứa "Breached" bị coi là đã lộ.</summary>
public sealed class FakeBreachChecker : IPasswordBreachChecker
{
    public Task<bool> IsBreachedAsync(string password, CancellationToken cancellationToken)
        => Task.FromResult(password.Contains("Breached", StringComparison.OrdinalIgnoreCase));
}

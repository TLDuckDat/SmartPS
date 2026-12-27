using Microsoft.EntityFrameworkCore;
using SmartPS.Data;
using SmartPS.Services.Security;
using SmartPS.Web.Api;

var builder = WebApplication.CreateBuilder(args);

// "--init-keys": tạo khoá mã hoá CCCD trên máy chủ (một lần, trước khi chạy web lần đầu) – ADR-017
if (args.Contains("--init-keys", StringComparer.OrdinalIgnoreCase))
{
    var keyFile = builder.Configuration["Security:IdentityCardKeyFile"] is { Length: > 0 } configured
        ? configured
        : FileIdentityCardKeyStore.DefaultPath;
    FileIdentityCardKeyStore.CreateNew(keyFile);
    Console.WriteLine($"Identity card keys created: {keyFile}. Back up this file offline (SECURITY.md SEC-93).");
    return;
}

// "--export-desktop-keys <file>" (chỉ khoá công khai, cho máy trạm) và "--backup-keys <file>" (cả khoá bí mật, cất ngoại tuyến):
// gói mã hoá bằng mật khẩu đặt trong biến môi trường SMARTPS_KEYS_PASSWORD (≥ 16 ký tự) – ADR-017, PLAN 6.9
foreach (var (option, includePrivate) in new[] { ("--export-desktop-keys", false), ("--backup-keys", true) })
{
    var index = Array.FindIndex(args, a => string.Equals(a, option, StringComparison.OrdinalIgnoreCase));
    if (index < 0)
    {
        continue;
    }

    var keyFile = builder.Configuration["Security:IdentityCardKeyFile"] is { Length: > 0 } file ? file : FileIdentityCardKeyStore.DefaultPath;
    var password = Environment.GetEnvironmentVariable("SMARTPS_KEYS_PASSWORD") ?? string.Empty;
    if (args.Length <= index + 1)
    {
        Console.Error.WriteLine($"Usage: {option} <output file>  (password in SMARTPS_KEYS_PASSWORD)");
        Environment.ExitCode = 2;
        return;
    }

    IdentityCardKeyPackage.Export(keyFile, args[index + 1], password, includePrivate);
    Console.WriteLine($"Key package written: {args[index + 1]}" + (includePrivate ? " (contains the PRIVATE key – store offline, 2 places)." : "."));
    return;
}

builder.ConfigureSmartPsWeb();
builder.Services.AddScoped<SmartPS.Services.GateControl.ExitSecurity>();
SmartPS.Services.GateControl.DemoCodes.Folder = builder.Configuration["DemoCodes:Folder"];
builder.Services.AddHostedService<SmartPS.Web.Api.Jobs.DemoCodesJob>();
var app = builder.Build();

// "--migrate": áp dụng migrations + seed, mã hoá CCCD cũ còn dạng rõ, rồi thoát.
// Chạy bởi script deploy sau khi backup DB (ADR-006).
if (args.Contains("--migrate", StringComparer.OrdinalIgnoreCase))
{
    await using var scope = app.Services.CreateAsyncScope();
    var dbFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<SmartPsDbContext>>();
    await using var db = await dbFactory.CreateDbContextAsync();
    await DbInitializer.InitializeAsync(db);

    var encrypted = await IdentityCardMigration.EncryptLegacyAsync(db, scope.ServiceProvider.GetRequiredService<IdentityCardProtector>());
    Console.WriteLine($"Database migrated. Legacy identity cards encrypted: {encrypted}.");
    return;
}

// "--create-staff <tên> <vai trò>": tạo nhân viên với mật khẩu tạm (in ra một lần); phải đổi mật khẩu + bật MFA khi đăng nhập web
var createIndex = Array.FindIndex(args, a => string.Equals(a, "--create-staff", StringComparison.OrdinalIgnoreCase));
if (createIndex >= 0)
{
    if (args.Length < createIndex + 3)
    {
        Console.Error.WriteLine("Usage: --create-staff <username> <role>");
        Environment.ExitCode = 2;
        return;
    }

    await using var scope = app.Services.CreateAsyncScope();
    var dbFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<SmartPsDbContext>>();
    await using var db = await dbFactory.CreateDbContextAsync();
    var password = await SmartPS.Web.Application.Features.Admin.Staff.StaffBootstrap.CreateAsync(
        db, scope.ServiceProvider.GetRequiredService<SmartPS.Services.Audit.IAuditService>(), args[createIndex + 1], args[createIndex + 2]);
    Console.WriteLine($"Temporary password: {password}");
    Console.WriteLine("It must be changed, and two-factor authentication set up, at the first web sign-in.");
    return;
}

app.UseSmartPsWeb();
await app.RunAsync();

/// <summary>Điểm vào của host – public để WebApplicationFactory dùng trong test tích hợp.</summary>
public partial class Program;

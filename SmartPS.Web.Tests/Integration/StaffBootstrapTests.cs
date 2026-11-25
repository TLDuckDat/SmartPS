using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SmartPS.Services.Audit;
using SmartPS.Web.Application.Features.Admin.Staff;
using SmartPS.Web.Tests.Support;

namespace SmartPS.Web.Tests.Integration;

/// <summary>Lệnh <c>--create-staff</c>: nhân viên mới phải đổi mật khẩu tạm rồi mới tới bước MFA.</summary>
[Trait("Category", "Integration")]
public sealed class StaffBootstrapTests(WebAppFactory factory) : IClassFixture<WebAppFactory>
{
    [Fact]
    public async Task A_bootstrapped_admin_must_change_the_temporary_password_first()
    {
        var username = $"boot{Random.Shared.Next(10000, 99999)}";
        string password;
        await using (var scope = factory.Services.CreateAsyncScope())
        await using (var db = factory.CreateDbContext())
        {
            password = await StaffBootstrap.CreateAsync(db, scope.ServiceProvider.GetRequiredService<IAuditService>(), username, "Admin");
            await Should.ThrowAsync<InvalidOperationException>(() =>
                StaffBootstrap.CreateAsync(db, scope.ServiceProvider.GetRequiredService<IAuditService>(), username, "Admin"));
            await Should.ThrowAsync<ArgumentException>(() =>
                StaffBootstrap.CreateAsync(db, scope.ServiceProvider.GetRequiredService<IAuditService>(), "x y", "Admin"));
        }

        password.Length.ShouldBe(24);
        using var client = factory.CreateSmartPsClient();
        await client.GetSessionAsync();
        using var login = await client.PostAsync("/api/v1/auth/staff/login", new { Username = username, Password = password });

        login.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await login.JsonAsync()).GetProperty("stage").GetString().ShouldBe("ChangePassword");
        await using var check = factory.CreateDbContext();
        (await check.Users.SingleAsync(u => u.Username == username)).PasswordHash.ShouldNotContain(password);
    }
}

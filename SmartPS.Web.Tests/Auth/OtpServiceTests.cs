using Xunit;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SmartPS.Data;
using SmartPS.Models.Portal;
using SmartPS.Web.Application.Abstractions;
using SmartPS.Web.Application.Features.Auth.Customer;

namespace SmartPS.Web.Tests.Auth;

/// <summary>Kiểm thử OtpService với DB in-memory và email giả (không gửi thư thật).</summary>
public sealed class OtpServiceTests
{
    private sealed class FakeClock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset now = start;
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan by) => now += by;
    }

    private sealed class FakeEmail(bool succeed = true) : IEmailSender
    {
        public List<EmailMessage> Sent { get; } = [];
        public Task<bool> SendAsync(EmailMessage message, CancellationToken cancellationToken)
        {
            Sent.Add(message);
            return Task.FromResult(succeed);
        }
    }

    private sealed class FakeHasher : IOtpCodeHasher
    {
        public byte[] Hash(string target, VerificationPurpose purpose, string code)
            => System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{target}|{purpose}|{code}"));
    }

    private sealed class FakeRequest(string? ip) : IRequestContext
    {
        public string? ClientIp { get; } = ip;
    }

    private sealed class Factory(DbContextOptions<SmartPsDbContext> options) : IDbContextFactory<SmartPsDbContext>
    {
        public SmartPsDbContext CreateDbContext() => new(options);
    }

    private sealed class Fixture
    {
        public FakeClock Clock { get; } = new(new DateTimeOffset(2026, 12, 19, 3, 0, 0, TimeSpan.Zero));
        public FakeEmail Email { get; set; } = new();
        public Factory Db { get; } = new(new DbContextOptionsBuilder<SmartPsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        public OtpService Create(string? ip = "10.0.0.1")
            => new(Db, new FakeHasher(), Email, new FakeRequest(ip), Clock);

        public static async Task<(OtpIssueResult Result, string? Code)> IssueAsync(
            OtpService svc, string email = "a@example.com", VerificationPurpose purpose = VerificationPurpose.Register)
        {
            string? code = null;
            var result = await svc.IssueAsync(email, purpose,
                c => { code = c; return new EmailMessage(email, "s", $"code {c}", "test"); }, TestContext.Current.CancellationToken);
            return (result, code);
        }
    }

    [Fact]
    public async Task IssueCreatesSixDigitCodeAndStoresOnlyItsHash()
    {
        var f = new Fixture();
        var (result, code) = await Fixture.IssueAsync(f.Create());

        Assert.Equal(OtpIssueResult.Sent, result);
        Assert.Matches(new Regex(@"^\d{6}$"), code!);
        Assert.Single(f.Email.Sent);

        await using var db = f.Db.CreateDbContext();
        var row = await db.VerificationCodes.SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(32, row.CodeHash.Length);
        Assert.Equal(f.Clock.GetUtcNow().UtcDateTime + OtpService.Lifetime, row.ExpiresAt);
    }

    [Fact]
    public async Task CorrectCodeVerifiesOnceThenIsConsumed()
    {
        var f = new Fixture();
        var svc = f.Create();
        var (_, code) = await Fixture.IssueAsync(svc);

        Assert.True(await svc.VerifyAsync("a@example.com", VerificationPurpose.Register, code!, TestContext.Current.CancellationToken));
        Assert.False(await svc.VerifyAsync("a@example.com", VerificationPurpose.Register, code!, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CodeIsRejectedAfterItExpires()
    {
        var f = new Fixture();
        var svc = f.Create();
        var (_, code) = await Fixture.IssueAsync(svc);

        f.Clock.Advance(OtpService.Lifetime + TimeSpan.FromSeconds(1));

        Assert.False(await svc.VerifyAsync("a@example.com", VerificationPurpose.Register, code!, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CodeIsValidUntilTheLastSecondOfItsLifetime()
    {
        var f = new Fixture();
        var svc = f.Create();
        var (_, code) = await Fixture.IssueAsync(svc);

        f.Clock.Advance(OtpService.Lifetime - TimeSpan.FromSeconds(1));

        Assert.True(await svc.VerifyAsync("a@example.com", VerificationPurpose.Register, code!, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CodeIsCancelledAfterTooManyWrongAttempts()
    {
        var f = new Fixture();
        var svc = f.Create();
        var (_, code) = await Fixture.IssueAsync(svc);
        var wrong = code == "000000" ? "111111" : "000000";

        for (var i = 0; i < OtpService.MaxAttempts; i++)
        {
            Assert.False(await svc.VerifyAsync("a@example.com", VerificationPurpose.Register, wrong, TestContext.Current.CancellationToken));
        }

        // Dù nhập đúng sau đó cũng không được nữa: phải xin mã mới
        Assert.False(await svc.VerifyAsync("a@example.com", VerificationPurpose.Register, code!, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CodeForAnotherPurposeOrEmailIsRejected()
    {
        var f = new Fixture();
        var svc = f.Create();
        var (_, code) = await Fixture.IssueAsync(svc);

        Assert.False(await svc.VerifyAsync("a@example.com", VerificationPurpose.ResetPassword, code!, TestContext.Current.CancellationToken));
        Assert.False(await svc.VerifyAsync("b@example.com", VerificationPurpose.Register, code!, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ResendIsBlockedWithinCooldownAndAllowedAfter()
    {
        var f = new Fixture();
        var svc = f.Create();
        Assert.Equal(OtpIssueResult.Sent, (await Fixture.IssueAsync(svc)).Result);

        f.Clock.Advance(OtpService.Cooldown - TimeSpan.FromSeconds(1));
        Assert.Equal(OtpIssueResult.Throttled, (await Fixture.IssueAsync(svc)).Result);

        f.Clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(OtpIssueResult.Sent, (await Fixture.IssueAsync(svc)).Result);
    }

    [Fact]
    public async Task NewCodeInvalidatesThePreviousOne()
    {
        var f = new Fixture();
        var svc = f.Create();
        var (_, first) = await Fixture.IssueAsync(svc);
        f.Clock.Advance(OtpService.Cooldown + TimeSpan.FromSeconds(1));
        var (_, second) = await Fixture.IssueAsync(svc);

        if (first != second)
        {
            Assert.False(await svc.VerifyAsync("a@example.com", VerificationPurpose.Register, first!, TestContext.Current.CancellationToken));
        }

        Assert.True(await svc.VerifyAsync("a@example.com", VerificationPurpose.Register, second!, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task PerEmailHourlyLimitIsEnforced()
    {
        var f = new Fixture();
        var svc = f.Create();
        for (var i = 0; i < OtpService.MaxPerHour; i++)
        {
            Assert.Equal(OtpIssueResult.Sent, (await Fixture.IssueAsync(svc)).Result);
            f.Clock.Advance(OtpService.Cooldown + TimeSpan.FromSeconds(1));
        }

        Assert.Equal(OtpIssueResult.Throttled, (await Fixture.IssueAsync(svc)).Result);
        Assert.Equal(OtpService.MaxPerHour, f.Email.Sent.Count);

        // Sau 1 giờ kể từ lần đầu thì được gửi lại
        f.Clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(OtpIssueResult.Sent, (await Fixture.IssueAsync(svc)).Result);
    }

    [Fact]
    public async Task PerIpHourlyLimitIsEnforcedAcrossEmails()
    {
        var f = new Fixture();
        var svc = f.Create("203.0.113.9");
        for (var i = 0; i < OtpService.MaxPerHourPerIp; i++)
        {
            Assert.Equal(OtpIssueResult.Sent, (await Fixture.IssueAsync(svc, $"user{i}@example.com")).Result);
        }

        Assert.Equal(OtpIssueResult.Throttled, (await Fixture.IssueAsync(svc, "another@example.com")).Result);

        // IP khác thì không bị ảnh hưởng
        Assert.Equal(OtpIssueResult.Sent, (await Fixture.IssueAsync(f.Create("203.0.113.10"), "another@example.com")).Result);
    }

    [Fact]
    public async Task DeliveryFailureIsReported()
    {
        var f = new Fixture { Email = new FakeEmail(succeed: false) };
        var (result, _) = await Fixture.IssueAsync(f.Create());

        Assert.Equal(OtpIssueResult.DeliveryFailed, result);
    }

    [Fact]
    public async Task PeekAcceptsCorrectCodeWithoutConsumingIt()
    {
        var f = new Fixture();
        var svc = f.Create();
        var (_, code) = await Fixture.IssueAsync(svc, purpose: VerificationPurpose.ResetPassword);
        var ct = TestContext.Current.CancellationToken;

        Assert.True(await svc.PeekAsync("a@example.com", VerificationPurpose.ResetPassword, code!, ct));
        Assert.True(await svc.PeekAsync("a@example.com", VerificationPurpose.ResetPassword, code!, ct));
        // Mã vẫn dùng được ở bước đặt lại mật khẩu, và chỉ dùng được một lần.
        Assert.True(await svc.VerifyAsync("a@example.com", VerificationPurpose.ResetPassword, code!, ct));
        Assert.False(await svc.PeekAsync("a@example.com", VerificationPurpose.ResetPassword, code!, ct));
    }

    [Fact]
    public async Task PeekRejectsWrongCode()
    {
        var f = new Fixture();
        var svc = f.Create();
        var (_, code) = await Fixture.IssueAsync(svc, purpose: VerificationPurpose.ResetPassword);
        var wrong = code == "000000" ? "111111" : "000000";

        Assert.False(await svc.PeekAsync("a@example.com", VerificationPurpose.ResetPassword, wrong, TestContext.Current.CancellationToken));
    }
}

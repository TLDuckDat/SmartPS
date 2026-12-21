using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using SmartPS.Data;
using SmartPS.Models.Portal;
using SmartPS.Web.Application.Abstractions;
using SmartPS.Web.Application.Common.Security;

namespace SmartPS.Web.Application.Features.Auth.Customer;

public enum OtpIssueResult
{
    Sent,
    /// <summary>Gửi quá nhanh hoặc quá nhiều – không gửi nhưng phía client vẫn nhận câu trả lời chung (chống dò).</summary>
    Throttled,
    DeliveryFailed,
}

/// <summary>
/// Mã OTP email (SECURITY.md SEC-19): 6 chữ số ngẫu nhiên an toàn, lưu HMAC, hết hạn 5 phút, sai tối đa 5 lần,
/// dùng một lần, mã mới vô hiệu mã cũ cùng mục đích, cách nhau ≥ 60 giây và tối đa 3 lần/giờ cho mỗi địa chỉ email
/// và tối đa 5 lần/giờ cho mỗi địa chỉ IP (mọi mục đích).
/// </summary>
public sealed class OtpService(
    IDbContextFactory<SmartPsDbContext> dbFactory,
    IOtpCodeHasher hasher,
    IEmailSender email,
    IRequestContext request,
    TimeProvider clock)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(60);
    public const int MaxPerHour = 3;
    public const int MaxPerHourPerIp = 5;
    public const int MaxAttempts = 5;

    public async Task<OtpIssueResult> IssueAsync(
        string targetEmail, VerificationPurpose purpose, Func<string, EmailMessage> compose, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(compose);
        var target = ContactRules.NormalizeEmail(targetEmail);
        var now = clock.GetUtcNow().UtcDateTime;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var recent = await db.VerificationCodes
            .Where(v => v.Target == target && v.Purpose == purpose && v.CreatedAt > now.AddHours(-1))
            .ToListAsync(ct);

        if (recent.Count >= MaxPerHour || recent.Any(v => v.CreatedAt > now - Cooldown))
        {
            return OtpIssueResult.Throttled;
        }

        // Giới hạn theo IP (mọi mục đích): chống một nguồn dùng form để gửi thư tới nhiều địa chỉ
        var ip = request.ClientIp;
        if (!string.IsNullOrEmpty(ip)
            && await db.VerificationCodes.CountAsync(v => v.CreatedIp == ip && v.CreatedAt > now.AddHours(-1), ct) >= MaxPerHourPerIp)
        {
            return OtpIssueResult.Throttled;
        }

        // Mã mới vô hiệu mọi mã cũ cùng mục đích
        foreach (var old in recent.Where(v => v.ConsumedAt is null))
        {
            old.ConsumedAt = now;
        }

        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
        db.VerificationCodes.Add(new VerificationCode
        {
            Purpose = purpose,
            Target = target,
            CodeHash = hasher.Hash(target, purpose, code),
            ExpiresAt = now + Lifetime,
            CreatedIp = request.ClientIp,
            CreatedAt = now,
        });
        await db.SaveChangesAsync(ct);

        return await email.SendAsync(compose(code), ct) ? OtpIssueResult.Sent : OtpIssueResult.DeliveryFailed;
    }

    /// <summary>Kiểm tra và tiêu thụ mã; sai thì tăng số lần thử, quá giới hạn thì mã bị huỷ.</summary>
    public Task<bool> VerifyAsync(string targetEmail, VerificationPurpose purpose, string code, CancellationToken ct)
        => CheckAsync(targetEmail, purpose, code, consume: true, ct);

    /// <summary>
    /// Kiểm tra mã nhưng KHÔNG tiêu thụ khi đúng (để báo đúng/sai trước khi cho nhập bước tiếp theo, vd. mật khẩu mới).
    /// Nhập sai vẫn tính vào số lần thử như VerifyAsync nên không dò mã được; bước cuối vẫn phải gọi VerifyAsync.
    /// </summary>
    public Task<bool> PeekAsync(string targetEmail, VerificationPurpose purpose, string code, CancellationToken ct)
        => CheckAsync(targetEmail, purpose, code, consume: false, ct);

    private async Task<bool> CheckAsync(string targetEmail, VerificationPurpose purpose, string code, bool consume, CancellationToken ct)
    {
        var target = ContactRules.NormalizeEmail(targetEmail);
        var now = clock.GetUtcNow().UtcDateTime;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var current = await db.VerificationCodes
            .Where(v => v.Target == target && v.Purpose == purpose && v.ConsumedAt == null && v.ExpiresAt > now)
            .OrderByDescending(v => v.CreatedAt)
            .FirstOrDefaultAsync(ct);

        if (current is null)
        {
            return false;
        }

        var matches = CryptographicOperations.FixedTimeEquals(current.CodeHash, hasher.Hash(target, purpose, code.Trim()));
        if (matches)
        {
            if (consume)
            {
                current.ConsumedAt = now;
            }
        }
        else if (++current.Attempts >= MaxAttempts)
        {
            current.ConsumedAt = now;
        }

        await db.SaveChangesAsync(ct);
        return matches;
    }
}

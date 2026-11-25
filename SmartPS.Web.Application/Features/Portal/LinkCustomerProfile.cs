using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SmartPS.Constants;
using SmartPS.Data;
using SmartPS.Services.Audit;
using SmartPS.Services.Security;
using SmartPS.Web.Application.Common.Results;
using SmartPS.Web.Application.Common.Security;
using SmartPS.Web.Application.Features.Auth.Customer;

namespace SmartPS.Web.Application.Features.Portal;

public enum LinkProofType
{
    IdentityCard,
    LicensePlate,
}

public sealed record LinkCustomerProfileCommand(int AccountId, LinkProofType ProofType, string Value);

public sealed class LinkCustomerProfileValidator : AbstractValidator<LinkCustomerProfileCommand>
{
    public LinkCustomerProfileValidator()
    {
        RuleFor(x => x.ProofType).IsInEnum();
        RuleFor(x => x.Value).NotEmpty().MaximumLength(20);
        RuleFor(x => x.Value).Matches("^[0-9]{12}$").When(x => x.ProofType == LinkProofType.IdentityCard)
            .WithErrorCode("Contact.InvalidIdentityCard");
    }
}

/// <summary>
/// Liên kết tài khoản web với hồ sơ khách sẵn có (PLAN.md luồng 7.1). SĐT liên hệ chưa được xác minh nên chỉ dùng để
/// tìm ứng viên; khách phải chứng minh chính chủ bằng số CCCD đầy đủ (so blind index) hoặc biển số một xe đã đăng ký.
/// Sai 5 lần → khoá liên kết 24 giờ. Không có hoặc có nhiều ứng viên → hướng dẫn ra quầy, không tự liên kết.
/// </summary>
public sealed class LinkCustomerProfileHandler(
    IDbContextFactory<SmartPsDbContext> dbFactory,
    IdentityCardProtector identityCards,
    IAuditService audit,
    TimeProvider clock)
{
    public const int MaxFailures = 5;
    public static readonly TimeSpan LockDuration = TimeSpan.FromHours(24);

    public async Task<Result> HandleAsync(LinkCustomerProfileCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        var now = clock.GetUtcNow().UtcDateTime;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var account = await db.CustomerAccounts.FirstOrDefaultAsync(a => a.CustomerAccountId == command.AccountId, ct);
        if (account is null)
        {
            return Error.Unauthorized("Auth.SessionExpired", "The session is no longer valid.");
        }

        if (account.CustomerId is not null)
        {
            return Error.Conflict(CustomerAuthErrors.AlreadyLinked, "The account is already linked to a customer profile.");
        }

        if (account.LinkLockedUntil is { } locked && locked > now)
        {
            return Error.Locked(CustomerAuthErrors.LinkLocked, "Too many failed attempts. Try again later or visit the counter.");
        }

        var phone = account.ContactPhone;
        var candidates = await db.Customers
            .Where(c => c.IsActive && c.PhoneNumber == phone && !db.CustomerAccounts.Any(a => a.CustomerId == c.CustomerId))
            .Select(c => new { c.CustomerId, c.IdentityCardHash })
            .ToListAsync(ct);

        if (candidates.Count != 1)
        {
            return candidates.Count == 0
                ? Error.NotFound(CustomerAuthErrors.LinkNoMatch, "No customer profile matches this phone number.")
                : Error.Conflict(CustomerAuthErrors.LinkAmbiguous, "Several profiles match this phone number. Please visit the counter.");
        }

        var candidate = candidates[0];
        var proven = command.ProofType switch
        {
            LinkProofType.IdentityCard => identityCards.IsConfigured
                && candidate.IdentityCardHash is { } hash
                && hash.AsSpan().SequenceEqual(identityCards.Hash(command.Value)),
            _ => await OwnsPlateAsync(db, candidate.CustomerId, command.Value, ct),
        };

        if (!proven)
        {
            if (++account.LinkFailedCount >= MaxFailures)
            {
                account.LinkLockedUntil = now + LockDuration;
                account.LinkFailedCount = 0;
            }

            await db.SaveChangesAsync(ct);
            return Error.Validation(CustomerAuthErrors.LinkNoMatch, "The proof does not match our records.");
        }

        account.CustomerId = candidate.CustomerId;
        account.LinkFailedCount = 0;
        account.LinkLockedUntil = null;
        account.UpdatedAt = now;
        PortalNotifications.Add(db, account.CustomerAccountId, Models.Portal.NotificationType.ProfileLinked, now);
        await db.SaveChangesAsync(ct);
        await CustomerAccounts.LogAsync(audit, account, AuditActions.CustomerProfileLinked,
            new { Channel = "web", candidate.CustomerId, Proof = command.ProofType.ToString() });
        return Result.Success();
    }

    /// <summary>So biển số chỉ theo chữ và số (DB có thể lưu "30A-123.45"); mỗi khách có ít xe nên so trong bộ nhớ.</summary>
    private static async Task<bool> OwnsPlateAsync(SmartPsDbContext db, int customerId, string plate, CancellationToken ct)
    {
        var wanted = PlateKey(plate);
        if (wanted.Length == 0)
        {
            return false;
        }

        var plates = await db.Vehicles
            .Where(v => v.OwnerCustomerId == customerId && v.IsActive)
            .Select(v => v.LicensePlate)
            .ToListAsync(ct);
        return plates.Any(p => string.Equals(PlateKey(p), wanted, StringComparison.Ordinal));
    }

    internal static string PlateKey(string plate)
        => new string((plate ?? string.Empty).Where(char.IsAsciiLetterOrDigit).ToArray()).ToUpperInvariant();
}

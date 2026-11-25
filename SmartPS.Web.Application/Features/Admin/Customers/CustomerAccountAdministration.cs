using System.Globalization;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SmartPS.Constants;
using SmartPS.Data;
using SmartPS.Models.Audit;
using SmartPS.Models.Portal;
using SmartPS.Services.Audit;
using SmartPS.Services.Authorization;
using SmartPS.Services.Security;
using SmartPS.Web.Application.Common.Paging;
using SmartPS.Web.Application.Common.Results;

namespace SmartPS.Web.Application.Features.Admin.Customers;

public sealed record SearchCustomerAccountsQuery(string? Search, CustomerAccountStatus? Status, int? Page, int? PageSize);

public sealed record CustomerAccountItem(
    int CustomerAccountId, string Email, string DisplayName, string ContactPhone, CustomerAccountStatus Status,
    int? CustomerId, string? CustomerName, DateTime CreatedAt, DateTime? LastLoginAt);

public sealed record AccountActionCommand(string Reason);

public sealed record IdentityCardView(string IdentityCard);

public sealed class AccountActionValidator : AbstractValidator<AccountActionCommand>
{
    public AccountActionValidator() => RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
}

/// <summary>
/// Tài khoản web của khách (PLAN 5.7, SEC-83) – quyền Web.ManageCustomerAccounts; và xem số CCCD đầy đủ (ADR-012) –
/// quyền Web.ViewIdentityCard, giải mã trên server, mỗi lần xem đều ghi nhật ký kèm lý do.
/// </summary>
public sealed class CustomerAccountAdministration(
    IDbContextFactory<SmartPsDbContext> dbFactory,
    IAuthorizationGuard guard,
    IdentityCardProtector protector,
    IAuditService audit,
    TimeProvider clock)
{
    public async Task<PagedResult<CustomerAccountItem>> SearchAsync(SearchCustomerAccountsQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        await guard.DemandAsync(Permissions.WebManageCustomerAccounts, "CustomerAccount", cancellationToken: ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var source = db.CustomerAccounts.AsNoTracking();
        if (query.Status is { } status)
        {
            source = source.Where(a => a.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            source = source.Where(a => a.Email.Contains(term) || a.DisplayName.Contains(term) || a.ContactPhone.Contains(term)
                || (a.Customer != null && a.Customer.FullName.Contains(term)));
        }

        return await source.OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.CustomerAccountId)
            .Select(a => new CustomerAccountItem(a.CustomerAccountId, a.Email, a.DisplayName, a.ContactPhone, a.Status,
                a.CustomerId, a.Customer != null ? a.Customer.FullName : null, a.CreatedAt, a.LastLoginAt))
            .ToPagedResultAsync(new PageRequest(query.Page, query.PageSize), ct);
    }

    public Task<Result> LockAsync(int accountId, AccountActionCommand command, CancellationToken ct)
        => ChangeAsync(accountId, AuditActions.CustomerAccountLocked, command, account =>
        {
            if (account.Status != CustomerAccountStatus.Active)
            {
                return false;
            }

            account.Status = CustomerAccountStatus.Locked;
            return true;
        }, ct);

    public Task<Result> UnlockAsync(int accountId, AccountActionCommand command, CancellationToken ct)
        => ChangeAsync(accountId, AuditActions.CustomerAccountUnlocked, command, account =>
        {
            if (account.Status != CustomerAccountStatus.Locked)
            {
                return false;
            }

            account.Status = CustomerAccountStatus.Active;
            account.FailedLoginCount = 0;
            account.LockoutEndUtc = null;
            return true;
        }, ct);

    /// <summary>Gỡ liên kết với hồ sơ ở bãi xe (vd liên kết nhầm); khách phải chứng minh chính chủ lại.</summary>
    public Task<Result> UnlinkAsync(int accountId, AccountActionCommand command, CancellationToken ct)
        => ChangeAsync(accountId, AuditActions.CustomerAccountUnlinked, command, account =>
        {
            if (account.CustomerId is null)
            {
                return false;
            }

            account.CustomerId = null;
            return true;
        }, ct);

    /// <summary>
    /// Xoá dữ liệu cá nhân theo yêu cầu của khách (NĐ 13/2023, SEC-83): ẩn danh tài khoản thay vì xoá dòng để đơn đăng ký và
    /// nhật ký vẫn toàn vẹn; xoá thông báo, mã OTP và CCCD trong các đơn chưa hoàn tất. Hồ sơ ở bãi xe (Customers) giữ nguyên
    /// vì là dữ liệu nghiệp vụ của bãi.
    /// </summary>
    public async Task<Result> EraseAsync(int accountId, AccountActionCommand command, CancellationToken ct)
    {
        var result = await ChangeAsync(accountId, AuditActions.CustomerAccountErased, command, account =>
        {
            if (account.Status == CustomerAccountStatus.Disabled && account.Email.EndsWith("@deleted.invalid", StringComparison.Ordinal))
            {
                return false;
            }

            account.Email = $"deleted-{account.PublicId:N}@deleted.invalid";
            account.DisplayName = "—";
            account.ContactPhone = string.Empty;
            account.PasswordHash = BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString("N"), 4);
            account.CustomerId = null;
            account.Status = CustomerAccountStatus.Disabled;
            account.NotifyByEmail = false;
            return true;
        }, ct);
        if (!result.IsSuccess)
        {
            return result;
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await db.CustomerNotifications.Where(n => n.CustomerAccountId == accountId).ExecuteDeleteAsync(ct);
        await db.RegistrationRequests.Where(r => r.CustomerAccountId == accountId && r.Status != RegistrationStatus.Completed)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.IdentityCardEncrypted, (byte[]?)null).SetProperty(r => r.IdentityCardHash, (byte[]?)null), ct);
        return result;
    }

    /// <summary>Số CCCD đầy đủ – chỉ để đối chiếu giấy tờ; mỗi lần xem ghi CUSTOMER_IDENTITY_VIEWED kèm lý do.</summary>
    public async Task<Result<IdentityCardView>> ViewIdentityCardAsync(int customerId, AccountActionCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        var entityId = customerId.ToString(CultureInfo.InvariantCulture);
        await guard.DemandAsync(Permissions.WebViewIdentityCard, "Customer", entityId, ct);
        if (!protector.CanDecrypt)
        {
            return Error.Validation("Registration.IdentityKeysMissing", "The identity card key is not available on this server.");
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var encrypted = await db.Customers.Where(c => c.CustomerId == customerId).Select(c => c.IdentityCardEncrypted).FirstOrDefaultAsync(ct);
        if (encrypted is null)
        {
            return Error.NotFound("Operation.NotFound", "This customer has no identity card number.");
        }

        await audit.LogAsync(new AuditEntry(AuditActions.CustomerIdentityViewed, AuditOutcome.Success, "Customer", entityId,
            new { Reason = command.Reason.Trim() }), ct);
        return new IdentityCardView(protector.Decrypt(encrypted));
    }

    private async Task<Result> ChangeAsync(
        int accountId, string action, AccountActionCommand command, Func<CustomerAccount, bool> change, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        var entityId = accountId.ToString(CultureInfo.InvariantCulture);
        await guard.DemandAsync(Permissions.WebManageCustomerAccounts, "CustomerAccount", entityId, ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var account = await db.CustomerAccounts.FirstOrDefaultAsync(a => a.CustomerAccountId == accountId, ct);
        if (account is null)
        {
            return Error.NotFound("Operation.NotFound", "The account does not exist.");
        }

        var before = new { account.Status, account.CustomerId };
        if (!change(account))
        {
            return Error.Conflict("Operation.Rejected", "The account is not in a state that allows this action.");
        }

        // Mọi thay đổi đều đăng xuất khách khỏi mọi thiết bị
        account.SecurityStamp = Guid.NewGuid().ToString("N");
        account.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        await audit.LogAsync(new AuditEntry(action, AuditOutcome.Success, "CustomerAccount", entityId,
            new { Before = before, After = new { account.Status, account.CustomerId }, Reason = command.Reason.Trim() }), ct);
        return Result.Success();
    }
}

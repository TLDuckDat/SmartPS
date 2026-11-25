using FluentValidation;
using SmartPS.Models.Audit;
using SmartPS.Services.Audit;
using SmartPS.Web.Application.Common.Paging;

namespace SmartPS.Web.Application.Features.Admin.Audit;

public sealed record AuditEntryItem(
    long AuditLogId,
    DateTime OccurredAtUtc,
    string Username,
    string RoleName,
    string Action,
    string? EntityType,
    string? EntityId,
    AuditOutcome Outcome,
    string Details,
    string MachineName);

/// <param name="FromDate">Ngày theo giờ Việt Nam.</param>
/// <param name="ToDate">Ngày theo giờ Việt Nam (tính cả ngày này).</param>
public sealed record AuditSearchQuery(
    DateOnly? FromDate,
    DateOnly? ToDate,
    string? Username,
    string? Action,
    AuditOutcome? Outcome,
    string? Search,
    int? Page,
    int? PageSize);

public sealed class AuditSearchQueryValidator : AbstractValidator<AuditSearchQuery>
{
    public AuditSearchQueryValidator()
    {
        RuleFor(x => x.Username).MaximumLength(50);
        RuleFor(x => x.Action).MaximumLength(64);
        RuleFor(x => x.Search).MaximumLength(100);
        RuleFor(x => x.ToDate).GreaterThanOrEqualTo(x => x.FromDate).When(x => x.FromDate.HasValue && x.ToDate.HasValue);
    }
}

/// <summary>
/// Nhật ký kiểm toán: dùng AuditQueryService (Audit.View) và AuditIntegrityVerifier (Audit.Verify) của Core.
/// Không trả Hash/PrevHash – chỉ phục vụ kiểm tra toàn vẹn ở server.
/// </summary>
public sealed class AuditQueries(IAuditQueryService query, IAuditIntegrityVerifier verifier)
{
    public async Task<PagedResult<AuditEntryItem>> SearchAsync(AuditSearchQuery request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var paging = new PageRequest(request.Page, request.PageSize);

        var page = await query.QueryAsync(new AuditQueryFilter
        {
            FromDateVn = request.FromDate,
            ToDateVn = request.ToDate,
            Username = Blank(request.Username),
            Action = Blank(request.Action),
            Outcome = request.Outcome,
            SearchText = Blank(request.Search),
            PageIndex = paging.Page - 1,
            PageSize = paging.PageSize,
        }, ct);

        var items = page.Items
            .Select(a => new AuditEntryItem(
                a.AuditLogId, a.OccurredAtUtc, a.Username, a.RoleName, a.Action, a.EntityType, a.EntityId, a.Outcome, a.Details, a.MachineName))
            .ToList();

        return new PagedResult<AuditEntryItem>(items, page.PageIndex + 1, page.PageSize, page.TotalCount);
    }

    public Task<AuditVerificationResult> VerifyAsync(CancellationToken ct) => verifier.VerifyAsync(ct);

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

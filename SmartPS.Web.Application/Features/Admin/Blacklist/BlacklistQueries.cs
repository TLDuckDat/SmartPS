using Microsoft.EntityFrameworkCore;
using SmartPS.Constants;
using SmartPS.Data;
using SmartPS.Services.Authorization;
using SmartPS.Web.Application.Common.Paging;

namespace SmartPS.Web.Application.Features.Admin.Blacklist;

public sealed record SearchBlacklistQuery(string? Search, bool? ActiveOnly, int? Page, int? PageSize);

public sealed record BlacklistItem(
    int BlacklistId, string LicensePlate, string Reason, string? Notes, string? CustomerName, DateTime CreatedAt, bool IsActive);

/// <summary>Danh sách đen biển số (quyền Parking.Configure như CustomersService).</summary>
public sealed class BlacklistQueries(IDbContextFactory<SmartPsDbContext> dbFactory, IAuthorizationGuard guard)
{
    public async Task<PagedResult<BlacklistItem>> SearchAsync(SearchBlacklistQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        var search = query.Search;
        await guard.DemandAsync(Permissions.ParkingConfigure, "BlacklistedVehicle", null, ct);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var entries = db.BlacklistedVehicles.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            entries = entries.Where(b => b.LicensePlate.Contains(term) || b.Reason.Contains(term));
        }

        if (query.ActiveOnly == true)
        {
            entries = entries.Where(b => b.IsActive);
        }

        return await entries
            .OrderByDescending(b => b.IsActive).ThenByDescending(b => b.CreatedAt)
            .Select(b => new BlacklistItem(
                b.BlacklistId,
                b.LicensePlate,
                b.Reason,
                b.Notes,
                b.Customer != null ? b.Customer.FullName : null,
                b.CreatedAt,
                b.IsActive))
            .ToPagedResultAsync(new PageRequest(query.Page, query.PageSize), ct);
    }
}

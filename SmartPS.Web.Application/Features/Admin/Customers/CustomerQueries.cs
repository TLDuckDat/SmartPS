using Microsoft.EntityFrameworkCore;
using SmartPS.Constants;
using SmartPS.Data;
using SmartPS.Models.Parking;
using SmartPS.Services.Authorization;
using SmartPS.Services.Security;
using SmartPS.Web.Application.Common.Paging;
using SmartPS.Web.Application.Common.Results;
using SmartPS.Web.Application.Features.Admin.Sessions;
using SmartPS.Web.Application.Features.Admin.Tickets;

namespace SmartPS.Web.Application.Features.Admin.Customers;

public sealed record CustomerListItem(
    int CustomerId,
    string FullName,
    string PhoneNumber,
    string? Email,
    string? IdentityCardMasked,
    CustomerType Type,
    string? ApartmentCode,
    bool IsActive,
    int VehicleCount,
    int ActiveTicketCount,
    DateTime CreatedAt);

public sealed record CustomerVehicle(int VehicleId, string LicensePlate, string VehicleTypeName, string? Brand, string? Color, bool IsActive);

public sealed record CustomerDetail(
    CustomerListItem Customer,
    string? Notes,
    IReadOnlyList<CustomerVehicle> Vehicles,
    IReadOnlyList<TicketListItem> Tickets,
    IReadOnlyList<SessionListItem> RecentSessions);

public sealed record SearchCustomersQuery(string? Search, CustomerType? Type, bool? ActiveOnly, int? Page, int? PageSize);

public sealed record SearchHouseholdsQuery(string? Search, int? Page, int? PageSize);

public sealed record HouseholdListItem(
    int HouseholdId, string ApartmentCode, int? MaxVehicles, bool IsActive, int ResidentCount, int VehicleCount, string? Notes);

/// <summary>Danh sách và hồ sơ khách hàng, hộ dân cho khu quản trị (quyền Parking.Configure như màn Khách hàng của desktop).</summary>
public sealed class CustomerQueries(
    IDbContextFactory<SmartPsDbContext> dbFactory,
    IAuthorizationGuard guard,
    IdentityCardProtector identityCards,
    TimeProvider clock)
{
    private const int RecentSessionCount = 10;

    public async Task<PagedResult<CustomerListItem>> SearchAsync(SearchCustomersQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        await guard.DemandAsync(Permissions.ParkingConfigure, "Customer", null, ct);
        var now = clock.GetUtcNow().UtcDateTime;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var customers = db.Customers.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            // CCCD đã mã hoá: tìm được khi nhập đủ số (so blind index), không tìm theo một phần số
            var identityHash = IsIdentityCardNumber(term) && identityCards.IsConfigured ? identityCards.Hash(term) : null;
            customers = customers.Where(c =>
                c.FullName.Contains(term)
                || c.PhoneNumber.Contains(term)
                || (c.Email != null && c.Email.Contains(term))
                || (identityHash != null && c.IdentityCardHash == identityHash)
                || (c.Household != null && c.Household.ApartmentCode.Contains(term))
                || db.Vehicles.Any(v => v.OwnerCustomerId == c.CustomerId && v.LicensePlate.Contains(term)));
        }

        if (query.Type is { } type)
        {
            customers = customers.Where(c => c.Type == type);
        }

        if (query.ActiveOnly == true)
        {
            customers = customers.Where(c => c.IsActive);
        }

        var page = await customers
            .OrderBy(c => c.FullName).ThenBy(c => c.CustomerId)
            .Select(ListItem(db, now))
            .ToPagedResultAsync(new PageRequest(query.Page, query.PageSize), ct);

        return page with { Items = page.Items.Select(Mask).ToList() };
    }

    public async Task<Result<CustomerDetail>> GetAsync(int customerId, CancellationToken ct)
    {
        await guard.DemandAsync(Permissions.ParkingConfigure, "Customer", customerId.ToString(System.Globalization.CultureInfo.InvariantCulture), ct);
        var now = clock.GetUtcNow().UtcDateTime;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var customers = db.Customers.AsNoTracking().Where(c => c.CustomerId == customerId);
        var customer = await customers.Select(ListItem(db, now)).FirstOrDefaultAsync(ct);
        if (customer is null)
        {
            return Error.NotFound("Customer.NotFound", "The customer does not exist.");
        }

        var notes = await customers.Select(c => c.Notes).FirstAsync(ct);

        var vehicles = await db.Vehicles.AsNoTracking()
            .Where(v => v.OwnerCustomerId == customerId)
            .OrderByDescending(v => v.IsActive).ThenBy(v => v.LicensePlate)
            .Select(v => new CustomerVehicle(v.VehicleId, v.LicensePlate, v.VehicleType!.TypeName, v.Brand, v.Color, v.IsActive))
            .ToListAsync(ct);

        var tickets = await db.MonthlyTickets.AsNoTracking()
            .Where(t => t.CustomerId == customerId)
            .OrderByDescending(t => t.EndDate)
            .Select(TicketQueries.ListItem(now))
            .ToListAsync(ct);

        var sessions = await db.ParkingSessions.AsNoTracking()
            .Where(s => s.CustomerId == customerId)
            .OrderByDescending(s => s.CheckInTime)
            .Take(RecentSessionCount)
            .Select(SessionQueries.ListItem)
            .ToListAsync(ct);

        return new CustomerDetail(Mask(customer), notes, vehicles, tickets, sessions);
    }

    public async Task<PagedResult<HouseholdListItem>> SearchHouseholdsAsync(SearchHouseholdsQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        var search = query.Search;
        await guard.DemandAsync(Permissions.ParkingConfigure, "Household", null, ct);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var households = db.Households.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            households = households.Where(h => h.ApartmentCode.Contains(term));
        }

        return await households
            .OrderBy(h => h.ApartmentCode)
            .Select(h => new HouseholdListItem(
                h.HouseholdId,
                h.ApartmentCode,
                h.MaxVehicles,
                h.IsActive,
                h.Customers.Count,
                db.Vehicles.Count(v => v.IsActive && v.OwnerCustomer!.HouseholdId == h.HouseholdId),
                h.Notes))
            .ToPagedResultAsync(new PageRequest(query.Page, query.PageSize), ct);
    }

    private static System.Linq.Expressions.Expression<Func<Customer, CustomerListItem>> ListItem(SmartPsDbContext db, DateTime now)
        => c => new CustomerListItem(
            c.CustomerId,
            c.FullName,
            c.PhoneNumber,
            c.Email,
            c.IdentityCardLast4,
            c.Type,
            c.Household != null ? c.Household.ApartmentCode : null,
            c.IsActive,
            db.Vehicles.Count(v => v.OwnerCustomerId == c.CustomerId && v.IsActive),
            c.MonthlyTickets.Count(t => t.Status == MonthlyTicketStatus.Active && t.EndDate >= now),
            c.CreatedAt);

    /// <summary>Projection đọc 4 số cuối vào trường "Masked"; đổi sang dạng che trước khi trả ra ngoài.</summary>
    private static CustomerListItem Mask(CustomerListItem item)
        => item with { IdentityCardMasked = item.IdentityCardMasked is null ? null : IdentityCardProtector.Mask(item.IdentityCardMasked) };

    private static bool IsIdentityCardNumber(string term) => term.Length is 9 or 12 && term.All(char.IsAsciiDigit);
}

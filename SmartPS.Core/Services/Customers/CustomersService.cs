using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SmartPS.Constants;
using SmartPS.Data;
using SmartPS.Models.Parking;
using SmartPS.Services.Audit;
using SmartPS.Services.Authorization;
using SmartPS.Services.Common;
using SmartPS.Services.Localization;
using SmartPS.Services.Security;
using SmartPS.Services.Validation;

namespace SmartPS.Services.Customers;

public class CustomersService : ICustomersService
{
    private readonly IDbContextFactory<SmartPsDbContext> _dbFactory;
    private readonly IVehiclesService _vehiclesService;
    private readonly IAuthorizationGuard _guard;
    private readonly IAuditService _audit;
    private readonly IdentityCardProtector _identityCards;

    public CustomersService(
        IDbContextFactory<SmartPsDbContext> dbFactory,
        IVehiclesService vehiclesService,
        IAuthorizationGuard guard,
        IAuditService audit,
        IdentityCardProtector identityCards)
    {
        _dbFactory = dbFactory;
        _vehiclesService = vehiclesService;
        _guard = guard;
        _audit = audit;
        _identityCards = identityCards;
    }

    private Task DemandAsync(string entityType, CancellationToken ct, string? entityId = null)
        => _guard.DemandAsync(Permissions.ParkingConfigure, entityType, entityId, ct);

    /// <summary>CMND 9 số hoặc CCCD 12 số.</summary>
    private static bool LooksLikeIdentityCard(string keyword)
        => keyword.Length is 9 or 12 && keyword.All(char.IsAsciiDigit);

    private static object HouseholdSnapshot(Household h) => new { h.ApartmentCode, h.MaxVehicles, h.Notes, h.IsActive };

    private static object BlacklistSnapshot(BlacklistedVehicle b) => new { b.LicensePlate, b.Reason, b.Notes, b.CustomerId, b.IsActive };

    public async Task<IReadOnlyList<Customer>> GetCustomersAsync(string? keyword = null, CancellationToken ct = default)
    {
        await DemandAsync("Customer", ct);
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var query = db.Customers
            .AsNoTracking()
            .Include(c => c.Household)
            .Include(c => c.MonthlyTickets)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var kw = keyword.Trim().ToUpperInvariant();
            // CCCD đã mã hoá: chỉ tìm được khi nhập đủ số (so blind index)
            var identityHash = LooksLikeIdentityCard(kw) && _identityCards.IsConfigured ? _identityCards.Hash(kw) : null;
            query = query.Where(c =>
                c.FullName.ToUpper().Contains(kw) ||
                c.PhoneNumber.Contains(kw) ||
                (identityHash != null && c.IdentityCardHash == identityHash) ||
                (c.Household != null && c.Household.ApartmentCode.ToUpper().Contains(kw)));
        }

        return await query.OrderByDescending(c => c.CreatedAt).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<Household>> GetHouseholdsAsync(string? keyword = null, CancellationToken ct = default)
    {
        await DemandAsync("Household", ct);
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var query = db.Households.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var kw = keyword.Trim().ToUpperInvariant();
            query = query.Where(h =>
                h.ApartmentCode.ToUpper().Contains(kw) ||
                (h.Notes != null && h.Notes.ToUpper().Contains(kw)));
        }

        return await query.OrderByDescending(h => h.CreatedAt).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<BlacklistedVehicle>> GetBlacklistAsync(string? keyword = null, CancellationToken ct = default)
    {
        await DemandAsync("BlacklistedVehicle", ct);
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var query = db.BlacklistedVehicles
            .AsNoTracking()
            .Include(b => b.Customer)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var kw = keyword.Trim().ToUpperInvariant();
            query = query.Where(b =>
                b.LicensePlate.ToUpper().Contains(kw) ||
                (b.Reason != null && b.Reason.ToUpper().Contains(kw)) ||
                (b.Notes != null && b.Notes.ToUpper().Contains(kw)) ||
                (b.Customer != null && b.Customer.FullName.ToUpper().Contains(kw)));
        }

        return await query.OrderByDescending(b => b.CreatedAt).ToListAsync(ct);
    }

    public async Task<OperationResult> AddHouseholdAsync(CreateHouseholdRequest request, CancellationToken ct = default)
    {
        await DemandAsync("Household", ct);
        var code = request.ApartmentCode?.Trim();
        if (string.IsNullOrEmpty(code))
        {
            return OperationResult.Fail(OperationError.Validation, AppText.Get("Msg_Customers_DlgAptRequired"));
        }

        if (request.MaxVehicles.HasValue && request.MaxVehicles.Value < 1)
        {
            return OperationResult.Fail(OperationError.Validation, AppText.Get("Msg_Customers_DlgAptMaxVehicles"));
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var exists = await db.Households.AnyAsync(h => h.ApartmentCode == code, ct);
        if (exists)
        {
            return OperationResult.Fail(OperationError.Validation, AppText.Get("Msg_Customers_ApartmentExists"));
        }

        var household = new Household
        {
            ApartmentCode = code,
            MaxVehicles = request.MaxVehicles,
            Notes = request.Notes?.Trim(),
            CreatedAt = DateTime.UtcNow,
            IsActive = true
        };

        await using (var tx = await _audit.BeginAuditedTransactionAsync(db, IsolationLevel.ReadCommitted, ct))
        {
            db.Households.Add(household);
            await db.SaveChangesAsync(ct);
            await _audit.AppendChangeAsync(db, AuditActions.HouseholdCreate, "Household", household.HouseholdId, null, HouseholdSnapshot(household), ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        return OperationResult.Ok();
    }

    public async Task<OperationResult> UpdateHouseholdAsync(UpdateHouseholdRequest request, CancellationToken ct = default)
    {
        await DemandAsync("Household", ct, request.HouseholdId.ToString());
        var code = request.ApartmentCode?.Trim();
        if (string.IsNullOrEmpty(code))
        {
            return OperationResult.Fail(OperationError.Validation, AppText.Get("Msg_Customers_DlgAptRequired"));
        }

        if (request.MaxVehicles.HasValue && request.MaxVehicles.Value < 1)
        {
            return OperationResult.Fail(OperationError.Validation, AppText.Get("Msg_Customers_DlgAptMaxVehicles"));
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var household = await db.Households.FirstOrDefaultAsync(h => h.HouseholdId == request.HouseholdId, ct);
        if (household is null)
        {
            return OperationResult.Fail(OperationError.NotFound, AppText.Get("Msg_Common_NotFound"));
        }

        if (await db.Households.AnyAsync(h => h.ApartmentCode == code && h.HouseholdId != request.HouseholdId, ct))
        {
            return OperationResult.Fail(OperationError.Validation, AppText.Get("Msg_Customers_ApartmentExists"));
        }

        var before = HouseholdSnapshot(household);
        await using (var tx = await _audit.BeginAuditedTransactionAsync(db, IsolationLevel.ReadCommitted, ct))
        {
            household.ApartmentCode = code;
            household.MaxVehicles = request.MaxVehicles;
            household.Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
            await db.SaveChangesAsync(ct);
            await _audit.AppendChangeAsync(db, AuditActions.HouseholdUpdate, "Household", household.HouseholdId, before, HouseholdSnapshot(household), ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        return OperationResult.Ok();
    }

    public async Task<OperationResult> UpdateCustomerAsync(UpdateCustomerRequest request, CancellationToken ct = default)
    {
        await DemandAsync("Customer", ct, request.CustomerId.ToString());
        var name = request.FullName?.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            return OperationResult.Fail(OperationError.Validation, AppText.Get("Msg_Customers_DlgNameRequired"));
        }

        var phoneError = InputValidationRules.ValidatePhoneNumber(request.PhoneNumber, required: true);
        if (phoneError != null)
        {
            return OperationResult.Fail(OperationError.Validation, phoneError);
        }

        // Ô CCCD hiển thị dạng che (********1234): giữ nguyên nếu không sửa, chỉ mã hoá lại khi nhập số mới
        var rawCard = request.IdentityCard?.Trim();
        var cardChanged = !string.IsNullOrEmpty(rawCard) && !rawCard.Contains('*', StringComparison.Ordinal);
        if (cardChanged)
        {
            var cccdError = InputValidationRules.ValidateIdentityCard(rawCard, required: false);
            if (cccdError != null)
            {
                return OperationResult.Fail(OperationError.Validation, cccdError);
            }

            if (!_identityCards.IsConfigured)
            {
                return OperationResult.Fail(OperationError.Validation, AppText.Get("Msg_Customers_IdentityKeysMissing"));
            }
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var customer = await db.Customers.FirstOrDefaultAsync(c => c.CustomerId == request.CustomerId, ct);
        if (customer is null)
        {
            return OperationResult.Fail(OperationError.NotFound, AppText.Get("Msg_Common_NotFound"));
        }

        if (request.HouseholdId.HasValue && !await db.Households.AnyAsync(h => h.HouseholdId == request.HouseholdId.Value, ct))
        {
            return OperationResult.Fail(OperationError.Validation, "Hộ gia đình đã chọn không tồn tại trong hệ thống.");
        }

        var before = new { customer.FullName, customer.PhoneNumber, customer.HouseholdId, Type = customer.Type.ToString() };
        await using (var tx = await _audit.BeginAuditedTransactionAsync(db, IsolationLevel.ReadCommitted, ct))
        {
            customer.FullName = name;
            customer.PhoneNumber = InputValidationRules.NormalizePhone(request.PhoneNumber);
            customer.HouseholdId = request.HouseholdId;
            customer.Type = request.HouseholdId.HasValue ? CustomerType.Resident : CustomerType.External;
            if (cardChanged)
            {
                customer.SetIdentityCard(_identityCards.Protect(rawCard!));
            }

            await db.SaveChangesAsync(ct);
            await _audit.AppendChangeAsync(db, AuditActions.CustomerUpdate, "Customer", customer.CustomerId, before, new
            {
                customer.FullName,
                customer.PhoneNumber,
                customer.HouseholdId,
                Type = customer.Type.ToString(),
                IdentityCardChanged = cardChanged
            }, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        return OperationResult.Ok();
    }

    public async Task<OperationResult> DeleteHouseholdAsync(int householdId, CancellationToken ct = default)
    {
        await DemandAsync("Household", ct, householdId.ToString());
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var h = await db.Households.FirstOrDefaultAsync(x => x.HouseholdId == householdId, ct);
        if (h == null)
        {
            return OperationResult.Fail(OperationError.NotFound, AppText.Get("Msg_Common_NotFound"));
        }

        // Chuyển các khách hàng thuộc căn hộ này sang khách vãng lai
        var customers = await db.Customers.Where(c => c.HouseholdId == householdId).ToListAsync(ct);
        var oldSnapshot = new
        {
            h.ApartmentCode,
            h.MaxVehicles,
            h.Notes,
            h.IsActive,
            DetachedCustomerIds = customers.Select(c => c.CustomerId).ToArray()
        };

        await using (var tx = await _audit.BeginAuditedTransactionAsync(db, IsolationLevel.ReadCommitted, ct))
        {
            foreach (var c in customers)
            {
                c.HouseholdId = null;
                c.Type = CustomerType.External;
            }

            db.Households.Remove(h);
            await db.SaveChangesAsync(ct);
            await _audit.AppendChangeAsync(db, AuditActions.HouseholdDelete, "Household", householdId, oldSnapshot, null, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        return OperationResult.Ok();
    }

    public async Task<OperationResult> AddCustomerAsync(CreateCustomerRequest request, CancellationToken ct = default)
    {
        await DemandAsync("Customer", ct);
        var name = request.FullName?.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            return OperationResult.Fail(OperationError.Validation, AppText.Get("Msg_Customers_DlgNameRequired"));
        }

        var phoneError = InputValidationRules.ValidatePhoneNumber(request.PhoneNumber, required: true);
        if (phoneError != null)
        {
            return OperationResult.Fail(OperationError.Validation, phoneError);
        }

        var cccdError = InputValidationRules.ValidateIdentityCard(request.IdentityCard, required: false);
        if (cccdError != null)
        {
            return OperationResult.Fail(OperationError.Validation, cccdError);
        }

        if (!string.IsNullOrWhiteSpace(request.InitialPlate))
        {
            var plateError = InputValidationRules.ValidateLicensePlate(request.InitialPlate, required: false);
            if (plateError != null)
            {
                return OperationResult.Fail(OperationError.Validation, plateError);
            }
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);

        if (request.HouseholdId.HasValue)
        {
            var householdExists = await db.Households.AnyAsync(h => h.HouseholdId == request.HouseholdId.Value, ct);
            if (!householdExists)
            {
                return OperationResult.Fail(OperationError.Validation, "Hộ gia đình đã chọn không tồn tại trong hệ thống.");
            }
        }

        ProtectedIdentityCard? identityCard = null;
        if (!string.IsNullOrWhiteSpace(request.IdentityCard) && IdentityCardProtector.Normalize(request.IdentityCard).Length > 0)
        {
            if (!_identityCards.IsConfigured)
            {
                return OperationResult.Fail(OperationError.Validation, AppText.Get("Msg_Customers_IdentityKeysMissing"));
            }

            identityCard = _identityCards.Protect(request.IdentityCard);
        }

        var normPlate = _vehiclesService.NormalizePlate(request.InitialPlate ?? string.Empty);

        await using (var tx = await _audit.BeginAuditedTransactionAsync(db, IsolationLevel.ReadCommitted, ct))
        {
            if (!string.IsNullOrEmpty(normPlate))
            {
                var plateExists = await db.Vehicles.AnyAsync(v => v.LicensePlate == normPlate && v.IsActive, ct);
                if (plateExists)
                {
                    return OperationResult.Fail(OperationError.Validation, AppText.Get("Msg_Customers_VehicleExists", normPlate));
                }

                if (request.HouseholdId.HasValue)
                {
                    var h = await db.Households.FirstOrDefaultAsync(x => x.HouseholdId == request.HouseholdId.Value, ct);
                    var settings = await db.ParkingSettings.FirstOrDefaultAsync(ct);
                    int max = h?.MaxVehicles ?? settings?.DefaultMaxVehiclesPerHousehold ?? 2;
                    int current = await db.Vehicles.CountAsync(v =>
                        v.OwnerCustomer != null &&
                        v.OwnerCustomer.HouseholdId == request.HouseholdId.Value &&
                        v.IsActive, ct);
                    if (current >= max)
                    {
                        return OperationResult.Fail(OperationError.Validation, AppText.Get("Msg_Customers_HouseholdLimitAdd", max));
                    }
                }
            }

            var customer = new Customer
            {
                FullName = name,
                PhoneNumber = InputValidationRules.NormalizePhone(request.PhoneNumber),
                HouseholdId = request.HouseholdId,
                Type = request.HouseholdId.HasValue ? CustomerType.Resident : CustomerType.External,
                CreatedAt = DateTime.UtcNow
            };
            customer.SetIdentityCard(identityCard);

            db.Customers.Add(customer);
            await db.SaveChangesAsync(ct);

            Vehicle? vehicle = null;
            if (!string.IsNullOrEmpty(normPlate))
            {
                vehicle = new Vehicle
                {
                    LicensePlate = normPlate,
                    VehicleTypeId = request.InitialVehicleTypeId ?? 1,
                    OwnerCustomerId = customer.CustomerId,
                    CreatedAt = DateTime.UtcNow,
                    IsActive = true
                };
                db.Vehicles.Add(vehicle);
                await db.SaveChangesAsync(ct);
            }

            await _audit.AppendChangeAsync(db, AuditActions.CustomerCreate, "Customer", customer.CustomerId, null, new
            {
                customer.FullName,
                customer.HouseholdId,
                Type = customer.Type.ToString(),
                InitialVehicle = vehicle == null ? null : new { vehicle.VehicleId, vehicle.LicensePlate, vehicle.VehicleTypeId }
            }, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        return OperationResult.Ok();
    }

    public async Task<OperationResult> DeleteCustomerAsync(int customerId, CancellationToken ct = default)
    {
        await DemandAsync("Customer", ct, customerId.ToString());
        try
        {
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            var c = await db.Customers.FirstOrDefaultAsync(x => x.CustomerId == customerId, ct);
            if (c == null)
            {
                return OperationResult.Fail(OperationError.NotFound, AppText.Get("Msg_Common_NotFound"));
            }

            // Chặn không cho xóa nếu khách đang có vé tháng Active còn hạn
            var now = DateTime.UtcNow;
            var hasActiveTicket = await db.MonthlyTickets.AnyAsync(t => 
                t.CustomerId == customerId && 
                t.Status == MonthlyTicketStatus.Active && 
                t.EndDate > now, ct);

            if (hasActiveTicket)
            {
                return OperationResult.Fail(OperationError.Validation, "Khách hàng này đang có vé tháng còn hiệu lực. Vui lòng xử lý vé tháng trước khi xóa khách hàng.");
            }

            // Hủy liên kết phiên đỗ xe cũ
            var sessions = await db.ParkingSessions.Where(s => s.CustomerId == customerId).ToListAsync(ct);
            foreach (var s in sessions)
            {
                s.CustomerId = null;
            }

            // Vô hiệu hóa các xe của khách (xóa mềm xe)
            var vehicles = await db.Vehicles.Where(v => v.OwnerCustomerId == customerId).ToListAsync(ct);
            foreach (var v in vehicles)
            {
                v.IsActive = false;
            }

            var oldSnapshot = new
            {
                c.FullName,
                c.HouseholdId,
                Type = c.Type.ToString(),
                DeactivatedVehicleIds = vehicles.Select(v => v.VehicleId).ToArray(),
                UnlinkedSessionCount = sessions.Count
            };

            await using (var tx = await _audit.BeginAuditedTransactionAsync(db, IsolationLevel.ReadCommitted, ct))
            {
                db.Customers.Remove(c);
                await db.SaveChangesAsync(ct);
                await _audit.AppendChangeAsync(db, AuditActions.CustomerDelete, "Customer", customerId, oldSnapshot, null, ct);
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }

            return OperationResult.Ok();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[CustomersService.DeleteCustomerAsync Error]: {ex}");
            return OperationResult.Fail(OperationError.DatabaseError, "Không thể xóa khách hàng do lỗi cơ sở dữ liệu. Vui lòng thử lại sau.");
        }
    }

    public async Task<OperationResult> AddBlacklistAsync(string plate, string reason, string? notes, int? customerId, CancellationToken ct = default)
    {
        await DemandAsync("BlacklistedVehicle", ct);
        var cleanPlate = _vehiclesService.NormalizePlate(plate);
        if (string.IsNullOrEmpty(cleanPlate))
        {
            return OperationResult.Fail(OperationError.Validation, AppText.Get("Msg_Common_InvalidPlate"));
        }
        if (cleanPlate.Length > 20)
        {
            return OperationResult.Fail(OperationError.Validation, AppText.Get("Msg_Common_PlateTooLong"));
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var existing = await db.BlacklistedVehicles.FirstOrDefaultAsync(b => b.LicensePlate == cleanPlate, ct);
        if (existing != null)
        {
            if (existing.IsActive)
            {
                return OperationResult.Fail(OperationError.Validation, AppText.Get("Msg_Customers_AlreadyBanned", cleanPlate));
            }

            // Kích hoạt lại xe đã từng bị cấm
            var oldSnapshot = BlacklistSnapshot(existing);
            await using (var tx = await _audit.BeginAuditedTransactionAsync(db, IsolationLevel.ReadCommitted, ct))
            {
                existing.IsActive = true;
                existing.Reason = reason;
                existing.Notes = notes;
                existing.CustomerId = customerId;
                existing.CreatedAt = DateTime.UtcNow;
                await db.SaveChangesAsync(ct);
                await _audit.AppendChangeAsync(db, AuditActions.BlacklistAdd, "BlacklistedVehicle", existing.BlacklistId, oldSnapshot, BlacklistSnapshot(existing), ct);
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
            }

            return OperationResult.Ok();
        }

        var item = new BlacklistedVehicle
        {
            LicensePlate = cleanPlate,
            Reason = reason,
            Notes = notes,
            CustomerId = customerId,
            CreatedAt = DateTime.UtcNow,
            IsActive = true
        };

        await using (var tx = await _audit.BeginAuditedTransactionAsync(db, IsolationLevel.ReadCommitted, ct))
        {
            db.BlacklistedVehicles.Add(item);
            await db.SaveChangesAsync(ct);
            await _audit.AppendChangeAsync(db, AuditActions.BlacklistAdd, "BlacklistedVehicle", item.BlacklistId, null, BlacklistSnapshot(item), ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        return OperationResult.Ok();
    }

    public async Task<OperationResult> ToggleBlacklistAsync(int blacklistId, CancellationToken ct = default)
    {
        await DemandAsync("BlacklistedVehicle", ct, blacklistId.ToString());
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var b = await db.BlacklistedVehicles.FirstOrDefaultAsync(x => x.BlacklistId == blacklistId, ct);
        if (b == null)
        {
            return OperationResult.Fail(OperationError.NotFound, AppText.Get("Msg_Common_NotFound"));
        }

        var oldSnapshot = BlacklistSnapshot(b);
        await using (var tx = await _audit.BeginAuditedTransactionAsync(db, IsolationLevel.ReadCommitted, ct))
        {
            b.IsActive = !b.IsActive;
            await db.SaveChangesAsync(ct);
            await _audit.AppendChangeAsync(db, AuditActions.BlacklistToggle, "BlacklistedVehicle", blacklistId, oldSnapshot, BlacklistSnapshot(b), ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        return OperationResult.Ok();
    }

    public async Task<OperationResult> DeleteBlacklistAsync(int blacklistId, CancellationToken ct = default)
    {
        await DemandAsync("BlacklistedVehicle", ct, blacklistId.ToString());
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var b = await db.BlacklistedVehicles.FirstOrDefaultAsync(x => x.BlacklistId == blacklistId, ct);
        if (b == null)
        {
            return OperationResult.Fail(OperationError.NotFound, AppText.Get("Msg_Common_NotFound"));
        }

        // Xóa mềm: đánh dấu IsActive = false
        var oldSnapshot = BlacklistSnapshot(b);
        await using (var tx = await _audit.BeginAuditedTransactionAsync(db, IsolationLevel.ReadCommitted, ct))
        {
            b.IsActive = false;
            await db.SaveChangesAsync(ct);
            await _audit.AppendChangeAsync(db, AuditActions.BlacklistDelete, "BlacklistedVehicle", blacklistId, oldSnapshot, BlacklistSnapshot(b), ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        return OperationResult.Ok();
    }
}

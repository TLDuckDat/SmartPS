using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SmartPS.Constants;
using SmartPS.Data;
using SmartPS.Models.Parking;
using SmartPS.Services.Audit;
using SmartPS.Services.Shifts;
using SmartPS.Services.Authorization;
using SmartPS.Services.Common;
using SmartPS.Services.Localization;

namespace SmartPS.Services.Customers;

public class TicketsService : ITicketsService
{
    private readonly IDbContextFactory<SmartPsDbContext> _dbFactory;
    private readonly ICurrentUserContext _currentUser;
    private readonly IAuthorizationGuard _guard;
    private readonly IAuditService _audit;

    public TicketsService(
        IDbContextFactory<SmartPsDbContext> dbFactory,
        ICurrentUserContext currentUser,
        IAuthorizationGuard guard,
        IAuditService audit)
    {
        _dbFactory = dbFactory;
        _currentUser = currentUser;
        _guard = guard;
        _audit = audit;
    }

    public async Task<bool> HasActiveShiftAsync(CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        return await ShiftAccounting.FindActiveShiftAsync(db, _currentUser.User?.UserId ?? 0, ct) != null;
    }

    private Task DemandAsync(CancellationToken ct, string? entityId = null)
        => _guard.DemandAsync(Permissions.ParkingConfigure, "MonthlyTicket", entityId, ct);

    private static object TicketSnapshot(MonthlyTicket t) => new
    {
        t.TicketCode,
        t.VehicleId,
        t.RegisteredLicensePlate,
        t.VehicleTypeId,
        t.DurationMonths,
        t.MonthlyPrice,
        t.StartDate,
        t.EndDate,
        Status = t.Status.ToString()
    };

    public async Task<MonthlyDecision> QuotePolicyAsync(int type, int customerId, int? ticketId, CancellationToken ct = default)
    {
        await DemandAsync(ct);
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        return await MonthlyQuota.EvaluateAsync(db, type, customerId, ticketId, DateTime.UtcNow, ct);
    }

    public async Task<decimal?> CalculateTicketFeeAsync(int vehicleTypeId, int durationMonths, CancellationToken ct = default)
    {
        await DemandAsync(ct);
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        return await CalculateTicketFeeCoreAsync(db, vehicleTypeId, durationMonths, ct);
    }

    private static async Task<decimal?> CalculateTicketFeeCoreAsync(SmartPsDbContext db, int vehicleTypeId, int durationMonths, CancellationToken ct)
    {
        if (durationMonths <= 0) return null;

        var rule = await db.PricingRules.FirstOrDefaultAsync(r => r.VehicleTypeId == vehicleTypeId, ct);
        if (rule == null)
        {
            return null; // Không có cấu hình giá -> trả về null để báo lỗi rõ ràng
        }

        return durationMonths switch
        {
            1 => rule.Monthly1Price,
            3 => rule.Monthly3Price > 0 ? rule.Monthly3Price : rule.Monthly1Price * 3,
            6 => rule.Monthly6Price > 0 ? rule.Monthly6Price : rule.Monthly1Price * 6,
            _ => rule.Monthly1Price * durationMonths
        };
    }

    public async Task<IReadOnlyList<MonthlyTicket>> GetTicketsAsync(string? keyword = null, bool onlyExpiringSoon = false, CancellationToken ct = default)
    {
        await DemandAsync(ct);
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var query = db.MonthlyTickets
            .AsNoTracking()
            .Include(t => t.Customer)
                .ThenInclude(c => c!.Household)
            .Include(t => t.Vehicle)
            .Include(t => t.VehicleType)
            .AsQueryable();

        var now = DateTime.UtcNow;
        if (onlyExpiringSoon)
        {
            var threshold = now.AddDays(15);
            query = query.Where(t => t.Status == MonthlyTicketStatus.Active && t.EndDate > now && t.EndDate <= threshold);
        }

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var kw = keyword.Trim().ToUpperInvariant();
            query = query.Where(t =>
                t.TicketCode.ToUpper().Contains(kw) ||
                t.RegisteredLicensePlate.ToUpper().Contains(kw) ||
                (t.Customer != null && t.Customer.FullName.ToUpper().Contains(kw)) ||
                (t.Customer != null && t.Customer.PhoneNumber.Contains(kw)));
        }

        return await query.OrderByDescending(t => t.CreatedAt).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<MonthlyTicketHistory>> GetTicketHistoriesAsync(int ticketId, CancellationToken ct = default)
    {
        await DemandAsync(ct, ticketId.ToString());
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        return await db.MonthlyTicketHistories
            .AsNoTracking()
            .Where(h => h.TicketId == ticketId)
            .OrderByDescending(h => h.CreatedAt)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<PricingRule>> GetPricingRulesAsync(CancellationToken ct = default)
    {
        await DemandAsync(ct);
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        return await db.PricingRules.AsNoTracking().ToListAsync(ct);
    }

    public async Task<OperationResult> IssueTicketAsync(IssueTicketRequest request, CancellationToken ct = default)
    {
        await DemandAsync(ct);
        if (request.DurationMonths <= 0)
        {
            return OperationResult.Fail(OperationError.Validation, AppText.Get("Msg_Pass_DurationPositive"));
        }

        try
        {
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            await using var tx = await _audit.BeginAuditedTransactionAsync(db, IsolationLevel.Serializable, ct);
            var shift = await ShiftAccounting.FindActiveShiftAsync(db, _currentUser.User?.UserId ?? 0, ct);
            if (shift == null)
                return OperationResult.Fail(OperationError.ShiftRequired, AppText.Get("Msg_Ticket_OpenShift"));

            var now = DateTime.UtcNow;

            var vehicle = await db.Vehicles.Include(v => v.OwnerCustomer).FirstOrDefaultAsync(v => v.VehicleId == request.VehicleId, ct);
            if (vehicle == null || !vehicle.IsActive)
            {
                return OperationResult.Fail(OperationError.NotFound, AppText.Get("Msg_Customers_VehicleNotOwned"));
            }
            if (vehicle.OwnerCustomerId != request.CustomerId)
            {
                return OperationResult.Fail(OperationError.Validation, AppText.Get("Msg_Customers_DlgVehicleNotOwned"));
            }

            // Kiểm tra xe có vé Active hoặc Suspended (tạm khóa) còn hạn không
            var hasExistingValidTicket = await db.MonthlyTickets.AnyAsync(t =>
                t.VehicleId == request.VehicleId &&
                (t.Status == MonthlyTicketStatus.Active || t.Status == MonthlyTicketStatus.Suspended) &&
                t.EndDate > now, ct);
            if (hasExistingValidTicket)
            {
                return OperationResult.Fail(OperationError.Validation, AppText.Get("Msg_Pass_VehicleHasPass"));
            }

            // Kiểm tra xe có trong Blacklist không
            var isBlacklisted = await db.BlacklistedVehicles.AnyAsync(b => b.LicensePlate == vehicle.LicensePlate && b.IsActive, ct);
            if (isBlacklisted)
            {
                return OperationResult.Fail(OperationError.Validation, AppText.Get("Msg_Customers_AlreadyBanned", vehicle.LicensePlate));
            }

            // Tự động tính cước từ PricingRules (không hardcode giá)
            var decision = await MonthlyQuota.EvaluateAsync(db, vehicle.VehicleTypeId, request.CustomerId, null, DateTime.UtcNow, ct);
            if (decision.Error != null || decision.Wait)
                return OperationResult.Fail(OperationError.Validation, decision.Error ?? "Hết suất. Vui lòng đăng ký danh sách chờ trên Web.");
            var fee = await CalculateTicketFeeCoreAsync(db, vehicle.VehicleTypeId, request.DurationMonths, ct);
            if (fee.HasValue) fee = decision.Price(fee.Value);
            if (request.ConfirmedAmount.HasValue && request.ConfirmedAmount != fee)
                return OperationResult.Fail(OperationError.Validation, AppText.Get("Msg_Ticket_PriceChanged"));
            if (fee is > 0 && request.PaymentMethod is not (PaymentMethod.Cash or PaymentMethod.VietQR or PaymentMethod.Card))
                return OperationResult.Fail(OperationError.Validation, AppText.Get("Msg_Ticket_InvalidPayment"));
            if (!fee.HasValue)
            {
                return OperationResult.Fail(OperationError.Validation, AppText.Get("Msg_Pass_NoPrice"));
            }

            var ticket = new MonthlyTicket
            {
                CustomerId = request.CustomerId,
                VehicleId = request.VehicleId,
                RegisteredLicensePlate = vehicle.LicensePlate,
                VehicleTypeId = vehicle.VehicleTypeId,
                DurationMonths = request.DurationMonths,
                PriceGroup = decision.Group, AppliedPercent = decision.Percent,
                MonthlyPrice = fee.Value,
                StartDate = now,
                EndDate = now.AddMonths(request.DurationMonths),
                // VT-yyyy-0001: số thứ tự trong năm, cấp trong giao dịch có khoá nhật ký nên không trùng
                TicketCode = await DocumentCodes.NextAsync(
                    db.MonthlyTickets.Select(t => t.TicketCode),
                    DocumentCodes.YearlyPrefix(DocumentCodes.MonthlyTicket, now), 4, ct),
                Status = MonthlyTicketStatus.Active,
                CreatedAt = now
            };

            db.MonthlyTickets.Add(ticket);
            await db.SaveChangesAsync(ct);

            // Ghi lịch sử cấp mới
            var history = new MonthlyTicketHistory
            {
                TicketId = ticket.TicketId,
                Action = TicketHistoryAction.Issue,
                NewVehicleId = vehicle.VehicleId,
                NewLicensePlate = vehicle.LicensePlate,
                NewEndDate = ticket.EndDate,
                AddedMonths = request.DurationMonths,
                Amount = fee.Value,
                PaymentMethod = request.PaymentMethod,
                Reason = "Cấp mới vé tháng",
                PerformedByUserId = shift.OpenedByUserId,
                CreatedAt = now
            };
            db.MonthlyTicketHistories.Add(history);
            await db.SaveChangesAsync(ct);
            await ShiftAccounting.AddMonthlyTicketFeeAsync(db, shift, history, ticket.TicketCode, ct);

            await _audit.AppendChangeAsync(db, AuditActions.TicketIssue, "MonthlyTicket", ticket.TicketId, null, TicketSnapshot(ticket), ct, new
            {
                ticket.CustomerId,
                shift.ShiftId,
                PaymentMethod = request.PaymentMethod.ToString(),
                Amount = fee.Value
            });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            return OperationResult.Ok(ticket.TicketCode);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[TicketsService.IssueTicketAsync Error]: {ex}");
            return OperationResult.Fail(OperationError.DatabaseError, AppText.Get("Msg_Pass_IssueDbError"));
        }
    }

    public async Task<OperationResult> RenewTicketAsync(RenewTicketRequest request, CancellationToken ct = default)
    {
        await DemandAsync(ct, request.TicketId.ToString());
        if (request.AddedMonths <= 0)
        {
            return OperationResult.Fail(OperationError.Validation, AppText.Get("Msg_Pass_MonthsPositive"));
        }

        try
        {
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            await using var tx = await _audit.BeginAuditedTransactionAsync(db, IsolationLevel.Serializable, ct);
            var shift = await ShiftAccounting.FindActiveShiftAsync(db, _currentUser.User?.UserId ?? 0, ct);
            if (shift == null)
                return OperationResult.Fail(OperationError.ShiftRequired, AppText.Get("Msg_Ticket_OpenShift"));

            var ticket = await db.MonthlyTickets.FirstOrDefaultAsync(t => t.TicketId == request.TicketId, ct);
            if (ticket == null)
            {
                return OperationResult.Fail(OperationError.NotFound, AppText.Get("Msg_Common_NotFound"));
            }

            if (ticket.Status == MonthlyTicketStatus.Cancelled)
            {
                return OperationResult.Fail(OperationError.Validation, AppText.Get("Msg_Pass_CancelledNoRenew"));
            }

            // Tự động tính cước từ PricingRules (không hardcode giá)
            var decision = await MonthlyQuota.EvaluateAsync(db, ticket.VehicleTypeId, ticket.CustomerId, ticket.TicketId, DateTime.UtcNow, ct);
            if (decision.Error != null || decision.Wait)
                return OperationResult.Fail(OperationError.Validation, decision.Error ?? "Hết suất. Vui lòng đăng ký danh sách chờ trên Web.");
            var fee = await CalculateTicketFeeCoreAsync(db, ticket.VehicleTypeId, request.AddedMonths, ct);
            if (fee.HasValue) fee = decision.Price(fee.Value);
            if (request.ConfirmedAmount.HasValue && request.ConfirmedAmount != fee)
                return OperationResult.Fail(OperationError.Validation, AppText.Get("Msg_Ticket_PriceChanged"));
            if (fee is > 0 && request.PaymentMethod is not (PaymentMethod.Cash or PaymentMethod.VietQR or PaymentMethod.Card))
                return OperationResult.Fail(OperationError.Validation, AppText.Get("Msg_Ticket_InvalidPayment"));
            if (!fee.HasValue)
            {
                return OperationResult.Fail(OperationError.Validation, AppText.Get("Msg_Pass_NoPrice"));
            }

            var now = DateTime.UtcNow;
            DateTime baseDate = ticket.EndDate < now ? now : ticket.EndDate;
            DateTime newEnd = baseDate.AddMonths(request.AddedMonths);

            var oldEndDate = ticket.EndDate;
            var oldSnapshot = TicketSnapshot(ticket);

            ticket.EndDate = newEnd;
            // ADR-014: gia hạn không mở khoá vé đang tạm khoá; mở khoá phải qua ToggleLockTicketAsync (có lý do + nhật ký)
            if (ticket.Status != MonthlyTicketStatus.Suspended)
            {
                ticket.Status = MonthlyTicketStatus.Active;
            }
            ticket.DurationMonths += request.AddedMonths;
            ticket.PriceGroup = decision.Group;
            ticket.AppliedPercent = decision.Percent;
            ticket.MonthlyPrice += fee.Value;

            var history = new MonthlyTicketHistory
            {
                TicketId = ticket.TicketId,
                Action = TicketHistoryAction.Renew,
                OldEndDate = oldEndDate,
                NewEndDate = newEnd,
                AddedMonths = request.AddedMonths,
                Amount = fee.Value,
                PaymentMethod = request.PaymentMethod,
                Reason = $"Gia hạn thêm {request.AddedMonths} tháng",
                PerformedByUserId = shift.OpenedByUserId,
                CreatedAt = now
            };

            db.MonthlyTicketHistories.Add(history);
            await db.SaveChangesAsync(ct);
            await ShiftAccounting.AddMonthlyTicketFeeAsync(db, shift, history, ticket.TicketCode, ct);

            await _audit.AppendChangeAsync(db, AuditActions.TicketRenew, "MonthlyTicket", ticket.TicketId, oldSnapshot, TicketSnapshot(ticket), ct, new
            {
                request.AddedMonths,
                shift.ShiftId,
                PaymentMethod = request.PaymentMethod.ToString(),
                Amount = fee.Value
            });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            return OperationResult.Ok();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[TicketsService.RenewTicketAsync Error]: {ex}");
            return OperationResult.Fail(OperationError.DatabaseError, AppText.Get("Msg_Pass_RenewDbError"));
        }
    }

    public async Task<OperationResult> ChangePlateAsync(ChangePlateRequest request, CancellationToken ct = default)
    {
        await DemandAsync(ct, request.TicketId.ToString());
        try
        {
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            await using var tx = await _audit.BeginAuditedTransactionAsync(db, IsolationLevel.Serializable, ct);
            var shift = await ShiftAccounting.FindActiveShiftAsync(db, _currentUser.User?.UserId ?? 0, ct);
            if (shift == null)
                return OperationResult.Fail(OperationError.ShiftRequired, AppText.Get("Msg_Ticket_OpenShift"));

            var ticket = await db.MonthlyTickets.FirstOrDefaultAsync(t => t.TicketId == request.TicketId, ct);
            if (ticket == null)
            {
                return OperationResult.Fail(OperationError.NotFound, AppText.Get("Msg_Common_NotFound"));
            }

            if (ticket.Status == MonthlyTicketStatus.Cancelled)
            {
                return OperationResult.Fail(OperationError.Validation, AppText.Get("Msg_Pass_CancelledNoPlate"));
            }

            if (ticket.VehicleId == request.NewVehicleId)
            {
                return OperationResult.Fail(OperationError.Validation, AppText.Get("Msg_Pass_SameVehicle"));
            }

            var newVehicle = await db.Vehicles.FirstOrDefaultAsync(v => v.VehicleId == request.NewVehicleId, ct);
            if (newVehicle == null || !newVehicle.IsActive)
            {
                return OperationResult.Fail(OperationError.NotFound, AppText.Get("Msg_Pass_NewVehicleMissing"));
            }

            if (newVehicle.VehicleTypeId != ticket.VehicleTypeId)
            {
                return OperationResult.Fail(OperationError.Validation, AppText.Get("Msg_Pass_DifferentType"));
            }

            // Kiểm tra xe mới có đang có vé Active nào khác không
            var now = DateTime.UtcNow;
            var hasActiveTicket = await db.MonthlyTickets.AnyAsync(t =>
                t.VehicleId == newVehicle.VehicleId &&
                t.TicketId != ticket.TicketId &&
                t.Status == MonthlyTicketStatus.Active &&
                t.EndDate > now, ct);
            if (hasActiveTicket)
            {
                return OperationResult.Fail(OperationError.Validation, AppText.Get("Msg_Pass_NewVehicleHasPass"));
            }

            // Kiểm tra xe mới có trong Blacklist không
            var isBlacklisted = await db.BlacklistedVehicles.AnyAsync(b => b.LicensePlate == newVehicle.LicensePlate && b.IsActive, ct);
            if (isBlacklisted)
            {
                return OperationResult.Fail(OperationError.Validation, AppText.Get("Msg_Customers_AlreadyBanned", newVehicle.LicensePlate));
            }

            var oldVehicleId = ticket.VehicleId;
            var oldPlate = ticket.RegisteredLicensePlate;
            var oldSnapshot = TicketSnapshot(ticket);

            ticket.VehicleId = newVehicle.VehicleId;
            ticket.RegisteredLicensePlate = newVehicle.LicensePlate;
            ticket.VehicleTypeId = newVehicle.VehicleTypeId;

            var history = new MonthlyTicketHistory
            {
                TicketId = ticket.TicketId,
                Action = TicketHistoryAction.ChangePlate,
                OldVehicleId = oldVehicleId,
                NewVehicleId = newVehicle.VehicleId,
                OldLicensePlate = oldPlate,
                NewLicensePlate = newVehicle.LicensePlate,
                Reason = string.IsNullOrWhiteSpace(request.Reason) ? "Đổi phương tiện / biển số" : request.Reason.Trim(),
                PerformedByUserId = shift.OpenedByUserId,
                CreatedAt = now
            };

            db.MonthlyTicketHistories.Add(history);
            await db.SaveChangesAsync(ct);

            await _audit.AppendChangeAsync(db, AuditActions.TicketChangePlate, "MonthlyTicket", ticket.TicketId, oldSnapshot, TicketSnapshot(ticket), ct, new
            {
                history.Reason
            });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            return OperationResult.Ok();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[TicketsService.ChangePlateAsync Error]: {ex}");
            return OperationResult.Fail(OperationError.DatabaseError, AppText.Get("Msg_Pass_PlateDbError"));
        }
    }

    public async Task<OperationResult> ToggleLockTicketAsync(int ticketId, string reason, CancellationToken ct = default)
    {
        await DemandAsync(ct, ticketId.ToString());
        try
        {
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            await using var tx = await _audit.BeginAuditedTransactionAsync(db, IsolationLevel.Serializable, ct);
            var shift = await ShiftAccounting.FindActiveShiftAsync(db, _currentUser.User?.UserId ?? 0, ct);
            if (shift == null)
                return OperationResult.Fail(OperationError.ShiftRequired, AppText.Get("Msg_Ticket_OpenShift"));

            var ticket = await db.MonthlyTickets.FirstOrDefaultAsync(t => t.TicketId == ticketId, ct);
            if (ticket == null)
            {
                return OperationResult.Fail(OperationError.NotFound, AppText.Get("Msg_Common_NotFound"));
            }

            if (ticket.Status == MonthlyTicketStatus.Cancelled)
            {
                return OperationResult.Fail(OperationError.Validation, AppText.Get("Msg_Pass_CancelledNoLock"));
            }

            var now = DateTime.UtcNow;
            var willLock = ticket.Status == MonthlyTicketStatus.Active;

            // Nếu chuẩn bị mở khóa (Suspended -> Active), kiểm tra xem xe này có vé Active nào khác đang còn hạn không
            if (!willLock)
            {
                var hasOtherActiveTicket = await db.MonthlyTickets.AnyAsync(t =>
                    t.VehicleId == ticket.VehicleId &&
                    t.TicketId != ticket.TicketId &&
                    t.Status == MonthlyTicketStatus.Active &&
                    t.EndDate > now, ct);

                if (hasOtherActiveTicket)
                {
                    return OperationResult.Fail(OperationError.Validation, AppText.Get("Msg_Pass_OtherActive"));
                }
            }

            var action = willLock ? TicketHistoryAction.Lock : TicketHistoryAction.Unlock;

            var oldSnapshot = TicketSnapshot(ticket);
            ticket.Status = willLock ? MonthlyTicketStatus.Suspended : MonthlyTicketStatus.Active;

            var history = new MonthlyTicketHistory
            {
                TicketId = ticket.TicketId,
                Action = action,
                Reason = string.IsNullOrWhiteSpace(reason) ? (willLock ? "Khóa vé tạm thời" : "Mở khóa vé hoạt động lại") : reason.Trim(),
                PerformedByUserId = shift.OpenedByUserId,
                CreatedAt = now
            };

            db.MonthlyTicketHistories.Add(history);
            await db.SaveChangesAsync(ct);

            await _audit.AppendChangeAsync(db, AuditActions.TicketLockToggle, "MonthlyTicket", ticket.TicketId, oldSnapshot, TicketSnapshot(ticket), ct, new
            {
                history.Reason
            });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            return OperationResult.Ok();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[TicketsService.ToggleLockTicketAsync Error]: {ex}");
            return OperationResult.Fail(OperationError.DatabaseError, AppText.Get("Msg_Pass_StatusDbError"));
        }
    }

    public async Task<OperationResult> CancelTicketAsync(int ticketId, string reason, CancellationToken ct = default)
    {
        await DemandAsync(ct, ticketId.ToString());
        try
        {
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            await using var tx = await _audit.BeginAuditedTransactionAsync(db, IsolationLevel.Serializable, ct);
            var shift = await ShiftAccounting.FindActiveShiftAsync(db, _currentUser.User?.UserId ?? 0, ct);
            if (shift == null)
                return OperationResult.Fail(OperationError.ShiftRequired, AppText.Get("Msg_Ticket_OpenShift"));

            var ticket = await db.MonthlyTickets.FirstOrDefaultAsync(t => t.TicketId == ticketId, ct);
            if (ticket == null)
            {
                return OperationResult.Fail(OperationError.NotFound, AppText.Get("Msg_Common_NotFound"));
            }

            if (ticket.Status == MonthlyTicketStatus.Cancelled)
            {
                return OperationResult.Fail(OperationError.Validation, AppText.Get("Msg_Pass_AlreadyCancelled"));
            }

            var now = DateTime.UtcNow;

            var oldSnapshot = TicketSnapshot(ticket);
            ticket.Status = MonthlyTicketStatus.Cancelled;

            var history = new MonthlyTicketHistory
            {
                TicketId = ticket.TicketId,
                Action = TicketHistoryAction.Cancel,
                Reason = string.IsNullOrWhiteSpace(reason) ? "Hủy vé tháng" : reason.Trim(),
                PerformedByUserId = shift.OpenedByUserId,
                CreatedAt = now
            };

            db.MonthlyTicketHistories.Add(history);
            await db.SaveChangesAsync(ct);

            await _audit.AppendChangeAsync(db, AuditActions.TicketCancel, "MonthlyTicket", ticket.TicketId, oldSnapshot, TicketSnapshot(ticket), ct, new
            {
                history.Reason
            });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            return OperationResult.Ok();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[TicketsService.CancelTicketAsync Error]: {ex}");
            return OperationResult.Fail(OperationError.DatabaseError, AppText.Get("Msg_Pass_CancelDbError"));
        }
    }
}

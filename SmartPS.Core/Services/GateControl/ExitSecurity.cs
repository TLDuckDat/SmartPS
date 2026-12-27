using System.Data;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using QRCoder;
using SmartPS.Constants;
using SmartPS.Data;
using SmartPS.Models.Audit;
using SmartPS.Models.Parking;
using SmartPS.Services.Audit;
using SmartPS.Services.Authorization;

namespace SmartPS.Services.GateControl;

public record ExitTicket(string Plate, DateTime Entered, string VehicleType, string Png, DateTime? Expires);
public enum ExitAction { Claim, Paper, Lock, Unlock, Request, Approve, Reissue }

public sealed class ExitSecurity(IDbContextFactory<SmartPsDbContext> factory, IAuditService audit, IAuthorizationGuard guard)
{
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    public static string Issue(ParkingSession s, bool claim, DateTime now)
    {
        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        s.ExitTokenHash = Hash(code);
        s.IsClaimToken = claim;
        s.TokenExpiresUtc = claim ? now.AddSeconds(120) : s.IsMonthlyPass ? now.AddSeconds(60) : null;
        s.ApprovedBy = null;
        s.ApprovalExpiresUtc = null;
        return code;
    }

    public static string? Verify(ParkingSession s, string? code, DateTime now, int actor)
    {
        if (s.Status != SessionStatus.Active) return "Phiên đã đóng";
        if (s.SecurityHold != null) return "XE ĐANG KHÓA • " + s.SecurityHold;
        if (s.RequestedBy.HasValue && s.ApprovedBy.HasValue && s.ApprovedBy != actor && s.ApprovalExpiresUtc > now) return null;
        if (s.RetryAfterUtc > now) return "Quá nhiều lần thử. Vui lòng chờ 1 phút.";
        if (string.IsNullOrWhiteSpace(code)) return "Cần quét QR lấy xe";
        if (!s.IsClaimToken && (s.TokenExpiresUtc == null || s.TokenExpiresUtc > now)
            && code.Length == 64 && s.ExitTokenHash == Hash(code.ToUpperInvariant())) return null;
        if (++s.FailedScans >= 5)
        {
            s.FailedScans = 0;
            s.RetryAfterUtc = now.AddMinutes(1);
        }
        return "QR không đúng hoặc đã hết hạn";
    }

    public static void Revoke(ParkingSession s)
    {
        s.ExitTokenHash = null;
        s.TokenExpiresUtc = null;
        s.ApprovalExpiresUtc = null;
        s.ApprovedBy = null;
        s.RequestedBy = null;
        s.ExceptionReason = null;
    }

    private static ExitTicket Ticket(ParkingSession s, string value)
    {
        var bytes = PngByteQRCodeHelper.GetQRCode(value, QRCodeGenerator.ECCLevel.M, 8);
        return new(s.LicensePlate, DateTime.SpecifyKind(s.CheckInTime, DateTimeKind.Utc),
            s.VehicleType?.TypeName ?? "", Convert.ToBase64String(bytes), s.TokenExpiresUtc);
    }

    public async Task<(bool Paid, string? Error)> BeforePaymentAsync(int id, int actor, string code)
    {
        await guard.DemandActorAsync(actor, Permissions.ParkingCheckOut, "ParkingSession", id.ToString());
        await using var db = await factory.CreateDbContextAsync();
        await using var tx = await audit.BeginAuditedTransactionAsync(db, IsolationLevel.Serializable);
        var session = await db.ParkingSessions.SingleAsync(s => s.SessionId == id);
        var error = Verify(session, code, DateTime.UtcNow, actor);
        if (error != null)
        {
            await audit.AppendAsync(db, new AuditEntry("Exit.Denied", AuditOutcome.Denied, "ParkingSession", id.ToString(), new { error, actor }));
            await db.SaveChangesAsync();
        }
        var paid = await db.Payments.AnyAsync(x => x.SessionId == id && x.Status == Models.Payment.PaymentStatus.Paid);
        await tx.CommitAsync();
        return (paid, error);
    }

    /// <summary>Biển số của lượt gửi ứng với mã lấy xe còn hiệu lực; null khi mã sai, đã thu hồi hoặc hết hạn.</summary>
    public async Task<string?> FindPlateAsync(int actor, string code, CancellationToken ct = default)
    {
        await guard.DemandActorAsync(actor, Permissions.ParkingCheckOut, "ParkingSession", null, ct);
        var hash = Hash(code.Trim().ToUpperInvariant());
        var now = DateTime.UtcNow;
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.ParkingSessions.AsNoTracking()
            .Where(x => x.ExitTokenHash == hash && !x.IsClaimToken && x.Status == SessionStatus.Active &&
                (x.TokenExpiresUtc == null || x.TokenExpiresUtc > now))
            .Select(x => x.LicensePlate).SingleOrDefaultAsync(ct);
    }

    public async Task<bool> HasReceivedAsync(int id)
    {
        await using var db = await factory.CreateDbContextAsync();
        return await db.ParkingSessions.AnyAsync(x => x.SessionId == id && !x.IsClaimToken &&
            x.ExitTokenHash != null && x.Status == SessionStatus.Active && x.SecurityHold == null);
    }

    public async Task<ExitTicket?> RedeemAsync(string code, CancellationToken ct)
    {
        if (code is not { Length: 64 }) return null;
        var hash = Hash(code);
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var s = await db.ParkingSessions.AsNoTracking().Include(x => x.VehicleType)
            .SingleOrDefaultAsync(x => x.ExitTokenHash == hash && x.IsClaimToken && !x.IsMonthlyPass, ct);
        if (s == null) return null;
        var token = Issue(s, false, DateTime.UtcNow);
        var changed = await db.ParkingSessions.Where(x => x.SessionId == s.SessionId && x.ExitTokenHash == hash
            && x.SecurityHold == null && x.Status == SessionStatus.Active && x.TokenExpiresUtc > DateTime.UtcNow)
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.ExitTokenHash, s.ExitTokenHash)
                .SetProperty(x => x.IsClaimToken, false).SetProperty(x => x.TokenExpiresUtc, (DateTime?)null), ct);
        if (changed != 1) return null;
        await tx.CommitAsync(ct);
        DemoCodes.Save(s, token);
        return Ticket(s, token);
    }

    public async Task<ExitTicket?> OwnerAsync(int account, int id, bool hold, CancellationToken ct)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await audit.BeginAuditedTransactionAsync(db, IsolationLevel.Serializable, ct);
        var s = await db.ParkingSessions.Include(x => x.VehicleType).SingleOrDefaultAsync(x =>
            x.SessionId == id && x.Status == SessionStatus.Active && x.CustomerId != null &&
            db.CustomerAccounts.Any(a => a.CustomerAccountId == account && a.Status == Models.Portal.CustomerAccountStatus.Active && a.CustomerId == x.CustomerId), ct);
        if (s == null || s.SecurityHold != null || (!hold && !s.IsMonthlyPass)) return null;
        if (hold) Lock(s, "Chủ xe báo khóa khẩn cấp");
        var ticket = hold ? new ExitTicket(s.LicensePlate, s.CheckInTime, "", "", null) : Ticket(s, Issue(s, false, DateTime.UtcNow));
        if (hold) await audit.AppendAsync(db, new AuditEntry("Exit.OwnerLock", AuditOutcome.Success,
            "ParkingSession", id.ToString(), new { account }), ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ticket;
    }

    private static void Lock(ParkingSession s, string reason)
    {
        Revoke(s);
        s.SecurityHold = reason;
        s.LockedAtUtc = DateTime.UtcNow;
    }

    public async Task<ExitTicket?> ActAsync(int actor, int id, ExitAction action, string reason, CancellationToken ct = default)
    {
        var permission = action switch
        {
            ExitAction.Approve or ExitAction.Unlock => Permissions.IncidentManage,
            ExitAction.Claim or ExitAction.Paper => Permissions.ParkingCheckIn,
            _ => Permissions.ParkingCheckOut
        };
        await guard.DemandActorAsync(actor, permission, "ParkingSession", id.ToString(), ct);
        await using var db = await factory.CreateDbContextAsync(ct);
        await using var tx = await audit.BeginAuditedTransactionAsync(db, IsolationLevel.Serializable, ct);
        var s = await db.ParkingSessions.Include(x => x.VehicleType).SingleAsync(x => x.SessionId == id && x.Status == SessionStatus.Active, ct);
        if (s.SecurityHold != null && action != ExitAction.Unlock) throw new InvalidOperationException("Xe đang khóa • " + s.SecurityHold);
        ExitTicket? result = null;
        string? issued = null;
        if (action is ExitAction.Claim or ExitAction.Paper)
        {
            if (s.IsMonthlyPass || (s.ExitTokenHash != null && !s.IsClaimToken) || s.RequestedBy != null ||
                s.CreatedByUserId != actor || s.CheckInTime < DateTime.UtcNow.AddMinutes(-5))
                throw new InvalidOperationException("Vé đã cấp. Khi mất mã, cần quản lý xác minh.");
            var url = await db.ParkingSettings.Select(x => x.TicketPortalUrl).FirstOrDefaultAsync(ct);
            var claim = action == ExitAction.Claim && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == "https";
            // Serialize a change to paper with a competing mobile redemption.
            if (s.IsClaimToken)
            {
                var invalidated = await db.ParkingSessions.Where(x => x.SessionId == id && x.IsClaimToken && x.ExitTokenHash == s.ExitTokenHash)
                    .ExecuteUpdateAsync(u => u.SetProperty(x => x.ExitTokenHash, (string?)null), ct);
                if (invalidated != 1) throw new InvalidOperationException("Mã đã được nhận");
            }
            var code = Issue(s, claim, DateTime.UtcNow);
            if (!claim) issued = code;
            result = Ticket(s, claim ? url!.TrimEnd('/') + "/receive-ticket#" + code : code);
        }
        else
        {
            if (string.IsNullOrWhiteSpace(reason) || reason.Length > 300) throw new InvalidOperationException("Cần lý do từ 1 đến 300 ký tự");
            switch (action)
            {
                case ExitAction.Lock: Lock(s, reason); break;
                case ExitAction.Reissue:
                    if (s.IsMonthlyPass || s.ApprovedBy == null || s.ApprovedBy == actor || s.ApprovalExpiresUtc == null ||
                        s.ApprovalExpiresUtc <= DateTime.UtcNow) throw new InvalidOperationException("Cần duyệt ngoại lệ còn hiệu lực cho vé lượt");
                    Revoke(s);
                    issued = Issue(s, false, DateTime.UtcNow);
                    result = Ticket(s, issued);
                    break;
                case ExitAction.Unlock:
                    if (s.SecurityHold == null) throw new InvalidOperationException("Xe chưa khóa");
                    s.SecurityHold = null;
                    s.LockedAtUtc = null;
                    Revoke(s);
                    break;
                case ExitAction.Request:
                    Revoke(s);
                    s.RequestedBy = actor;
                    s.ExceptionReason = reason;
                    break;
                case ExitAction.Approve:
                    if (s.RequestedBy == null || s.RequestedBy == actor || s.ApprovedBy != null)
                        throw new InvalidOperationException("Cần yêu cầu mới của nhân viên khác");
                    s.ApprovedBy = actor;
                    s.ApprovalExpiresUtc = DateTime.UtcNow.AddMinutes(5);
                    s.ExitTokenHash = null;
                    break;
                default: throw new InvalidOperationException();
            }
        }
        await audit.AppendAsync(db, new AuditEntry("Exit." + action, AuditOutcome.Success, "ParkingSession",
            id.ToString(), new { actor, reason, s.RequestedBy, s.ApprovedBy }), ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        if (issued != null) DemoCodes.Save(s, issued);
        return result;
    }
}

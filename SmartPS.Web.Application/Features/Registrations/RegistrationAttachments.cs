using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using SmartPS.Constants;
using SmartPS.Data;
using SmartPS.Models.Portal;
using SmartPS.Services.Authorization;
using SmartPS.Web.Application.Abstractions;
using SmartPS.Web.Application.Common.Results;

namespace SmartPS.Web.Application.Features.Registrations;

public sealed record AttachmentItem(int AttachmentId, AttachmentKind Kind, string ContentType, long SizeBytes, DateTime UploadedAt);

public sealed record AttachmentFile(Stream Content, string ContentType, string FileName);

/// <summary>
/// Giấy đăng ký xe đính kèm đơn (PLAN 4.4, SEC-42..45, Q3 – không nhận ảnh CCCD): tối đa 3 file × 5 MB mỗi đơn,
/// chỉ khi đơn còn chờ xử lý; file được làm sạch, quét virus, lưu ngoài web root. Khách chỉ thao tác trên đơn của mình;
/// nhân viên xem cần Registration.View.
/// </summary>
public sealed class RegistrationAttachments(
    IDbContextFactory<SmartPsDbContext> dbFactory,
    IUploadSanitizer sanitizer,
    IMalwareScanner scanner,
    IAttachmentStore store,
    IAuthorizationGuard guard,
    TimeProvider clock)
{
    public const long MaxFileBytes = 5 * 1024 * 1024;
    public const int MaxFilesPerRequest = 3;

    private static readonly RegistrationStatus[] Editable =
        [RegistrationStatus.Submitted, RegistrationStatus.UnderReview, RegistrationStatus.NeedsMoreInfo];

    public async Task<IReadOnlyList<AttachmentItem>> ListForCustomerAsync(int accountId, string requestCode, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await List(db, r => r.CustomerAccountId == accountId && r.RequestCode == requestCode).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<AttachmentItem>> ListForStaffAsync(string requestCode, CancellationToken ct)
    {
        await guard.DemandAsync(Permissions.RegistrationView, "RegistrationRequest", requestCode, ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await List(db, r => r.RequestCode == requestCode).ToListAsync(ct);
    }

    public async Task<Result<AttachmentItem>> UploadAsync(
        int accountId, string requestCode, AttachmentKind kind, byte[] content, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Length is 0 or > (int)MaxFileBytes)
        {
            return Error.Validation("Attachment.TooLarge", "Each file must be at most 5 MB.");
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var request = await db.RegistrationRequests
            .FirstOrDefaultAsync(r => r.CustomerAccountId == accountId && r.RequestCode == requestCode, ct);
        if (request is null)
        {
            return RegistrationErrors.NotFoundError();
        }

        if (!Editable.Contains(request.Status))
        {
            return RegistrationErrors.Transition();
        }

        if (await db.RegistrationAttachments.CountAsync(a => a.RequestId == request.RequestId, ct) >= MaxFilesPerRequest)
        {
            return Error.Validation("Attachment.TooMany", "At most 3 files can be attached to an application.");
        }

        var clean = sanitizer.Sanitize(content);
        if (clean is null)
        {
            return Error.Validation("Attachment.InvalidType", "Only JPEG, PNG or PDF files are accepted.");
        }

        if (!await scanner.IsCleanAsync(clean.Content, clean.Extension, ct))
        {
            return Error.Validation("Attachment.Rejected", "The file was rejected by the security scan.");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var attachment = new RegistrationAttachment
        {
            RequestId = request.RequestId,
            Kind = kind,
            StoredFileName = await store.SaveAsync(clean.Content, clean.Extension, now, ct),
            ContentType = clean.ContentType,
            SizeBytes = clean.Content.Length,
            Sha256 = SHA256.HashData(clean.Content),
            UploadedAt = now,
        };
        db.RegistrationAttachments.Add(attachment);
        await db.SaveChangesAsync(ct);
        return ToItem(attachment);
    }

    public async Task<Result> DeleteAsync(int accountId, string requestCode, int attachmentId, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var attachment = await db.RegistrationAttachments.Include(a => a.Request)
            .FirstOrDefaultAsync(a => a.AttachmentId == attachmentId && a.Request!.CustomerAccountId == accountId
                && a.Request.RequestCode == requestCode, ct);
        if (attachment is null)
        {
            return Error.NotFound("Attachment.NotFound", "The file does not exist.");
        }

        if (!Editable.Contains(attachment.Request!.Status))
        {
            return RegistrationErrors.Transition();
        }

        db.RegistrationAttachments.Remove(attachment);
        await db.SaveChangesAsync(ct);
        store.Delete(attachment.StoredFileName);
        return Result.Success();
    }

    public async Task<Result<AttachmentFile>> OpenForCustomerAsync(int accountId, string requestCode, int attachmentId, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await OpenAsync(db, a => a.AttachmentId == attachmentId && a.Request!.CustomerAccountId == accountId
            && a.Request.RequestCode == requestCode, ct);
    }

    public async Task<Result<AttachmentFile>> OpenForStaffAsync(string requestCode, int attachmentId, CancellationToken ct)
    {
        await guard.DemandAsync(Permissions.RegistrationView, "RegistrationRequest", requestCode, ct);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await OpenAsync(db, a => a.AttachmentId == attachmentId && a.Request!.RequestCode == requestCode, ct);
    }

    /// <summary>Dọn file của đơn đã đóng quá <paramref name="retention"/> (SEC-84); trả số file đã xoá.</summary>
    public async Task<int> PurgeClosedAsync(TimeSpan retention, CancellationToken ct)
    {
        var before = clock.GetUtcNow().UtcDateTime - retention;
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var stale = await db.RegistrationAttachments
            .Where(a => !Editable.Contains(a.Request!.Status) && a.Request.Status != RegistrationStatus.AwaitingPayment
                && a.Request.Status != RegistrationStatus.Paid && a.Request.UpdatedAt < before)
            .ToListAsync(ct);
        db.RegistrationAttachments.RemoveRange(stale);
        await db.SaveChangesAsync(ct);
        foreach (var attachment in stale)
        {
            store.Delete(attachment.StoredFileName);
        }

        return stale.Count;
    }

    private static IQueryable<AttachmentItem> List(SmartPsDbContext db, System.Linq.Expressions.Expression<Func<RegistrationRequest, bool>> request)
        => db.RegistrationAttachments.AsNoTracking()
            .Where(a => db.RegistrationRequests.Where(request).Select(r => r.RequestId).Contains(a.RequestId))
            .OrderBy(a => a.UploadedAt)
            .Select(a => new AttachmentItem(a.AttachmentId, a.Kind, a.ContentType, a.SizeBytes, a.UploadedAt));

    private async Task<Result<AttachmentFile>> OpenAsync(
        SmartPsDbContext db, System.Linq.Expressions.Expression<Func<RegistrationAttachment, bool>> filter, CancellationToken ct)
    {
        var attachment = await db.RegistrationAttachments.AsNoTracking().Include(a => a.Request).FirstOrDefaultAsync(filter, ct);
        if (attachment is null)
        {
            return Error.NotFound("Attachment.NotFound", "The file does not exist.");
        }

        var extension = Path.GetExtension(attachment.StoredFileName);
        return new AttachmentFile(store.OpenRead(attachment.StoredFileName), attachment.ContentType,
            $"{attachment.Request!.RequestCode}-{attachment.AttachmentId}{extension}");
    }

    private static AttachmentItem ToItem(RegistrationAttachment a) => new(a.AttachmentId, a.Kind, a.ContentType, a.SizeBytes, a.UploadedAt);
}

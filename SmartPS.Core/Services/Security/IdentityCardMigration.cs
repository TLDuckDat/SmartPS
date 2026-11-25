using Microsoft.EntityFrameworkCore;
using SmartPS.Data;

namespace SmartPS.Services.Security;

/// <summary>
/// Mã hoá số CCCD dạng rõ còn sót trong cột cũ <c>Customers.IdentityCard</c> rồi xoá giá trị rõ (chạy lại an toàn).
/// Cột cũ chỉ được xoá ở một migration sau, khi mọi máy đã chạy bản mới (PLAN.md 3.0).
/// </summary>
public static class IdentityCardMigration
{
    private const int BatchSize = 200;

    /// <returns>Số hồ sơ đã được mã hoá.</returns>
    public static async Task<int> EncryptLegacyAsync(SmartPsDbContext db, IdentityCardProtector protector, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(protector);
        if (!protector.IsConfigured)
        {
            return 0;
        }

        var total = 0;
        while (true)
        {
            var batch = await db.Customers
                .Where(c => c.LegacyIdentityCard != null)
                .OrderBy(c => c.CustomerId)
                .Take(BatchSize)
                .ToListAsync(ct);

            if (batch.Count == 0)
            {
                return total;
            }

            foreach (var customer in batch)
            {
                var value = customer.LegacyIdentityCard!;
                if (IdentityCardProtector.Normalize(value).Length > 0)
                {
                    customer.SetIdentityCard(protector.Protect(value));
                }

                customer.LegacyIdentityCard = null;
            }

            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
            total += batch.Count;
        }
    }
}

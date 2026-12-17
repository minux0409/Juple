using System.Security.Cryptography;
using System.Text;
using Juple.Application.Admin;
using Juple.Application.Retention;
using Juple.Domain.Billing;
using Juple.Domain.Retention;
using Juple.Domain.Support;
using Juple.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Juple.Infrastructure.Admin;

public sealed class AdminRetentionReadStore(JupleDbContext dbContext) : IAdminRetentionReadStore
{
    private IQueryable<AdminLegalRecordItem> Items(IQueryable<LegalRecord> records) =>
        records.Select(record => new AdminLegalRecordItem(
            record.Id,
            record.Category == LegalRecordCategory.ContractAndPayment ? "contract"
                : record.Category == LegalRecordCategory.UnclassifiedInquiry ? "unclassified" : "complaint",
            record.SourceType,
            record.SubjectPublicCode,
            record.CreatedAtUtc,
            record.RetainUntilUtc,
            dbContext.LegalHolds
                .Where(hold => hold.RecordType == LegalHold.LegalRecordType && hold.RecordId == record.Id && hold.ReleasedAtUtc == null)
                .Select(hold => (long?)hold.Id).FirstOrDefault(),
            record.Category == LegalRecordCategory.UnclassifiedInquiry
                ? record.CreatedAtUtc.AddDays(LegalRecord.UnclassifiedReviewDays) : (DateTimeOffset?)null,
            record.Category == LegalRecordCategory.UnclassifiedInquiry
                && record.CreatedAtUtc.AddDays(LegalRecord.UnclassifiedPriorityDays) < DateTimeOffset.UtcNow));

    public async Task<IReadOnlyList<AdminLegalRecordItem>> ListRecordsAsync(string? category, string? jupleId, long? beforeId, int limit, CancellationToken cancellationToken = default)
    {
        var query = dbContext.LegalRecords.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(jupleId))
        {
            var code = jupleId.Trim().ToUpperInvariant();
            query = query.Where(record => record.SubjectPublicCode == code);
        }

        if (category == "contract")
        {
            query = query.Where(record => record.Category == LegalRecordCategory.ContractAndPayment);
        }
        else if (category == "complaint")
        {
            query = query.Where(record => record.Category == LegalRecordCategory.ComplaintOrDispute);
        }
        else if (category == "unclassified")
        {
            query = query.Where(record => record.Category == LegalRecordCategory.UnclassifiedInquiry);
        }

        if (beforeId is { } before)
        {
            query = query.Where(record => record.Id < before);
        }

        return await Items(query.OrderByDescending(record => record.Id).Take(limit)).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AdminLegalRecordItem>> ListPendingReviewsAsync(int limit, CancellationToken cancellationToken = default) =>
        await Items(dbContext.LegalRecords.AsNoTracking()
                .Where(record => record.Category == LegalRecordCategory.UnclassifiedInquiry)
                .OrderBy(record => record.CreatedAtUtc).ThenBy(record => record.Id).Take(limit))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<AdminPurchaseLookupItem>> LookupPurchasesAsync(string orderNumber, int limit, CancellationToken cancellationToken = default)
    {
        var number = orderNumber.Trim();
        var query = dbContext.StorePurchases.AsNoTracking();
        // A Google Play order id gains "..N" at each renewal and only the latest is stored: any of them finds the subscription.
        if (number.StartsWith("GPA.", StringComparison.OrdinalIgnoreCase))
        {
            var order = number.Split("..")[0];
            var renewals = order + "..";
            query = query.Where(purchase => purchase.StoreOrderReference != null
                && (purchase.StoreOrderReference == order || purchase.StoreOrderReference.StartsWith(renewals)));
        }
        else
        {
            // The App Store's original transaction id is what the purchase is keyed by (stored as a hash only).
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(number));
            query = query.Where(purchase => purchase.StoreOrderReference == number
                || (purchase.Source == StoreSource.AppStore && purchase.ExternalKeyHash == hash));
        }

        var rows = await query.OrderByDescending(purchase => purchase.Id).Take(limit)
            .Select(purchase => new
            {
                purchase.Id, purchase.Source, purchase.StoreOrderReference, purchase.State, purchase.CreatedAtUtc,
                purchase.AccessEndsAtUtc, purchase.DetachedAtUtc,
                JupleId = dbContext.Users.Where(user => user.Id == purchase.UserId).Select(user => user.PublicCode).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);

        var result = new List<AdminPurchaseLookupItem>(rows.Count);
        foreach (var row in rows)
        {
            var recordId = await dbContext.LegalRecords.FromSqlInterpolated(
                    $"SELECT * FROM retention.LegalRecords AS r WHERE r.Category = 1 AND EXISTS (SELECT 1 FROM OPENJSON(r.PayloadJson, '$.storePurchaseIds') AS j WHERE CAST(j.value AS bigint) = {row.Id})")
                .AsNoTracking().Select(record => (long?)record.Id).FirstOrDefaultAsync(cancellationToken);
            result.Add(new AdminPurchaseLookupItem(row.Id, row.Source.ToString(), row.StoreOrderReference, row.State.ToString(),
                row.CreatedAtUtc, row.AccessEndsAtUtc, row.JupleId, row.DetachedAtUtc, recordId));
        }

        return result;
    }

    public async Task<AdminLegalRecordDetail?> GetRecordAsync(long id, CancellationToken cancellationToken = default)
    {
        var query = dbContext.LegalRecords.AsNoTracking().Where(record => record.Id == id);
        var item = await Items(query).SingleOrDefaultAsync(cancellationToken);
        return item is null
            ? null
            : new AdminLegalRecordDetail(item, await query.Select(record => record.PayloadJson).SingleAsync(cancellationToken));
    }

    public async Task<IReadOnlyList<AdminLegalHoldItem>> ListHoldsAsync(
        bool openOnly, string? recordType, long? recordId, long? beforeId, int limit, CancellationToken cancellationToken = default)
    {
        var query = dbContext.LegalHolds.AsNoTracking();
        if (!string.IsNullOrEmpty(recordType))
        {
            query = query.Where(hold => hold.RecordType == recordType);
        }

        if (recordId is { } record)
        {
            query = query.Where(hold => hold.RecordId == record);
        }
        if (openOnly)
        {
            query = query.Where(hold => hold.ReleasedAtUtc == null);
        }

        if (beforeId is { } before)
        {
            query = query.Where(hold => hold.Id < before);
        }

        return await query.OrderByDescending(hold => hold.Id).Take(limit)
            .Select(hold => new AdminLegalHoldItem(hold.Id, hold.RecordType, hold.RecordId, hold.Reason, hold.CreatedByAdminUserId,
                hold.CreatedAtUtc, hold.ReleasedByAdminUserId, hold.ReleasedAtUtc))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AdminAuditLogItem>> ListAuditLogsAsync(
        string? actionPrefix, string? targetType, long? beforeId, int limit, CancellationToken cancellationToken = default)
    {
        var query = dbContext.AdminAuditLogs.AsNoTracking();
        if (!string.IsNullOrEmpty(actionPrefix))
        {
            query = query.Where(log => log.Action.StartsWith(actionPrefix));
        }

        if (!string.IsNullOrEmpty(targetType))
        {
            query = query.Where(log => log.TargetType == targetType);
        }

        if (beforeId is { } before)
        {
            query = query.Where(log => log.Id < before);
        }

        return await query.OrderByDescending(log => log.Id).Take(limit)
            .Select(log => new AdminAuditLogItem(log.Id, log.AdminUserId, log.Action, log.TargetType, log.TargetId, log.Detail, log.CreatedAtUtc))
            .ToListAsync(cancellationToken);
    }

    public async Task<AdminInquiryRetention?> GetInquiryRetentionAsync(long inquiryId, CancellationToken cancellationToken = default) =>
        await dbContext.SupportInquiries.AsNoTracking().Where(inquiry => inquiry.Id == inquiryId)
            .Select(inquiry => new AdminInquiryRetention(
                inquiry.Id, inquiry.Type.ToString(), inquiry.IsConsumerDispute,
                dbContext.LegalHolds
                    .Where(hold => hold.RecordType == LegalHold.SupportInquiry && hold.RecordId == inquiry.Id && hold.ReleasedAtUtc == null)
                    .Select(hold => (long?)hold.Id).FirstOrDefault()))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<AdminUnclassifiedInquiry>> ListUnclassifiedSubscriptionInquiriesAsync(int limit, CancellationToken cancellationToken = default)
    {
        var rows = await dbContext.SupportInquiries.AsNoTracking()
            .Where(inquiry => inquiry.Type == SupportInquiryType.Subscription && inquiry.IsConsumerDispute == null)
            .OrderByDescending(inquiry => inquiry.Id).Take(limit)
            .Select(inquiry => new { inquiry.Id, inquiry.Type, inquiry.CreatedAtUtc, inquiry.AnsweredAtUtc })
            .ToListAsync(cancellationToken);
        return rows.Select(row => new AdminUnclassifiedInquiry(row.Id, row.Type.ToString(), row.CreatedAtUtc, row.AnsweredAtUtc)).ToList();
    }

    public async Task<AdminRetentionRunRecord?> GetLastRunAsync(CancellationToken cancellationToken = default) =>
        await dbContext.AdminAuditLogs.AsNoTracking()
            .Where(log => log.Action == RetentionRun.Action && log.AdminUserId == RetentionRun.SystemActor)
            .OrderByDescending(log => log.Id)
            .Select(log => new AdminRetentionRunRecord(log.CreatedAtUtc, log.Detail!))
            .FirstOrDefaultAsync(cancellationToken);
}

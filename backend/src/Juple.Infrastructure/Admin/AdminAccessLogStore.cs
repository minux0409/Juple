using System.Globalization;
using System.Text.Json;
using Juple.Application.Admin;
using Juple.Domain.Admin;
using Juple.Domain.Retention;
using Juple.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Juple.Infrastructure.Admin;

public sealed class AdminAccessLog(IServiceScopeFactory scopes, TimeProvider timeProvider) : IAdminAccessLog
{
    public async Task RecordAsync(long adminUserId, string action, string targetType, string targetId, string? detail, CancellationToken cancellationToken = default)
    {
        // Its own scope: nothing a request happened to track is saved along with the record.
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JupleDbContext>();
        db.AdminAuditLogs.Add(new AdminAuditLog(adminUserId, action, targetType, targetId, detail, timeProvider.GetUtcNow()));
        await db.SaveChangesAsync(cancellationToken);
    }
}

public sealed class AdminRecordRetentionStore(JupleDbContext dbContext) : IAdminRecordRetentionStore
{
    public async Task<bool> ClassifyInquiryAsync(long adminUserId, long inquiryId, bool? isConsumerDispute, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
    {
        var inquiry = await dbContext.SupportInquiries.SingleOrDefaultAsync(candidate => candidate.Id == inquiryId, cancellationToken);
        if (inquiry is null)
        {
            return false;
        }

        inquiry.ClassifyAsConsumerDispute(isConsumerDispute);
        Audit(adminUserId, "retention.inquiry.classified", AdminAuditTargets.SupportInquiry, inquiryId,
            "consumerDispute=" + (isConsumerDispute?.ToString().ToLowerInvariant() ?? "unclassified"), nowUtc);
        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<AdminRecordClassification> ClassifyRecordAsync(
        long adminUserId, long recordId, bool isConsumerDispute, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
    {
        var record = await dbContext.LegalRecords.SingleOrDefaultAsync(candidate => candidate.Id == recordId, cancellationToken);
        if (record is null)
        {
            return AdminRecordClassification.NotFound;
        }

        if (record.Category != LegalRecordCategory.UnclassifiedInquiry)
        {
            return AdminRecordClassification.NotUnclassified;
        }

        if (isConsumerDispute)
        {
            using var payload = JsonDocument.Parse(record.PayloadJson);
            var processed = payload.RootElement.TryGetProperty("answeredAtUtc", out var answered) && answered.ValueKind == JsonValueKind.String
                ? answered.GetDateTimeOffset()
                : record.CreatedAtUtc;
            record.ClassifyAsDispute(processed.AddYears(LegalRecord.ComplaintYears));
        }
        else
        {
            if (await dbContext.LegalHolds.AnyAsync(
                hold => hold.RecordType == LegalHold.LegalRecordType && hold.RecordId == recordId && hold.ReleasedAtUtc == null, cancellationToken))
            {
                return AdminRecordClassification.Held;
            }

            dbContext.LegalRecords.Remove(record);
        }

        Audit(adminUserId, "retention.record.classified", "LegalRecord", recordId, "consumerDispute=" + (isConsumerDispute ? "true" : "false"), nowUtc);
        await dbContext.SaveChangesAsync(cancellationToken);
        return AdminRecordClassification.Done;
    }

    public async Task<long> PlaceHoldAsync(long adminUserId, string recordType, long recordId, string reason, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
    {
        var open = await dbContext.LegalHolds.SingleOrDefaultAsync(
            hold => hold.RecordType == recordType && hold.RecordId == recordId && hold.ReleasedAtUtc == null, cancellationToken);
        if (open is not null)
        {
            return open.Id;
        }

        var placed = new LegalHold(recordType, recordId, reason, adminUserId, nowUtc);
        dbContext.LegalHolds.Add(placed);
        Audit(adminUserId, "retention.hold.placed", recordType, recordId, null, nowUtc);
        await dbContext.SaveChangesAsync(cancellationToken);
        return placed.Id;
    }

    public async Task<bool> ReleaseHoldAsync(long adminUserId, long holdId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
    {
        var hold = await dbContext.LegalHolds.SingleOrDefaultAsync(candidate => candidate.Id == holdId, cancellationToken);
        if (hold is null)
        {
            return false;
        }

        if (hold.ReleasedAtUtc is null)
        {
            hold.Release(adminUserId, nowUtc);
            Audit(adminUserId, "retention.hold.released", hold.RecordType, hold.RecordId, null, nowUtc);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return true;
    }

    private void Audit(long adminUserId, string action, string targetType, long targetId, string? detail, DateTimeOffset nowUtc) =>
        dbContext.AdminAuditLogs.Add(new AdminAuditLog(adminUserId, action, targetType, targetId.ToString(CultureInfo.InvariantCulture), detail, nowUtc));
}

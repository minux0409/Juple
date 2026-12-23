using Juple.Application.Retention;
using Juple.Domain.Billing;
using Juple.Domain.Retention;
using Juple.Domain.Safety;
using Juple.Domain.Support;
using Juple.Infrastructure.Identity;
using Juple.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Juple.Infrastructure.Retention;

/// <summary>
/// The purge steps (see <see cref="IRetentionStore"/>). Every step picks at most one batch of ids (oldest first), then changes exactly
/// those rows with ONE set-based statement that repeats the selecting condition - so a row that stopped qualifying between the two
/// (restored, re-linked, re-activated, re-opened) is skipped by the database itself, and re-running after any failure is harmless.
/// Each statement is its own transaction; nothing here ever spans batches.
/// </summary>
public sealed class RetentionStore(JupleDbContext dbContext) : IRetentionStore
{
    public async Task<int> DeleteTrialLedgerEntriesEndedBeforeAsync(DateTimeOffset trialEndedBeforeUtc, int batchSize, CancellationToken cancellationToken = default)
    {
        // A trial that has not ended has TrialEndsAtUtc in the future, so it can never satisfy the condition.
        var ids = await dbContext.TrialLedger.AsNoTracking()
            .Where(entry => entry.TrialEndsAtUtc < trialEndedBeforeUtc)
            .OrderBy(entry => entry.TrialEndsAtUtc).ThenBy(entry => entry.Id)
            .Select(entry => entry.Id).Take(batchSize).ToListAsync(cancellationToken);
        var removed = ids.Count == 0
            ? 0
            : await dbContext.TrialLedger.Where(entry => ids.Contains(entry.Id) && entry.TrialEndsAtUtc < trialEndedBeforeUtc).ExecuteDeleteAsync(cancellationToken);
        // The separate official ledger follows the existing configured retention window, not indefinite retention.
        // Share the batch budget; this does not enable the cleanup job or change its cutoff/settings.
        var remaining = batchSize - ids.Count;
        if (remaining <= 0)
        {
            return removed;
        }
        var officialIds = await dbContext.Set<MembershipTrialLedgerEntry>().AsNoTracking()
            .Where(entry => entry.TrialEndsAtUtc < trialEndedBeforeUtc)
            .OrderBy(entry => entry.TrialEndsAtUtc).ThenBy(entry => entry.Id)
            .Select(entry => entry.Id).Take(remaining).ToListAsync(cancellationToken);
        return removed + (officialIds.Count == 0 ? 0 : await dbContext.Set<MembershipTrialLedgerEntry>()
            .Where(entry => officialIds.Contains(entry.Id) && entry.TrialEndsAtUtc < trialEndedBeforeUtc)
            .ExecuteDeleteAsync(cancellationToken));
    }

    public async Task<int> DeleteExpiredAuthFlowsAsync(DateTimeOffset expiredBeforeUtc, int batchSize, CancellationToken cancellationToken = default)
    {
        var ids = await dbContext.AuthFlows.AsNoTracking().Where(flow => flow.ExpiresAtUtc < expiredBeforeUtc)
            .OrderBy(flow => flow.ExpiresAtUtc).Select(flow => flow.Id).Take(batchSize).ToListAsync(cancellationToken);
        return ids.Count == 0 ? 0 : await dbContext.AuthFlows.Where(flow => ids.Contains(flow.Id)).ExecuteDeleteAsync(cancellationToken);
    }

    public async Task<int> DeleteExpiredSessionTokensAsync(DateTimeOffset expiredBeforeUtc, int batchSize, CancellationToken cancellationToken = default)
    {
        // OpenIddict stores its instants as UTC DateTime.
        var cutoff = expiredBeforeUtc.UtcDateTime;
        var ids = await dbContext.Set<JupleOAuthToken>().AsNoTracking().Where(token => token.ExpirationDate < cutoff)
            .OrderBy(token => token.Id).Select(token => token.Id).Take(batchSize).ToListAsync(cancellationToken);
        return ids.Count == 0 ? 0 : await dbContext.Set<JupleOAuthToken>().Where(token => ids.Contains(token.Id)).ExecuteDeleteAsync(cancellationToken);
    }

    public async Task<int> DeleteEmptySessionsAsync(DateTimeOffset createdBeforeUtc, int batchSize, CancellationToken cancellationToken = default)
    {
        var cutoff = createdBeforeUtc.UtcDateTime;
        var ids = await dbContext.Set<JupleOAuthSession>().AsNoTracking()
            .Where(session => session.CreationDate < cutoff && !session.Tokens.Any())
            .OrderBy(session => session.Id).Select(session => session.Id).Take(batchSize).ToListAsync(cancellationToken);
        return ids.Count == 0
            ? 0
            : await dbContext.Set<JupleOAuthSession>().Where(session => ids.Contains(session.Id) && !session.Tokens.Any()).ExecuteDeleteAsync(cancellationToken);
    }

    public async Task<int> DeleteProviderEventsAsync(DateTimeOffset receivedBeforeUtc, int batchSize, CancellationToken cancellationToken = default)
    {
        // A notification still waiting for an operator is kept, however old.
        var ids = await dbContext.ProviderEvents.AsNoTracking()
            .Where(providerEvent => providerEvent.ReceivedAtUtc < receivedBeforeUtc
                && (providerEvent.ReviewUserId == null || providerEvent.ReviewResolvedAtUtc != null))
            .OrderBy(providerEvent => providerEvent.ReceivedAtUtc).Select(providerEvent => providerEvent.Id).Take(batchSize).ToListAsync(cancellationToken);
        return ids.Count == 0 ? 0 : await dbContext.ProviderEvents.Where(providerEvent => ids.Contains(providerEvent.Id)).ExecuteDeleteAsync(cancellationToken);
    }

    public async Task<int> DeleteAbandonedRevocationsAsync(DateTimeOffset abandonedBeforeUtc, int batchSize, CancellationToken cancellationToken = default)
    {
        var ids = await dbContext.ProviderTokens.AsNoTracking()
            .Where(token => token.RevocationAbandonedAtUtc != null && token.RevocationAbandonedAtUtc < abandonedBeforeUtc)
            .OrderBy(token => token.Id).Select(token => token.Id).Take(batchSize).ToListAsync(cancellationToken);
        return ids.Count == 0
            ? 0
            : await dbContext.ProviderTokens.Where(token => ids.Contains(token.Id) && token.RevocationAbandonedAtUtc != null)
                .ExecuteDeleteAsync(cancellationToken);
    }

    // "Ended" = the store says the purchase is over (Expired, or Revoked/refunded). OnHold, Paused, Pending and every live state are
    // excluded on purpose: they can come back or are still being re-checked. The reference time is the instant access ended; a
    // purchase that never granted access falls back to the last time it was verified.
    public async Task<int> ClearSealedPurchaseTokensAsync(DateTimeOffset accessEndedBeforeUtc, DateTimeOffset nowUtc, int batchSize, CancellationToken cancellationToken = default)
    {
        var ids = await dbContext.StorePurchases.AsNoTracking()
            .Where(purchase => purchase.VerificationHandleEncrypted != null
                && (purchase.State == StorePurchaseState.Expired || purchase.State == StorePurchaseState.Revoked)
                && (purchase.AccessEndsAtUtc ?? purchase.LatestVerifiedAtUtc) < accessEndedBeforeUtc
                && !dbContext.LegalHolds.Any(hold => hold.RecordType == LegalHold.StorePurchase && hold.RecordId == purchase.Id && hold.ReleasedAtUtc == null))
            .OrderBy(purchase => purchase.Id)
            .Select(purchase => purchase.Id).Take(batchSize).ToListAsync(cancellationToken);
        if (ids.Count == 0)
        {
            return 0;
        }

        return await dbContext.StorePurchases
            .Where(purchase => ids.Contains(purchase.Id)
                && purchase.VerificationHandleEncrypted != null
                && (purchase.State == StorePurchaseState.Expired || purchase.State == StorePurchaseState.Revoked)
                && (purchase.AccessEndsAtUtc ?? purchase.LatestVerifiedAtUtc) < accessEndedBeforeUtc)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(purchase => purchase.VerificationHandleEncrypted, (byte[]?)null)
                    .SetProperty(purchase => purchase.VerificationHandlePurgedAtUtc, nowUtc)
                    .SetProperty(purchase => purchase.UpdatedAtUtc, nowUtc),
                cancellationToken);
    }

    public async Task<int> DeleteEndedPurchaseRecordsAsync(DateTimeOffset accessEndedBeforeUtc, int batchSize, CancellationToken cancellationToken = default)
    {
        var ids = await dbContext.StorePurchases.AsNoTracking()
            .Where(purchase => (purchase.State == StorePurchaseState.Expired || purchase.State == StorePurchaseState.Revoked)
                && (purchase.AccessEndsAtUtc ?? purchase.LatestVerifiedAtUtc) < accessEndedBeforeUtc
                && !dbContext.LegalHolds.Any(hold => hold.RecordType == LegalHold.StorePurchase && hold.RecordId == purchase.Id && hold.ReleasedAtUtc == null))
            .OrderBy(purchase => purchase.Id)
            .Select(purchase => purchase.Id).Take(batchSize).ToListAsync(cancellationToken);
        return ids.Count == 0
            ? 0
            : await dbContext.StorePurchases
                .Where(purchase => ids.Contains(purchase.Id)
                    && (purchase.State == StorePurchaseState.Expired || purchase.State == StorePurchaseState.Revoked)
                    && (purchase.AccessEndsAtUtc ?? purchase.LatestVerifiedAtUtc) < accessEndedBeforeUtc)
                .ExecuteDeleteAsync(cancellationToken);
    }

    public async Task<int> DeleteProcessedStoreEventsAsync(DateTimeOffset processedBeforeUtc, int batchSize, CancellationToken cancellationToken = default)
    {
        var ids = await dbContext.StoreEvents.AsNoTracking()
            .Where(storeEvent => storeEvent.ProcessedAtUtc != null && storeEvent.ProcessedAtUtc < processedBeforeUtc)
            .OrderBy(storeEvent => storeEvent.ProcessedAtUtc).ThenBy(storeEvent => storeEvent.Id)
            .Select(storeEvent => storeEvent.Id).Take(batchSize).ToListAsync(cancellationToken);
        return ids.Count == 0
            ? 0
            : await dbContext.StoreEvents
                .Where(storeEvent => ids.Contains(storeEvent.Id) && storeEvent.ProcessedAtUtc != null && storeEvent.ProcessedAtUtc < processedBeforeUtc)
                .ExecuteDeleteAsync(cancellationToken);
    }

    public async Task<int> DeleteMergeOperationsAsync(DateTimeOffset createdBeforeUtc, int batchSize, CancellationToken cancellationToken = default)
    {
        // Cascades the memberships that merge created (CollectionMergeCreatedMemberships); the merged data itself is not touched.
        var ids = await dbContext.CollectionMergeOperations.AsNoTracking()
            .Where(operation => operation.CreatedAtUtc < createdBeforeUtc)
            .OrderBy(operation => operation.CreatedAtUtc).ThenBy(operation => operation.Id)
            .Select(operation => operation.Id).Take(batchSize).ToListAsync(cancellationToken);
        return ids.Count == 0
            ? 0
            : await dbContext.CollectionMergeOperations
                .Where(operation => ids.Contains(operation.Id) && operation.CreatedAtUtc < createdBeforeUtc)
                .ExecuteDeleteAsync(cancellationToken);
    }

    public async Task<int> DeleteSoftDeletedCollectionsAsync(DateTimeOffset deletedBeforeUtc, int batchSize, CancellationToken cancellationToken = default)
    {
        // A restored Collection has DeletedAtUtc null again, so the repeated condition skips it. Merge history that points at a
        // Collection is older than the Collection's deletion, so it was removed by the step before; a reference that is somehow
        // still there makes this statement fail for that batch (NoAction FK) and the category reports the error - never a partial delete.
        var ids = await dbContext.Collections.AsNoTracking()
            .Where(collection => collection.DeletedAtUtc != null && collection.DeletedAtUtc < deletedBeforeUtc)
            .OrderBy(collection => collection.DeletedAtUtc).ThenBy(collection => collection.Id)
            .Select(collection => collection.Id).Take(batchSize).ToListAsync(cancellationToken);
        return ids.Count == 0
            ? 0
            : await dbContext.Collections
                .Where(collection => ids.Contains(collection.Id) && collection.DeletedAtUtc != null && collection.DeletedAtUtc < deletedBeforeUtc)
                .ExecuteDeleteAsync(cancellationToken);
    }

    public async Task<int> DeleteNotificationsAsync(DateTimeOffset createdBeforeUtc, int batchSize, CancellationToken cancellationToken = default)
    {
        // Cascades the notification's push delivery rows.
        var ids = await dbContext.Notifications.AsNoTracking()
            .Where(notification => notification.CreatedAtUtc < createdBeforeUtc)
            .OrderBy(notification => notification.CreatedAtUtc).ThenBy(notification => notification.Id)
            .Select(notification => notification.Id).Take(batchSize).ToListAsync(cancellationToken);
        return ids.Count == 0
            ? 0
            : await dbContext.Notifications.Where(notification => ids.Contains(notification.Id) && notification.CreatedAtUtc < createdBeforeUtc).ExecuteDeleteAsync(cancellationToken);
    }

    public async Task<int> DeleteRecentlyOpenedLinksAsync(DateTimeOffset lastOpenedBeforeUtc, int batchSize, CancellationToken cancellationToken = default)
    {
        // Only the history row: the link, its Collections and its owner's data are untouched. Uses IX_RecentlyOpenedItems_UserId_... ordering is
        // by age, so the oldest go first; the condition is re-checked in the delete, so an entry opened again meanwhile is kept.
        var ids = await dbContext.RecentlyOpenedItems.AsNoTracking()
            .Where(entry => entry.LastOpenedAtUtc < lastOpenedBeforeUtc)
            .OrderBy(entry => entry.LastOpenedAtUtc).ThenBy(entry => entry.Id)
            .Select(entry => entry.Id).Take(batchSize).ToListAsync(cancellationToken);
        return ids.Count == 0
            ? 0
            : await dbContext.RecentlyOpenedItems.Where(entry => ids.Contains(entry.Id) && entry.LastOpenedAtUtc < lastOpenedBeforeUtc).ExecuteDeleteAsync(cancellationToken);
    }

    public async Task<int> DeleteStalePushRegistrationsAsync(DateTimeOffset lastSeenBeforeUtc, int batchSize, CancellationToken cancellationToken = default)
    {
        // A device that opens the app re-registers and moves LastSeenAtUtc forward, so an active device never matches.
        var ids = await dbContext.PushDeviceRegistrations.AsNoTracking()
            .Where(registration => registration.LastSeenAtUtc < lastSeenBeforeUtc)
            .OrderBy(registration => registration.LastSeenAtUtc).ThenBy(registration => registration.Id)
            .Select(registration => registration.Id).Take(batchSize).ToListAsync(cancellationToken);
        return ids.Count == 0
            ? 0
            : await dbContext.PushDeviceRegistrations.Where(registration => ids.Contains(registration.Id) && registration.LastSeenAtUtc < lastSeenBeforeUtc).ExecuteDeleteAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<PurgedItem>> DeleteExpiredTrashItemsAsync(DateTimeOffset deletedBeforeUtc, int batchSize, CancellationToken cancellationToken = default)
    {
        // Tracked on purpose: the delete carries the row's version, so a link restored (or otherwise changed) after it was read makes
        // the batch fail with a concurrency error instead of deleting it - and the list returned is exactly what was deleted, which is
        // what lets the caller remove those photos without ever touching a link that is still alive.
        dbContext.ChangeTracker.Clear();
        try
        {
            var expired = await dbContext.Items
                .Where(item => item.DeletedAtUtc != null && item.DeletedAtUtc < deletedBeforeUtc)
                .OrderBy(item => item.DeletedAtUtc).ThenBy(item => item.Id)
                .Take(batchSize)
                .ToListAsync(cancellationToken);
            if (expired.Count == 0)
            {
                return [];
            }

            dbContext.Items.RemoveRange(expired);
            await dbContext.SaveChangesAsync(cancellationToken);
            return expired.Select(item => new PurgedItem(item.UserId, item.Id)).ToList();
        }
        finally
        {
            dbContext.ChangeTracker.Clear();
        }
    }

    // ---- Operational records (only run when Retention:OperationalPurgeEnabled) -------------------------------------------------
    // Each category has ONE query for what is eligible, used both to delete and to show what would be deleted. Every query
    // excludes rows under an open legal hold.

    private IQueryable<SupportInquiry> EligibleInquiries(DateTimeOffset generalBeforeUtc, DateTimeOffset disputeBeforeUtc) =>
        // Only answered inquiries: an unanswered one has not been processed yet.
        // Not classified (null) is never purged: an Owner decides first, general (false) 1 year, dispute (true) 3.
        dbContext.SupportInquiries.AsNoTracking().Where(inquiry => inquiry.AnsweredAtUtc != null && inquiry.IsConsumerDispute != null
            && inquiry.AnsweredAtUtc < (inquiry.IsConsumerDispute == true ? disputeBeforeUtc : generalBeforeUtc)
            && !dbContext.LegalHolds.Any(hold => hold.RecordType == LegalHold.SupportInquiry && hold.RecordId == inquiry.Id && hold.ReleasedAtUtc == null));

    private IQueryable<ContentReport> EligibleReports(DateTimeOffset closedBeforeUtc) =>
        dbContext.ContentReports.AsNoTracking().Where(report =>
            (report.Status == ReportStatus.Reviewed || report.Status == ReportStatus.Dismissed || report.Status == ReportStatus.Actioned)
            && report.ReviewedAtUtc != null && report.ReviewedAtUtc < closedBeforeUtc
            && !dbContext.LegalHolds.Any(hold => hold.RecordType == LegalHold.ContentReport && hold.RecordId == report.Id && hold.ReleasedAtUtc == null));

    private IQueryable<Juple.Domain.Users.AccountContentTransfer> EligibleTransfers(DateTimeOffset completedBeforeUtc) =>
        dbContext.AccountContentTransfers.AsNoTracking().Where(transfer => transfer.CompletedAtUtc != null && transfer.CompletedAtUtc < completedBeforeUtc
            && !dbContext.LegalHolds.Any(hold => hold.RecordType == LegalHold.ContentTransfer && hold.RecordId == transfer.Id && hold.ReleasedAtUtc == null));

    private IQueryable<Juple.Domain.Admin.MemberDeletionRequest> EligibleDeletionRecords(DateTimeOffset closedBeforeUtc) =>
        dbContext.MemberDeletionRequests.AsNoTracking().Where(request => (request.CompletedAtUtc ?? request.ExpiresAtUtc) < closedBeforeUtc
            && !dbContext.LegalHolds.Any(hold => hold.RecordType == LegalHold.MemberDeletion && hold.RecordId == request.Id && hold.ReleasedAtUtc == null));

    private IQueryable<Juple.Domain.Admin.AdminAuditLog> EligibleAuditLogs(DateTimeOffset createdBeforeUtc) =>
        dbContext.AdminAuditLogs.AsNoTracking().Where(log => log.CreatedAtUtc < createdBeforeUtc
            && !dbContext.LegalHolds.Any(hold => hold.RecordType == LegalHold.AdminAuditLog && hold.RecordId == log.Id && hold.ReleasedAtUtc == null));

    private IQueryable<LegalRecord> EligibleLegalRecords(DateTimeOffset nowUtc) =>
        dbContext.LegalRecords.AsNoTracking().Where(record => record.RetainUntilUtc < nowUtc && record.Category != LegalRecordCategory.UnclassifiedInquiry
            && !dbContext.LegalHolds.Any(hold => hold.RecordType == LegalHold.LegalRecordType && hold.RecordId == record.Id && hold.ReleasedAtUtc == null));

    public async Task<IReadOnlyList<PurgeEligibility>> CountOperationalEligibleAsync(OperationalPurgeCutoffs cutoffs, CancellationToken cancellationToken = default) =>
    [
        new("processedInquiries", await EligibleInquiries(cutoffs.GeneralInquiryBeforeUtc, cutoffs.DisputeInquiryBeforeUtc).CountAsync(cancellationToken)),
        new("closedReports", await EligibleReports(cutoffs.ReportBeforeUtc).CountAsync(cancellationToken)),
        new("contentTransfers", await EligibleTransfers(cutoffs.TransferBeforeUtc).CountAsync(cancellationToken)),
        new("deletionRecords", await EligibleDeletionRecords(cutoffs.DeletionRecordBeforeUtc).CountAsync(cancellationToken)),
        new("adminAuditLogs", await EligibleAuditLogs(cutoffs.AuditBeforeUtc).CountAsync(cancellationToken)),
        new("legalRecords", await EligibleLegalRecords(cutoffs.NowUtc).CountAsync(cancellationToken)),
    ];

    public async Task RecordRunAsync(DateTimeOffset nowUtc, bool operationalPurgeEnabled, int purged, bool hasFailures, CancellationToken cancellationToken = default)
    {
        // What the Job itself was configured to do, so the Admin shows that and not the API's own settings.
        dbContext.AdminAuditLogs.Add(new Juple.Domain.Admin.AdminAuditLog(RetentionRun.SystemActor, RetentionRun.Action, RetentionRun.TargetType, "job",
            RetentionRun.Detail(operationalPurgeEnabled, purged, hasFailures), nowUtc));
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<int> DeleteProcessedInquiriesAsync(DateTimeOffset generalBeforeUtc, DateTimeOffset disputeBeforeUtc, int batchSize, CancellationToken cancellationToken = default)
    {
        var ids = await EligibleInquiries(generalBeforeUtc, disputeBeforeUtc).OrderBy(inquiry => inquiry.Id).Select(inquiry => inquiry.Id).Take(batchSize).ToListAsync(cancellationToken);
        return ids.Count == 0 ? 0 : await dbContext.SupportInquiries.Where(inquiry => ids.Contains(inquiry.Id)).ExecuteDeleteAsync(cancellationToken);
    }

    public async Task<int> DeleteClosedReportsAsync(DateTimeOffset closedBeforeUtc, int batchSize, CancellationToken cancellationToken = default)
    {
        var ids = await EligibleReports(closedBeforeUtc).OrderBy(report => report.Id).Select(report => report.Id).Take(batchSize).ToListAsync(cancellationToken);
        if (ids.Count == 0)
        {
            return 0;
        }

        // The warnings and results of those reports are the sanction record: they go with their report.
        await dbContext.ModerationNotices.Where(notice => notice.ReportId != null && ids.Contains(notice.ReportId.Value))
            .ExecuteDeleteAsync(cancellationToken);
        return await dbContext.ContentReports.Where(report => ids.Contains(report.Id)).ExecuteDeleteAsync(cancellationToken);
    }

    public async Task<int> DeleteContentTransfersAsync(DateTimeOffset completedBeforeUtc, int batchSize, CancellationToken cancellationToken = default)
    {
        var ids = await EligibleTransfers(completedBeforeUtc).OrderBy(transfer => transfer.Id).Select(transfer => transfer.Id).Take(batchSize).ToListAsync(cancellationToken);
        if (ids.Count == 0)
        {
            return 0;
        }

        await dbContext.AccountContentTransferChanges.Where(change => ids.Contains(change.TransferId)).ExecuteDeleteAsync(cancellationToken);
        return await dbContext.AccountContentTransfers.Where(transfer => ids.Contains(transfer.Id)).ExecuteDeleteAsync(cancellationToken);
    }

    public async Task<int> DeleteDeletionRequestRecordsAsync(DateTimeOffset closedBeforeUtc, int batchSize, CancellationToken cancellationToken = default)
    {
        var ids = await EligibleDeletionRecords(closedBeforeUtc).OrderBy(request => request.Id).Select(request => request.Id).Take(batchSize).ToListAsync(cancellationToken);
        return ids.Count == 0 ? 0 : await dbContext.MemberDeletionRequests.Where(request => ids.Contains(request.Id)).ExecuteDeleteAsync(cancellationToken);
    }

    public async Task<int> DeleteAdminAuditLogsAsync(DateTimeOffset createdBeforeUtc, int batchSize, CancellationToken cancellationToken = default)
    {
        var ids = await EligibleAuditLogs(createdBeforeUtc).OrderBy(log => log.Id).Select(log => log.Id).Take(batchSize).ToListAsync(cancellationToken);
        if (ids.Count == 0)
        {
            return 0;
        }

        // The table is append-only (trigger): the purge says who it is, on this connection, inside this transaction, and takes it back.
        var strategy = dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
            await dbContext.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key = N'juple.audit_purge', @value = 1;", cancellationToken);
            try
            {
                var removed = await dbContext.AdminAuditLogs.Where(log => ids.Contains(log.Id)).ExecuteDeleteAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return removed;
            }
            finally
            {
                await dbContext.Database.ExecuteSqlRawAsync("EXEC sys.sp_set_session_context @key = N'juple.audit_purge', @value = NULL;", CancellationToken.None);
            }
        });
    }

    public async Task<int> DeleteExpiredLegalRecordsAsync(DateTimeOffset nowUtc, int batchSize, CancellationToken cancellationToken = default)
    {
        var ids = await EligibleLegalRecords(nowUtc).OrderBy(record => record.Id).Select(record => record.Id).Take(batchSize).ToListAsync(cancellationToken);
        return ids.Count == 0 ? 0 : await dbContext.LegalRecords.Where(record => ids.Contains(record.Id)).ExecuteDeleteAsync(cancellationToken);
    }
}

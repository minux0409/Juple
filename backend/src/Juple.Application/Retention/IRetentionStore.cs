namespace Juple.Application.Retention;

/// <summary>
/// One bounded purge step per kind of data. Every method handles AT MOST <c>batchSize</c> rows in its own short transaction, returns
/// how many it handled, and is safe to repeat: the condition that selects a row is re-checked inside the same statement that changes
/// it, so a row that became live again in between (restored, re-linked, re-activated) is simply not touched, and a row can never
/// be handled twice. Live data is excluded by the conditions themselves, not by the caller.
/// </summary>
public interface IRetentionStore
{
    /// <summary>Deletes trial-ledger entries whose trial window ended before the cutoff.</summary>
    Task<int> DeleteTrialLedgerEntriesEndedBeforeAsync(DateTimeOffset trialEndedBeforeUtc, int batchSize, CancellationToken cancellationToken = default);

    /// <summary>Deletes sign-in flows that expired before the cutoff.</summary>
    Task<int> DeleteExpiredAuthFlowsAsync(DateTimeOffset expiredBeforeUtc, int batchSize, CancellationToken cancellationToken = default) => Task.FromResult(0);

    /// <summary>
    /// Deletes session tokens that expired before the cutoff. A redeemed refresh token is kept until it expires: seeing it again is
    /// how theft is detected.
    /// </summary>
    Task<int> DeleteExpiredSessionTokensAsync(DateTimeOffset expiredBeforeUtc, int batchSize, CancellationToken cancellationToken = default) => Task.FromResult(0);

    /// <summary>Deletes sessions created before the cutoff that have no token left.</summary>
    Task<int> DeleteEmptySessionsAsync(DateTimeOffset createdBeforeUtc, int batchSize, CancellationToken cancellationToken = default) => Task.FromResult(0);

    /// <summary>Deletes records of handled provider notifications received before the cutoff.</summary>
    Task<int> DeleteProviderEventsAsync(DateTimeOffset receivedBeforeUtc, int batchSize, CancellationToken cancellationToken = default) => Task.FromResult(0);

    /// <summary>Deletes revocations given up before the cutoff (their token was erased then).</summary>
    Task<int> DeleteAbandonedRevocationsAsync(DateTimeOffset abandonedBeforeUtc, int batchSize, CancellationToken cancellationToken = default) => Task.FromResult(0);

    /// <summary>Removes the sealed token (keeping the row, hash and state) of ended purchases whose access ended before the cutoff.</summary>
    Task<int> ClearSealedPurchaseTokensAsync(DateTimeOffset accessEndedBeforeUtc, DateTimeOffset nowUtc, int batchSize, CancellationToken cancellationToken = default);

    /// <summary>Deletes ended purchases whose access ended before the cutoff.</summary>
    Task<int> DeleteEndedPurchaseRecordsAsync(DateTimeOffset accessEndedBeforeUtc, int batchSize, CancellationToken cancellationToken = default);

    /// <summary>Deletes processed store notifications processed before the cutoff.</summary>
    Task<int> DeleteProcessedStoreEventsAsync(DateTimeOffset processedBeforeUtc, int batchSize, CancellationToken cancellationToken = default);

    /// <summary>Deletes merge-undo history created before the cutoff (it must go before the Collections it references).</summary>
    Task<int> DeleteMergeOperationsAsync(DateTimeOffset createdBeforeUtc, int batchSize, CancellationToken cancellationToken = default);

    /// <summary>Deletes Collections soft-deleted before the cutoff, with everything that belongs to them.</summary>
    Task<int> DeleteSoftDeletedCollectionsAsync(DateTimeOffset deletedBeforeUtc, int batchSize, CancellationToken cancellationToken = default);

    /// <summary>Deletes in-app notifications created before the cutoff.</summary>
    Task<int> DeleteNotificationsAsync(DateTimeOffset createdBeforeUtc, int batchSize, CancellationToken cancellationToken = default);

    /// <summary>Deletes recently-opened-link history entries last opened before the cutoff (the link itself is never touched).</summary>
    Task<int> DeleteRecentlyOpenedLinksAsync(DateTimeOffset lastOpenedBeforeUtc, int batchSize, CancellationToken cancellationToken = default) => Task.FromResult(0);

    /// <summary>Deletes push registrations not seen since the cutoff.</summary>
    Task<int> DeleteStalePushRegistrationsAsync(DateTimeOffset lastSeenBeforeUtc, int batchSize, CancellationToken cancellationToken = default);

    /// <summary>Deletes trashed links deleted before the cutoff and returns who owned them, so their Blobs can be removed.</summary>
    Task<IReadOnlyList<PurgedItem>> DeleteExpiredTrashItemsAsync(DateTimeOffset deletedBeforeUtc, int batchSize, CancellationToken cancellationToken = default);

    // Operational records, only when RetentionOptions.OperationalPurgeEnabled. None of these touches a record under a legal hold.

    /// <summary>Deletes answered inquiries: general ones answered before the first cutoff, complaints and disputes before the second.</summary>
    Task<int> DeleteProcessedInquiriesAsync(DateTimeOffset generalBeforeUtc, DateTimeOffset disputeBeforeUtc, int batchSize, CancellationToken cancellationToken = default) => Task.FromResult(0);

    /// <summary>Deletes closed reports, with the warnings and results sent for them.</summary>
    Task<int> DeleteClosedReportsAsync(DateTimeOffset closedBeforeUtc, int batchSize, CancellationToken cancellationToken = default) => Task.FromResult(0);

    Task<int> DeleteContentTransfersAsync(DateTimeOffset completedBeforeUtc, int batchSize, CancellationToken cancellationToken = default) => Task.FromResult(0);

    Task<int> DeleteDeletionRequestRecordsAsync(DateTimeOffset closedBeforeUtc, int batchSize, CancellationToken cancellationToken = default) => Task.FromResult(0);

    Task<int> DeleteAdminAuditLogsAsync(DateTimeOffset createdBeforeUtc, int batchSize, CancellationToken cancellationToken = default) => Task.FromResult(0);

    /// <summary>Deletes legal records whose retention period has passed.</summary>
    Task<int> DeleteExpiredLegalRecordsAsync(DateTimeOffset nowUtc, int batchSize, CancellationToken cancellationToken = default) => Task.FromResult(0);

    /// <summary>How many rows each operational purge would delete now (whether or not purging is enabled).</summary>
    Task<IReadOnlyList<PurgeEligibility>> CountOperationalEligibleAsync(OperationalPurgeCutoffs cutoffs, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<PurgeEligibility>>([]);

    /// <summary>Records one Job run (counts only).</summary>
    Task RecordRunAsync(DateTimeOffset nowUtc, bool operationalPurgeEnabled, int purged, bool hasFailures, CancellationToken cancellationToken = default) => Task.CompletedTask;
}

public sealed record PurgeEligibility(string Category, int Eligible);

/// <summary>The instant before which each operational record is past its period.</summary>
public sealed record OperationalPurgeCutoffs(
    DateTimeOffset NowUtc,
    DateTimeOffset GeneralInquiryBeforeUtc,
    DateTimeOffset DisputeInquiryBeforeUtc,
    DateTimeOffset ReportBeforeUtc,
    DateTimeOffset TransferBeforeUtc,
    DateTimeOffset DeletionRecordBeforeUtc,
    DateTimeOffset AuditBeforeUtc)
{
    public static OperationalPurgeCutoffs From(RetentionOptions options, DateTimeOffset nowUtc) => new(
        nowUtc,
        nowUtc.AddYears(-options.GeneralInquiryYears),
        nowUtc.AddYears(-Juple.Domain.Retention.LegalRecord.ComplaintYears),
        nowUtc.AddYears(-options.ReportYears),
        nowUtc.AddYears(-options.ContentTransferYears),
        nowUtc.AddYears(-options.DeletionRecordYears),
        nowUtc.AddYears(-options.AdminAuditYears));
}

/// <summary>The shape of the Job's own run record in the audit log.</summary>
public static class RetentionRun
{
    /// <summary>Not an administrator: the scheduled Job.</summary>
    public const long SystemActor = 0;
    public const string Action = "retention.job.run";
    public const string TargetType = "Retention";

    public static string Detail(bool operationalPurgeEnabled, int purged, bool hasFailures) =>
        $"operationalPurge={(operationalPurgeEnabled ? "on" : "off")};purged={purged};failures={(hasFailures ? "yes" : "no")}";
}

public sealed record PurgedItem(long UserId, long ItemId);

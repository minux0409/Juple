namespace Juple.Application.Admin;

/// <summary>Writes one record of an operator having looked at, or processed, members' personal data. Ids and names of filters only.</summary>
public interface IAdminAccessLog
{
    Task RecordAsync(long adminUserId, string action, string targetType, string targetId, string? detail, CancellationToken cancellationToken = default);
}

public sealed record AdminLegalRecordItem(
    long Id, string Category, string SourceType, string SubjectPublicCode, DateTimeOffset CreatedAtUtc, DateTimeOffset RetainUntilUtc, long? OpenHoldId,
    DateTimeOffset? ReviewDueAtUtc = null, bool PriorityReview = false);

/// <summary>A store purchase found by the number the person quotes. JupleId only while the account exists; LegalRecordId once it does not.</summary>
public sealed record AdminPurchaseLookupItem(
    long PurchaseId, string Source, string? OrderNumber, string State, DateTimeOffset CreatedAtUtc, DateTimeOffset? AccessEndsAtUtc,
    string? JupleId, DateTimeOffset? AccountDeletedAtUtc, long? LegalRecordId);

public enum AdminRecordClassification
{
    Done,
    NotFound,
    NotUnclassified,
    Held,
}

/// <summary>The kept words themselves (PayloadJson) - only for a stated purpose.</summary>
public sealed record AdminLegalRecordDetail(AdminLegalRecordItem Record, string PayloadJson);

public sealed record AdminLegalHoldItem(
    long Id, string RecordType, long RecordId, string Reason, long CreatedByAdminUserId, DateTimeOffset CreatedAtUtc,
    long? ReleasedByAdminUserId, DateTimeOffset? ReleasedAtUtc);

public sealed record AdminAuditLogItem(
    long Id, long AdminUserId, string Action, string TargetType, string TargetId, string? Detail, DateTimeOffset CreatedAtUtc);

public sealed record AdminInquiryRetention(long InquiryId, string Type, bool? IsConsumerDispute, long? OpenHoldId);

public sealed record AdminUnclassifiedInquiry(long InquiryId, string Type, DateTimeOffset CreatedAtUtc, DateTimeOffset? AnsweredAtUtc);

public sealed record AdminRetentionRunRecord(DateTimeOffset AtUtc, string Detail);

/// <summary>Read-only views of retention. Nothing here changes or deletes a record.</summary>
public interface IAdminRetentionReadStore
{
    Task<IReadOnlyList<AdminLegalRecordItem>> ListRecordsAsync(string? category, string? jupleId, long? beforeId, int limit, CancellationToken cancellationToken = default);
    /// <summary>Unclassified records of deleted accounts, the oldest (most urgent) first.</summary>
    Task<IReadOnlyList<AdminLegalRecordItem>> ListPendingReviewsAsync(int limit, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AdminPurchaseLookupItem>> LookupPurchasesAsync(string orderNumber, int limit, CancellationToken cancellationToken = default);
    Task<AdminLegalRecordDetail?> GetRecordAsync(long id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AdminLegalHoldItem>> ListHoldsAsync(bool openOnly, string? recordType, long? recordId, long? beforeId, int limit, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AdminAuditLogItem>> ListAuditLogsAsync(string? actionPrefix, string? targetType, long? beforeId, int limit, CancellationToken cancellationToken = default);
    Task<AdminInquiryRetention?> GetInquiryRetentionAsync(long inquiryId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AdminUnclassifiedInquiry>> ListUnclassifiedSubscriptionInquiriesAsync(int limit, CancellationToken cancellationToken = default);
    Task<AdminRetentionRunRecord?> GetLastRunAsync(CancellationToken cancellationToken = default);
}

/// <summary>Operator actions on what may be kept or purged: classifying a complaint and holding a record.</summary>
public interface IAdminRecordRetentionStore
{
    /// <summary>false when the inquiry does not exist.</summary>
    Task<bool> ClassifyInquiryAsync(long adminUserId, long inquiryId, bool? isConsumerDispute, DateTimeOffset nowUtc, CancellationToken cancellationToken = default);

    /// <summary>
    /// The decision on an unclassified record: a complaint or dispute is kept 3 years; a general inquiry is removed at once, as
    /// it would have been when the account was deleted. A held record is not removed.
    /// </summary>
    Task<AdminRecordClassification> ClassifyRecordAsync(long adminUserId, long recordId, bool isConsumerDispute, DateTimeOffset nowUtc, CancellationToken cancellationToken = default);

    /// <summary>The open hold's id (an already held record keeps its hold).</summary>
    Task<long> PlaceHoldAsync(long adminUserId, string recordType, long recordId, string reason, DateTimeOffset nowUtc, CancellationToken cancellationToken = default);

    /// <summary>false when there is no such hold.</summary>
    Task<bool> ReleaseHoldAsync(long adminUserId, long holdId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default);
}

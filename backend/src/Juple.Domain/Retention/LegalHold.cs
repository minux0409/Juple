namespace Juple.Domain.Retention;

/// <summary>
/// An open dispute or another legal duty: while a hold is open, the record it names is never purged automatically. Releasing it
/// keeps the row (who held what, and when).
/// </summary>
public sealed class LegalHold
{
    public const int MaxReasonLength = 256;
    public const int MaxRecordTypeLength = 32;

    public const string SupportInquiry = "supportInquiry";
    public const string ContentReport = "contentReport";
    public const string LegalRecordType = "legalRecord";
    public const string StorePurchase = "storePurchase";
    public const string ContentTransfer = "contentTransfer";
    public const string MemberDeletion = "memberDeletion";
    public const string AdminAuditLog = "adminAuditLog";

    public static readonly IReadOnlyList<string> RecordTypes =
        [SupportInquiry, ContentReport, LegalRecordType, StorePurchase, ContentTransfer, MemberDeletion, AdminAuditLog];

    private LegalHold()
    {
    }

    public LegalHold(string recordType, long recordId, string reason, long createdByAdminUserId, DateTimeOffset createdAtUtc)
    {
        RecordType = recordType;
        RecordId = recordId;
        Reason = reason;
        CreatedByAdminUserId = createdByAdminUserId;
        CreatedAtUtc = createdAtUtc;
    }

    public long Id { get; private set; }
    public string RecordType { get; private set; } = null!;
    public long RecordId { get; private set; }
    public string Reason { get; private set; } = null!;
    public long CreatedByAdminUserId { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset? ReleasedAtUtc { get; private set; }
    public long? ReleasedByAdminUserId { get; private set; }

    public void Release(long adminUserId, DateTimeOffset releasedAtUtc)
    {
        if (ReleasedAtUtc is not null)
        {
            return;
        }

        ReleasedAtUtc = releasedAtUtc;
        ReleasedByAdminUserId = adminUserId;
    }
}

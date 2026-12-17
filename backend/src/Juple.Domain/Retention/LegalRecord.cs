namespace Juple.Domain.Retention;

/// <summary>Why the law asks for a record to outlive the account (전자상거래법 시행령 제6조). Persisted - never renumber.</summary>
public enum LegalRecordCategory : byte
{
    /// <summary>계약·청약철회, 대금결제·서비스 공급: 5 years. The payment facts themselves stay in billing.StorePurchases.</summary>
    ContractAndPayment = 1,

    /// <summary>소비자 불만·분쟁 처리: 3 years.</summary>
    ComplaintOrDispute = 2,

    /// <summary>
    /// An inquiry of a deleted account that no operator had classified: held only until an Owner decides whether it is a complaint
    /// or dispute. It is never purged automatically; past <see cref="LegalRecord.UnclassifiedPriorityDays"/> it is shown first for review.
    /// </summary>
    UnclassifiedInquiry = 3,
}

/// <summary>
/// The minimum that has to remain after an account is deleted, kept apart from member data: no foreign key, no internal user id,
/// no email or name - the public Juple ID is how the person can point at it in a dispute. Nothing in the product reads it; it is
/// removed once <see cref="RetainUntilUtc"/> has passed and no hold is open (only when operational purging is enabled).
/// </summary>
public sealed class LegalRecord
{
    public const int ContractYears = 5;
    public const int ComplaintYears = 3;

    /// <summary>An unclassified inquiry should be decided within this many days of the account's deletion...</summary>
    public const int UnclassifiedReviewDays = 30;

    /// <summary>...and past this many it is shown as a priority for review. Nothing is purged because of it.</summary>
    public const int UnclassifiedPriorityDays = 90;
    public const string SupportInquirySource = "supportInquiry";
    public const string ContentReportSource = "contentReport";
    public const string SubscriptionSource = "subscription";

    private LegalRecord()
    {
    }

    public LegalRecord(
        LegalRecordCategory category, string sourceType, long sourceId, string subjectPublicCode, string payloadJson,
        DateTimeOffset createdAtUtc, DateTimeOffset retainUntilUtc)
    {
        Category = category;
        SourceType = sourceType;
        SourceId = sourceId;
        SubjectPublicCode = subjectPublicCode;
        PayloadJson = payloadJson;
        CreatedAtUtc = createdAtUtc;
        RetainUntilUtc = retainUntilUtc;
    }

    public long Id { get; private set; }
    public LegalRecordCategory Category { get; private set; }
    public string SourceType { get; private set; } = null!;
    public long SourceId { get; private set; }
    public string SubjectPublicCode { get; private set; } = null!;
    public string PayloadJson { get; private set; } = null!;
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset RetainUntilUtc { get; private set; }

    /// <summary>The operator's decision that an unclassified record is a complaint or dispute.</summary>
    public void ClassifyAsDispute(DateTimeOffset retainUntilUtc)
    {
        if (Category != LegalRecordCategory.UnclassifiedInquiry)
        {
            throw new InvalidOperationException("Only an unclassified record can be classified.");
        }

        Category = LegalRecordCategory.ComplaintOrDispute;
        RetainUntilUtc = retainUntilUtc;
    }
}

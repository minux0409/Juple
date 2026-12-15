namespace Juple.Domain.Users;

/// <summary>
/// The durable record of one operator-run, consented transfer of a person's CONTENT from an earlier (email / Entra) account to their new
/// (Google / Apple) account. It holds ids and counters only - never titles, URLs, memos, names or credentials - and has no foreign key to
/// <c>users.Users</c> on purpose: it must survive the later deletion of the earlier account. See docs/account-content-transfer.md.
/// </summary>
public sealed class AccountContentTransfer
{
    public const string StatusRunning = "Running";
    public const string StatusCompleted = "Completed";
    public const string StatusFailed = "Failed";
    public const string StatusRolledBack = "RolledBack";

    private AccountContentTransfer()
    {
    }

    public AccountContentTransfer(
        long sourceUserId, string sourcePublicCode, long targetUserId, string targetPublicCode, string operatorNote, DateTimeOffset startedAtUtc, DateTimeOffset leaseExpiresAtUtc)
    {
        SourceUserId = sourceUserId;
        SourcePublicCode = sourcePublicCode;
        TargetUserId = targetUserId;
        TargetPublicCode = targetPublicCode;
        OperatorNote = operatorNote;
        StartedAtUtc = startedAtUtc;
        LeaseExpiresAtUtc = leaseExpiresAtUtc;
        Status = StatusRunning;
    }

    public long Id { get; private set; }

    public long SourceUserId { get; private set; }

    public string SourcePublicCode { get; private set; } = null!;

    public long TargetUserId { get; private set; }

    public string TargetPublicCode { get; private set; } = null!;

    public string Status { get; private set; } = null!;

    /// <summary>Who confirmed the person's consent and how (operator-written, never personal content).</summary>
    public string OperatorNote { get; private set; } = null!;

    public string? PlanHash { get; private set; }

    /// <summary>True when THIS transfer put the earlier account under write restriction at completion (so only this transfer, or its rollback, may lift it).</summary>
    public bool SourceRestrictedByTransfer { get; set; }

    public DateTimeOffset StartedAtUtc { get; private set; }

    public DateTimeOffset LeaseExpiresAtUtc { get; set; }

    public DateTimeOffset? CompletedAtUtc { get; private set; }

    public string? FailureCode { get; private set; }

    public string? SummaryJson { get; private set; }
}

/// <summary>One recorded row of a transfer: a value that was changed (Moved), a row deliberately left with the earlier account (Skipped), or a copied blob.</summary>
public sealed class AccountContentTransferChange
{
    public const string KindMoved = "Moved";
    public const string KindSkipped = "Skipped";
    public const string KindBlobCopied = "BlobCopied";

    public long Id { get; private set; }

    public long TransferId { get; private set; }

    public string TableName { get; private set; } = null!;

    public long RowId { get; private set; }

    public string ColumnName { get; private set; } = null!;

    public string Kind { get; private set; } = null!;

    public string? PreviousValue { get; private set; }

    public string? NewValue { get; private set; }

    public AccountContentTransferChange(long transferId, string tableName, long rowId, string columnName, string kind, string? previousValue, string? newValue)
    {
        TransferId = transferId;
        TableName = tableName;
        RowId = rowId;
        ColumnName = columnName;
        Kind = kind;
        PreviousValue = previousValue;
        NewValue = newValue;
    }
}

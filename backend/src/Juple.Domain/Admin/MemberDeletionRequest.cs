namespace Juple.Domain.Admin;

/// <summary>
/// The record of one operator-handled deletion request of a member who can no longer sign in (the previous email / password
/// customers). Ids and a support reference only - never an email, a name or the code itself (only its hash).
/// </summary>
public sealed class MemberDeletionRequest
{
    public const int ReferenceMaxLength = 64;
    public const int CodeHashLength = 32;

    private MemberDeletionRequest()
    {
    }

    public MemberDeletionRequest(
        long targetUserId, long requestedByAdminUserId, string reference, byte[] codeHash, DateTimeOffset createdAtUtc, DateTimeOffset expiresAtUtc)
    {
        TargetUserId = targetUserId;
        RequestedByAdminUserId = requestedByAdminUserId;
        Reference = reference;
        CodeHash = codeHash;
        CreatedAtUtc = createdAtUtc;
        ExpiresAtUtc = expiresAtUtc;
    }

    public long Id { get; private set; }

    /// <summary>The internal id of the account. No foreign key: the record outlives the account.</summary>
    public long TargetUserId { get; private set; }

    public long RequestedByAdminUserId { get; private set; }

    /// <summary>Where the request came from (a support inquiry or ticket number).</summary>
    public string Reference { get; private set; } = null!;

    public byte[] CodeHash { get; private set; } = [];

    public int FailedAttempts { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public DateTimeOffset ExpiresAtUtc { get; private set; }

    public long? CompletedByAdminUserId { get; private set; }

    public DateTimeOffset? CompletedAtUtc { get; private set; }

    public void RecordFailedAttempt() => FailedAttempts++;

    public void Complete(long adminUserId, DateTimeOffset completedAtUtc)
    {
        CompletedByAdminUserId = adminUserId;
        CompletedAtUtc = completedAtUtc;
    }
}

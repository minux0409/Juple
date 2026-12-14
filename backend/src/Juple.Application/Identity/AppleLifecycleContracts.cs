namespace Juple.Application.Identity;

/// <summary>A verified Sign in with Apple server-to-server notification.</summary>
/// <param name="Type">Apple's own event type text.</param>
public sealed record AppleNotification(string EventId, string Type, string Subject, DateTimeOffset EventAtUtc);

/// <summary>Apple's event types (https://developer.apple.com/documentation/signinwithapple/processing-changes-for-sign-in-with-apple-accounts).</summary>
public static class AppleNotificationTypes
{
    public const string ConsentRevoked = "consent-revoked";
    public const string AccountDeleted = "account-deleted";

    /// <summary>The spelling of earlier documentation; accepted as the same event.</summary>
    public const string AccountDelete = "account-delete";

    public const string EmailDisabled = "email-disabled";
    public const string EmailEnabled = "email-enabled";
}

public static class AppleNotificationOutcomes
{
    public const string Duplicate = "duplicate";
    public const string UnknownAccount = "unknown_account";
    public const string Stale = "stale";
    public const string Ignored = "ignored";
    public const string AccountDeleted = "account_deleted";

    /// <summary>It could not be told whether the revocation is still in force: sessions ended, data kept, an operator decides.</summary>
    public const string ReviewRequired = "review_required";

    /// <summary>The account belongs to an operator: never deleted by a notification.</summary>
    public const string OperatorProtected = "operator_protected";

    public const string EmailForwardingUpdated = "email_updated";
}

public interface IAppleNotificationReader
{
    /// <summary>Signature, issuer, audience and time checks against Apple's published keys; throws <see cref="ExternalSignInException"/>.</summary>
    Task<AppleNotification> ReadAsync(string signedPayload, CancellationToken cancellationToken = default);
}

public interface IAppleNotificationStore
{
    /// <summary>Records the event and applies it in one transaction. A repeat of the same event id changes nothing.</summary>
    Task<string> ApplyAsync(AppleNotification notification, DateTimeOffset receivedAtUtc, CancellationToken cancellationToken = default);
}

/// <summary>A provider token whose account was deleted and that still has to be revoked at Apple.</summary>
public sealed record PendingAppleRevocation(long Id, string ClientId, byte[] SealedRefreshToken, int AttemptCount, DateTimeOffset RequestedAtUtc);

public sealed record AppleRevocationStats(int PendingCount, int AbandonedCount);

public interface IAppleRevocationStore
{
    Task<PendingAppleRevocation?> FindAsync(long id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<long>> ListDueIdsAsync(DateTimeOffset nowUtc, int limit, CancellationToken cancellationToken = default);

    /// <summary>Apple confirmed: the row (and the token) goes.</summary>
    Task CompleteAsync(long id, CancellationToken cancellationToken = default);

    Task RecordFailureAsync(long id, string errorCode, DateTimeOffset nextAttemptAtUtc, CancellationToken cancellationToken = default);

    /// <summary>Erases the token and marks the revocation as not done.</summary>
    Task AbandonAsync(long id, string errorCode, DateTimeOffset nowUtc, CancellationToken cancellationToken = default);

    Task<AppleRevocationStats> GetStatsAsync(CancellationToken cancellationToken = default);
}

/// <summary>What Apple says about a stored refresh token now.</summary>
public enum AppleAuthorizationState
{
    Valid,
    Revoked,

    /// <summary>Apple did not answer, or answered with something other than yes or "invalid_grant".</summary>
    Unknown,
}

public interface IAppleTokenRevoker
{
    /// <summary>Asks Apple whether the refresh token still stands (the token endpoint). Never throws for Apple's answer.</summary>
    Task<AppleAuthorizationState> CheckAsync(string refreshToken, string clientId, CancellationToken cancellationToken = default);

    /// <summary>Calls Apple's revoke endpoint as the client the token was issued to; throws <see cref="ExternalSignInException"/> otherwise.</summary>
    Task RevokeAsync(string refreshToken, string clientId, CancellationToken cancellationToken = default);
}

public sealed record AppleRevocationRunResult(bool Skipped, int Processed, int Revoked, int Failed, int Abandoned);

public interface IAppleRevocationService
{
    /// <summary>One attempt for one waiting token. Never throws; false = still waiting (or given up).</summary>
    Task<bool> TryRevokeAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>The scheduled pass over everything that is due.</summary>
    Task<AppleRevocationRunResult> RunPendingAsync(CancellationToken cancellationToken = default);
}

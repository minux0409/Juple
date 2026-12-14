namespace Juple.Domain.Identity;

/// <summary>Persisted - never renumber.</summary>
public enum AuthFlowKind : byte
{
    /// <summary>A browser round trip to Google or Apple, keyed by the state value.</summary>
    Browser = 1,

    /// <summary>A server-issued nonce for native Sign in with Apple.</summary>
    AppleNonce = 2,

    /// <summary>"Prove it is still you" for an existing session.</summary>
    Reauthentication = 3,

    /// <summary>The one-time result of a re-authentication: good for one sensitive action of one kind.</summary>
    ActionProof = 4,
}

/// <summary>What a re-authentication was asked for. Persisted - never renumber.</summary>
public enum SensitiveAction : byte
{
    DeleteAccount = 1,
    DataExport = 2,
    CollectionLockReset = 3,
}

/// <summary>
/// One sign-in in progress. It lives in SQL (not in a cookie or process memory) so any API replica can finish it, holds only hashes
/// of the values that travel through the browser, is short-lived and every step can be taken once.
/// </summary>
public sealed class AuthFlow
{
    public const int HashLength = 32;
    public const int NonceMaxLength = 64;
    public const int AuthorizeQueryMaxLength = 4000;
    public const int FailureMaxLength = 32;

    private AuthFlow()
    {
    }

    public AuthFlow(AuthFlowKind kind, byte[] keyHash, DateTimeOffset createdAtUtc, DateTimeOffset expiresAtUtc)
    {
        Kind = kind;
        KeyHash = keyHash;
        CreatedAtUtc = createdAtUtc;
        ExpiresAtUtc = expiresAtUtc;
    }

    public long Id { get; private set; }

    public AuthFlowKind Kind { get; private set; }

    /// <summary>SHA-256 of the state, nonce or re-authentication ticket.</summary>
    public byte[] KeyHash { get; private set; } = [];

    public IdentityProvider? Provider { get; init; }

    /// <summary>SHA-256 of the cookie that ties a browser flow to the browser that started it.</summary>
    public byte[]? BinderHash { get; init; }

    /// <summary>The nonce sent to the provider (browser flows).</summary>
    public string? Nonce { get; init; }

    /// <summary>The app's own authorization request, resumed after the provider answers.</summary>
    public string? AuthorizeQuery { get; init; }

    /// <summary>Re-authentication: the account that must be the one signing in, and the session it replaces.</summary>
    public long? UserId { get; init; }

    public long? SessionId { get; init; }

    /// <summary>Re-authentication and action proofs: the one kind of action this is for.</summary>
    public SensitiveAction? Purpose { get; init; }

    public byte[]? TicketHash { get; private set; }

    public long? ResultUserId { get; private set; }

    public string? Failure { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public DateTimeOffset ExpiresAtUtc { get; private set; }

    public DateTimeOffset? ConsumedAtUtc { get; private set; }

    public DateTimeOffset? TicketConsumedAtUtc { get; private set; }
}

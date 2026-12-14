namespace Juple.Domain.Identity;

/// <summary>
/// A provider refresh token kept only so it can be revoked when the account is deleted (Apple). Sealed (see
/// IProviderTokenProtector), never used to sign anyone in. It outlives its identity: deleting the account detaches it and marks it
/// for revocation, so the revocation cannot be lost with the account.
/// </summary>
public sealed class ProviderToken
{
    public const int ClientIdMaxLength = 200;
    public const int ErrorCodeMaxLength = 64;

    private ProviderToken()
    {
    }

    public ProviderToken(long socialIdentityId, IdentityProvider provider, string clientId, byte[] sealedRefreshToken, DateTimeOffset createdAtUtc)
    {
        SocialIdentityId = socialIdentityId;
        Provider = provider;
        ClientId = clientId;
        SealedRefreshToken = sealedRefreshToken;
        CreatedAtUtc = createdAtUtc;
        UpdatedAtUtc = createdAtUtc;
    }

    public long Id { get; private set; }

    public long? SocialIdentityId { get; private set; }

    public IdentityProvider Provider { get; private set; }

    /// <summary>The OAuth client the token was issued to (Apple: Services ID or bundle id) - revocation must use the same one.</summary>
    public string ClientId { get; private set; } = null!;

    public byte[] SealedRefreshToken { get; private set; } = [];

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public DateTimeOffset? RevocationRequestedAtUtc { get; private set; }

    /// <summary>
    /// SHA-256 of the provider identity, set only while a revocation is waiting: if the same person signs in again before it is done,
    /// the waiting revocation is dropped (it would end the authorization they have just given).
    /// </summary>
    public byte[]? SubjectHash { get; private set; }

    public int RevocationAttemptCount { get; private set; }

    public DateTimeOffset? NextRevocationAttemptAtUtc { get; private set; }

    /// <summary>A sanitized code (HTTP status or failure kind) - never provider content.</summary>
    public string? LastRevocationErrorCode { get; private set; }

    /// <summary>Set when every attempt failed until the deadline: the token is erased and the revocation was NOT done.</summary>
    public DateTimeOffset? RevocationAbandonedAtUtc { get; private set; }

    public void Replace(byte[] sealedRefreshToken, DateTimeOffset updatedAtUtc)
    {
        SealedRefreshToken = sealedRefreshToken;
        UpdatedAtUtc = updatedAtUtc;
    }
}

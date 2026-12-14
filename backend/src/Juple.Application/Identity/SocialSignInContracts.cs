using Juple.Domain.Billing;
using Juple.Domain.Identity;

namespace Juple.Application.Identity;

/// <summary>What a provider proved about the person, after every check on its token passed.</summary>
/// <param name="Email">Verified by the provider, for display only; null when none was given.</param>
/// <param name="RefreshToken">Only when it must be revocable later (Apple).</param>
public sealed record ProviderAuthentication(IdentityProvider Provider, string Subject, string? Email, string? RefreshToken, string ClientId);

/// <summary>The provider round trip failed or its answer could not be trusted. The code is safe to log; it holds no token or claim.</summary>
public class ExternalSignInException(string code) : Exception("External sign-in failed: " + code)
{
    public string Code { get; } = code;
}

public interface IExternalProviderClient
{
    Task<Uri> BuildAuthorizationUriAsync(IdentityProvider provider, string state, string nonce, Uri callbackUri, CancellationToken cancellationToken = default);

    Task<ProviderAuthentication> RedeemCodeAsync(IdentityProvider provider, string code, Uri callbackUri, string nonce, CancellationToken cancellationToken = default);

    Task<ProviderAuthentication> RedeemAppleNativeAsync(string identityToken, string authorizationCode, string nonce, CancellationToken cancellationToken = default);
}

public interface IProviderTokenProtector
{
    byte[] Seal(string refreshToken);

    string Open(byte[] sealedToken);
}

/// <param name="ObjectId">The account's subject in Juple tokens (ExternalIdentity under JupleIdentity.TenantId).</param>
public sealed record SocialAccount(long UserId, Guid ObjectId, IdentityProvider Provider);

public sealed record SocialSignInData(
    IdentityProvider Provider,
    string Subject,
    string? Email,
    string PreferredLocale,
    string TimeZoneId,
    DateTimeOffset NowUtc,
    byte[]? TrialIdentityHash,
    TrialWindow? TrialWindow,
    string ProviderClientId,
    byte[]? SealedRefreshToken);

public interface ISocialAccountStore
{
    Task<SocialAccount?> FindAsync(IdentityProvider provider, string subject, CancellationToken cancellationToken = default);

    Task<SocialAccount?> FindByUserIdAsync(long userId, CancellationToken cancellationToken = default);

    Task<SocialAccount?> FindByObjectIdAsync(Guid objectId, CancellationToken cancellationToken = default);

    /// <summary>The provider identity behind a Juple token's subject.</summary>
    Task<(IdentityProvider Provider, string Subject)?> FindIdentityByObjectIdAsync(Guid objectId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Signs an existing identity in or creates its account - User, ExternalIdentity, SocialIdentity, trial ledger entry and provider
    /// token in one transaction. Concurrent calls for one (provider, subject) yield one account and one trial.
    /// </summary>
    Task<SocialAccount> SignInAsync(SocialSignInData data, CancellationToken cancellationToken = default);

    /// <summary>The display email of the account, null without one.</summary>
    Task<string?> GetEmailAsync(long userId, CancellationToken cancellationToken = default);
}

public interface IAuthFlowStore
{
    Task<AuthFlow> CreateAsync(AuthFlow flow, CancellationToken cancellationToken = default);

    /// <summary>Unexpired flows only.</summary>
    Task<AuthFlow?> FindByKeyAsync(AuthFlowKind kind, byte[] keyHash, DateTimeOffset nowUtc, CancellationToken cancellationToken = default);

    Task<AuthFlow?> FindByTicketAsync(byte[] ticketHash, DateTimeOffset nowUtc, CancellationToken cancellationToken = default);

    /// <summary>True for exactly one caller.</summary>
    Task<bool> TryConsumeAsync(long flowId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default);

    Task<bool> TryConsumeTicketAsync(long flowId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default);

    Task SetResultAsync(long flowId, byte[] ticketHash, long? resultUserId, string? failure, CancellationToken cancellationToken = default);
}

/// <summary>Ending sessions. A session is one sign-in: its refresh tokens and every access token issued from them.</summary>
public interface IAuthSessionService
{
    /// <summary>Ends the session and the sessions derived from it (the share extension's).</summary>
    Task EndAsync(long sessionId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Uses up a refresh token or authorization code. Atomic across replicas: of any number of requests presenting it, exactly one
    /// gets true. False = it was already used (or revoked) - issue nothing.
    /// </summary>
    Task<bool> TryUseAsync(long tokenId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default);

    Task EndDerivedAsync(long parentSessionId, CancellationToken cancellationToken = default);
}

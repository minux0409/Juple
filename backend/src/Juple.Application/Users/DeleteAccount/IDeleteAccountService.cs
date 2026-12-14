namespace Juple.Application.Users.DeleteAccount;

/// <summary>
/// The same account deletion, asked for by the sign-in provider (Apple's notification) instead of by the person - so there is no
/// sign-in of theirs to require. The data goes inside the caller's transaction; the follow-ups only after it committed.
/// </summary>
public interface IProviderAccountDeletion
{
    Task<AccountDeletionResult> DeleteDataAsync(long userId, CancellationToken cancellationToken = default);

    /// <summary>Blob cleanup and the other durable tasks' first attempt. Never turns a committed deletion into a failure.</summary>
    Task FinishAsync(AccountDeletionResult result, CancellationToken cancellationToken = default);
}

public interface IDeleteAccountService
{
    Task DeleteAsync(long userId, CancellationToken cancellationToken = default);

    /// <summary>
    /// The user-facing deletion: only when the caller actually signed in again moments ago
    /// (authenticatedAtUtc is the server-verified auth_time of the current access token - see
    /// RecentAuthentication), otherwise RecentAuthenticationRequiredException and nothing is
    /// touched. What is deleted is exactly DeleteAsync.
    /// </summary>
    /// <returns>
    /// True when the account signed in with Apple and Apple's authorization was not revoked here and now (no token stored, or the
    /// immediate attempt did not succeed): the person should be told how to remove Juple in their Apple Account themselves. The
    /// deletion itself is complete either way.
    /// </returns>
    Task<bool> DeleteRecentlyAuthenticatedAsync(long userId, DateTimeOffset? authenticatedAtUtc, CancellationToken cancellationToken = default);
}

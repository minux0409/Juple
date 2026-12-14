using System.Security.Cryptography;
using Juple.Application.Identity;
using Juple.Application.Users.DeleteAccount;
using Juple.Domain.Identity;
using Juple.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Juple.Infrastructure.Identity;

/// <summary>
/// What each verified notification does (Apple TN3194 asks for the account's data to go on consent-revoked and account-deleted):
/// <list type="bullet">
/// <item>account-deleted: the Apple Account is gone for good - the Juple account and its data are deleted.</item>
/// <item>consent-revoked: the same, unless the person has signed in again since. A sign-in after (or within minutes of) the event
/// is not enough to tell, so Apple is asked whether the stored refresh token still stands: it stands - they consented again, the
/// message is old; "invalid_grant" - the revocation is in force, delete; no token to ask with - nothing is deleted, the sessions end
/// and it is left for an operator; Apple does not answer - nothing is recorded, so that a redelivery is handled again.</item>
/// <item>email-disabled / email-enabled: only whether the relay forwards mail.</item>
/// </list>
/// Only the Apple identity with the notification's subject is ever touched - never a Google or Entra account, never an operator's,
/// and never an account created after the event (the person deleted theirs and signed up again).
/// </summary>
public sealed class AppleNotificationStore(
    JupleDbContext dbContext,
    IAppleTokenRevoker apple,
    IProviderTokenProtector protector,
    IProviderAccountDeletion accountDeletion) : IAppleNotificationStore
{
    /// <summary>Our clock and Apple's: a sign-in this close before the event is treated as possibly after it.</summary>
    private static readonly TimeSpan Skew = TimeSpan.FromMinutes(5);

    /// <summary>What Apple was asked before the transaction, and for which state of the account.</summary>
    private sealed record Checked(DateTimeOffset LastSignInAtUtc, AppleAuthorizationState? State);

    public async Task<string> ApplyAsync(AppleNotification notification, DateTimeOffset receivedAtUtc, CancellationToken cancellationToken = default)
    {
        // Asked outside the transaction: no lock is held while Apple answers.
        var authorization = await CheckAuthorizationAsync(notification, cancellationToken);

        AccountDeletionResult? deletion = null;
        string outcome;
        await using (var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken))
        {
            // The same lock as sign-in: a sign-in of this identity and its notification never interleave.
            await SocialAccountStore.LockIdentityAsync(dbContext, IdentityProvider.Apple, notification.Subject, cancellationToken);
            if (await SeenAsync(notification, cancellationToken))
            {
                return AppleNotificationOutcomes.Duplicate;
            }

            long? reviewUserId;
            (outcome, deletion, reviewUserId) = await ApplyToAccountAsync(notification, authorization, cancellationToken);
            var handled = new ProviderEvent(
                IdentityProvider.Apple, notification.EventId, notification.Type, notification.EventAtUtc, receivedAtUtc, outcome);
            if (reviewUserId is { } userToReview)
            {
                handled.RequireReview(userToReview);
            }

            dbContext.ProviderEvents.Add(handled);
            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        if (deletion is not null)
        {
            await accountDeletion.FinishAsync(deletion, cancellationToken);
        }

        return outcome;
    }

    private Task<bool> SeenAsync(AppleNotification notification, CancellationToken cancellationToken) =>
        dbContext.ProviderEvents.AnyAsync(
            seen => seen.Provider == IdentityProvider.Apple && seen.EventId == notification.EventId, cancellationToken);

    private IQueryable<SocialIdentity> Identity(AppleNotification notification) => dbContext.SocialIdentities.Where(
        identity => identity.Provider == IdentityProvider.Apple && identity.Subject == notification.Subject);

    private static bool SignedInSince(SocialIdentity social, AppleNotification notification) =>
        social.LastSignInAtUtc > notification.EventAtUtc - Skew;

    private async Task<Checked?> CheckAuthorizationAsync(AppleNotification notification, CancellationToken cancellationToken)
    {
        if (notification.Type != AppleNotificationTypes.ConsentRevoked || await SeenAsync(notification, cancellationToken))
        {
            return null;
        }

        var social = await Identity(notification).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (social is null || notification.EventAtUtc < social.CreatedAtUtc || !SignedInSince(social, notification))
        {
            return null;
        }

        var tokens = await dbContext.ProviderTokens.AsNoTracking()
            .Where(token => token.SocialIdentityId == social.Id)
            .Select(token => new { token.ClientId, token.SealedRefreshToken })
            .ToListAsync(cancellationToken);
        if (tokens.Count == 0)
        {
            return new Checked(social.LastSignInAtUtc, null);
        }

        var state = AppleAuthorizationState.Revoked;
        foreach (var token in tokens)
        {
            AppleAuthorizationState answer;
            try
            {
                answer = await apple.CheckAsync(protector.Open(token.SealedRefreshToken!), token.ClientId, cancellationToken);
            }
            catch (CryptographicException)
            {
                answer = AppleAuthorizationState.Unknown;
            }

            if (answer == AppleAuthorizationState.Valid)
            {
                return new Checked(social.LastSignInAtUtc, AppleAuthorizationState.Valid);
            }

            if (answer == AppleAuthorizationState.Unknown)
            {
                state = AppleAuthorizationState.Unknown;
            }
        }

        return new Checked(social.LastSignInAtUtc, state);
    }

    private async Task<(string Outcome, AccountDeletionResult? Deletion, long? ReviewUserId)> ApplyToAccountAsync(
        AppleNotification notification, Checked? authorization, CancellationToken cancellationToken)
    {
        var deleted = notification.Type is AppleNotificationTypes.AccountDeleted or AppleNotificationTypes.AccountDelete;
        var email = notification.Type is AppleNotificationTypes.EmailDisabled or AppleNotificationTypes.EmailEnabled;
        if (!deleted && !email && notification.Type != AppleNotificationTypes.ConsentRevoked)
        {
            return (AppleNotificationOutcomes.Ignored, null, null);
        }

        var social = await Identity(notification).SingleOrDefaultAsync(cancellationToken);
        if (social is null)
        {
            return (AppleNotificationOutcomes.UnknownAccount, null, null);
        }

        if (email)
        {
            return (social.TryRecordEmailForwarding(notification.Type == AppleNotificationTypes.EmailDisabled, notification.EventAtUtc)
                ? AppleNotificationOutcomes.EmailForwardingUpdated
                : AppleNotificationOutcomes.Stale, null, null);
        }

        // An account made after the event is another account of the same person: the event was about the one they had before.
        if (notification.EventAtUtc < social.CreatedAtUtc)
        {
            return (AppleNotificationOutcomes.Stale, null, null);
        }

        if (!deleted && SignedInSince(social, notification))
        {
            // Apple's answer belongs to the sign-in it was asked about; a newer one (or none asked) means asking again.
            if (authorization is null || authorization.LastSignInAtUtc != social.LastSignInAtUtc
                || authorization.State == AppleAuthorizationState.Unknown)
            {
                throw new ExternalSignInException("authorization_undetermined");
            }

            if (authorization.State == AppleAuthorizationState.Valid)
            {
                return (AppleNotificationOutcomes.Stale, null, null);
            }

            if (authorization.State is null)
            {
                await EndSessionsAsync(social.UserId, cancellationToken);
                return (AppleNotificationOutcomes.ReviewRequired, null, social.UserId);
            }
        }

        // Apple has already invalidated the tokens: nothing is left to revoke.
        await dbContext.ProviderTokens.Where(token => token.SocialIdentityId == social.Id).ExecuteDeleteAsync(cancellationToken);
        if (await dbContext.AdminUsers.AnyAsync(admin => admin.UserId == social.UserId, cancellationToken))
        {
            await EndSessionsAsync(social.UserId, cancellationToken);
            if (deleted)
            {
                social.RecordProviderAccountDeleted(notification.EventAtUtc);
            }

            return (AppleNotificationOutcomes.OperatorProtected, null, social.UserId);
        }

        var userId = social.UserId;
        // The deletion removes the rows with set-based statements: nothing tracked may be written back afterwards.
        dbContext.ChangeTracker.Clear();
        return (AppleNotificationOutcomes.AccountDeleted, await accountDeletion.DeleteDataAsync(userId, cancellationToken), null);
    }

    private async Task EndSessionsAsync(long userId, CancellationToken cancellationToken)
    {
        var subjects = (await dbContext.ExternalIdentities.AsNoTracking()
            .Where(identity => identity.UserId == userId && identity.TenantId == JupleIdentity.TenantId)
            .Select(identity => identity.ObjectId)
            .ToListAsync(cancellationToken))
            .Select(objectId => objectId.ToString("D"))
            .ToList();
        if (subjects.Count == 0)
        {
            return;
        }

        await dbContext.Set<JupleOAuthSession>().Where(session => subjects.Contains(session.Subject!))
            .ExecuteUpdateAsync(setters => setters.SetProperty(session => session.Status, Statuses.Revoked), cancellationToken);
        await dbContext.Set<JupleOAuthToken>().Where(token => subjects.Contains(token.Subject!))
            .ExecuteUpdateAsync(setters => setters.SetProperty(token => token.Status, Statuses.Revoked), cancellationToken);
    }
}

using System.Security.Cryptography;
using Juple.Application.Identity;
using Microsoft.Extensions.Logging;

namespace Juple.Infrastructure.Identity;

/// <summary>
/// Revokes the Apple token of a deleted account. The account deletion never waits for Apple: the token is detached in the deletion
/// transaction, tried once right after, and then by the scheduled Job with a growing delay. After
/// <see cref="JupleAuthOptions.AppleRevocationDeadlineDays"/> without success the token is erased and the row stays marked as NOT
/// revoked (logged as an error) - a failure is never recorded as success.
/// </summary>
public sealed class AppleRevocationService(
    IAppleRevocationStore store,
    IAppleTokenRevoker revoker,
    IProviderTokenProtector protector,
    JupleAuthOptions options,
    TimeProvider timeProvider,
    ILogger<AppleRevocationService> logger) : IAppleRevocationService
{
    private const int BatchLimit = 50;
    private static readonly TimeSpan FirstDelay = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan MaxDelay = TimeSpan.FromHours(6);

    public async Task<bool> TryRevokeAsync(long id, CancellationToken cancellationToken = default)
    {
        if (!options.CanRevokeAppleTokens)
        {
            // Not configured here: the row waits (the Job reports how many do).
            return false;
        }

        try
        {
            var pending = await store.FindAsync(id, cancellationToken);
            return pending is null || await AttemptAsync(pending, cancellationToken) == Attempt.Revoked;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Never turns an already committed account deletion into an error for the caller.
            logger.LogWarning("account.apple-revocation.error Type={Type}", exception.GetType().Name);
            return false;
        }
    }

    public async Task<AppleRevocationRunResult> RunPendingAsync(CancellationToken cancellationToken = default)
    {
        if (!options.CanRevokeAppleTokens)
        {
            return new AppleRevocationRunResult(true, 0, 0, 0, 0);
        }

        int revoked = 0, failed = 0, abandoned = 0;
        foreach (var id in await store.ListDueIdsAsync(timeProvider.GetUtcNow(), BatchLimit, cancellationToken))
        {
            if (await store.FindAsync(id, cancellationToken) is not { } pending)
            {
                continue;
            }

            switch (await AttemptAsync(pending, cancellationToken))
            {
                case Attempt.Revoked: revoked++; break;
                case Attempt.Abandoned: abandoned++; break;
                default: failed++; break;
            }
        }

        return new AppleRevocationRunResult(false, revoked + failed + abandoned, revoked, failed, abandoned);
    }

    private enum Attempt
    {
        Revoked,
        Failed,
        Abandoned,
    }

    private async Task<Attempt> AttemptAsync(PendingAppleRevocation pending, CancellationToken cancellationToken)
    {
        string code;
        try
        {
            await revoker.RevokeAsync(protector.Open(pending.SealedRefreshToken), pending.ClientId, cancellationToken);
            await store.CompleteAsync(pending.Id, cancellationToken);
            logger.LogInformation("account.apple-revocation.completed");
            return Attempt.Revoked;
        }
        catch (ExternalSignInException exception)
        {
            code = exception.Code;
        }
        catch (CryptographicException)
        {
            code = "token_unreadable";
        }

        var now = timeProvider.GetUtcNow();
        if (now - pending.RequestedAtUtc >= TimeSpan.FromDays(JupleAuthOptions.AppleRevocationDeadlineDays))
        {
            await store.AbandonAsync(pending.Id, code, now, cancellationToken);
            logger.LogError("account.apple-revocation.abandoned Code={Code} Attempts={Attempts}", code, pending.AttemptCount + 1);
            return Attempt.Abandoned;
        }

        var delay = TimeSpan.FromTicks(Math.Min(FirstDelay.Ticks << Math.Min(pending.AttemptCount, 10), MaxDelay.Ticks));
        await store.RecordFailureAsync(pending.Id, code, now + delay, cancellationToken);
        logger.LogWarning("account.apple-revocation.failed Code={Code} Attempts={Attempts}", code, pending.AttemptCount + 1);
        return Attempt.Failed;
    }
}

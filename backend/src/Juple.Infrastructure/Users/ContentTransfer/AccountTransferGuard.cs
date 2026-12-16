using Juple.Application.Users;
using Juple.Domain.Users;
using Juple.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Juple.Infrastructure.Users.ContentTransfer;

/// <summary>
/// The write protection of an account that a content transfer is working on: the <c>Running</c> ledger record (which outlives a crashed run,
/// until recovery) and the account's write lock (which also covers a rollback, and drains the requests already under way). Not cached.
/// </summary>
public sealed class AccountTransferGuard(JupleDbContext dbContext) : IAccountTransferGuard
{
    public async Task<bool> IsTransferInProgressAsync(long userId, CancellationToken cancellationToken = default) =>
        await IsRunningAsync(userId, cancellationToken)
        || await AccountWriteLease.IsHeldExclusivelyElsewhereAsync(dbContext, userId, cancellationToken);

    public async Task<IAsyncDisposable?> TryBeginWriteAsync(long userId, CancellationToken cancellationToken = default)
    {
        var lease = await AccountWriteLease.TryAcquireAsync(dbContext, [userId], exclusive: false, TimeSpan.Zero, cancellationToken);
        if (lease is null)
        {
            return null;
        }

        try
        {
            // Read AFTER the lock: a transfer records itself first and only then waits for this lock.
            if (!await IsRunningAsync(userId, cancellationToken))
            {
                return lease;
            }
        }
        catch
        {
            await lease.DisposeAsync();
            throw;
        }

        await lease.DisposeAsync();
        return null;
    }

    private Task<bool> IsRunningAsync(long userId, CancellationToken cancellationToken) =>
        dbContext.AccountContentTransfers.AsNoTracking().AnyAsync(
            transfer => transfer.Status == AccountContentTransfer.StatusRunning
                && (transfer.SourceUserId == userId || transfer.TargetUserId == userId),
            cancellationToken);
}

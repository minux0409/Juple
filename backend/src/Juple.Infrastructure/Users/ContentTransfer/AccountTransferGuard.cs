using Juple.Application.Users;
using Juple.Domain.Users;
using Juple.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Juple.Infrastructure.Users.ContentTransfer;

/// <summary>One indexed lookup on the transfer ledger (filtered unique indexes on source and target). Not cached: it must see a run start at once.</summary>
public sealed class AccountTransferGuard(JupleDbContext dbContext) : IAccountTransferGuard
{
    public Task<bool> IsTransferInProgressAsync(long userId, CancellationToken cancellationToken = default) =>
        dbContext.AccountContentTransfers.AsNoTracking().AnyAsync(
            transfer => transfer.Status == AccountContentTransfer.StatusRunning
                && (transfer.SourceUserId == userId || transfer.TargetUserId == userId),
            cancellationToken);
}

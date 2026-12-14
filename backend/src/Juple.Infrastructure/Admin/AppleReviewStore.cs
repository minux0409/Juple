using System.Globalization;
using Juple.Application.Admin;
using Juple.Domain.Admin;
using Juple.Domain.Identity;
using Juple.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Juple.Infrastructure.Admin;

public sealed class AppleReviewStore(JupleDbContext dbContext) : IAppleReviewStore
{
    public async Task<IReadOnlyList<AppleReviewItem>> ListOpenAsync(int limit, CancellationToken cancellationToken = default) =>
        await (
            from seen in Open().AsNoTracking()
            join user in dbContext.Users on seen.ReviewUserId equals user.Id
            orderby seen.ReceivedAtUtc, seen.Id
            select new AppleReviewItem(seen.Id, user.PublicCode, seen.Type, seen.Outcome, seen.EventAtUtc, seen.ReceivedAtUtc))
            .Take(limit)
            .ToListAsync(cancellationToken);

    public async Task<(int Count, DateTimeOffset? OldestReceivedAtUtc)> GetOpenStatsAsync(CancellationToken cancellationToken = default)
    {
        var count = await Open().CountAsync(cancellationToken);
        return (count, count == 0 ? null : await Open().MinAsync(seen => seen.ReceivedAtUtc, cancellationToken));
    }

    public async Task<bool> ResolveAsync(long id, long adminUserId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var resolved = await Open().Where(seen => seen.Id == id)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(seen => seen.ReviewResolvedAtUtc, nowUtc)
                .SetProperty(seen => seen.ReviewResolution, ProviderReviewResolutions.OperatorChecked), cancellationToken);
        if (resolved == 0)
        {
            return false;
        }

        dbContext.AdminAuditLogs.Add(new AdminAuditLog(
            adminUserId, AdminAuditActions.AppleReviewResolved, AdminAuditTargets.ProviderEvent,
            id.ToString(CultureInfo.InvariantCulture), null, nowUtc));
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private IQueryable<ProviderEvent> Open() =>
        dbContext.ProviderEvents.Where(seen => seen.ReviewUserId != null && seen.ReviewResolvedAtUtc == null);
}

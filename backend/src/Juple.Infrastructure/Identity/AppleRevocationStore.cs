using Juple.Application.Identity;
using Juple.Domain.Identity;
using Juple.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Juple.Infrastructure.Identity;

public sealed class AppleRevocationStore(JupleDbContext dbContext) : IAppleRevocationStore
{
    public Task<PendingAppleRevocation?> FindAsync(long id, CancellationToken cancellationToken = default) =>
        Waiting().Where(token => token.Id == id)
            .Select(token => new PendingAppleRevocation(
                token.Id, token.ClientId, token.SealedRefreshToken, token.RevocationAttemptCount, token.RevocationRequestedAtUtc!.Value))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<long>> ListDueIdsAsync(DateTimeOffset nowUtc, int limit, CancellationToken cancellationToken = default) =>
        await Waiting().Where(token => token.NextRevocationAttemptAtUtc == null || token.NextRevocationAttemptAtUtc <= nowUtc)
            .OrderBy(token => token.RevocationRequestedAtUtc).ThenBy(token => token.Id)
            .Select(token => token.Id).Take(limit).ToListAsync(cancellationToken);

    public Task CompleteAsync(long id, CancellationToken cancellationToken = default) =>
        dbContext.ProviderTokens.Where(token => token.Id == id && token.RevocationRequestedAtUtc != null).ExecuteDeleteAsync(cancellationToken);

    public Task RecordFailureAsync(long id, string errorCode, DateTimeOffset nextAttemptAtUtc, CancellationToken cancellationToken = default) =>
        dbContext.ProviderTokens.Where(token => token.Id == id && token.RevocationRequestedAtUtc != null)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(token => token.RevocationAttemptCount, token => token.RevocationAttemptCount + 1)
                .SetProperty(token => token.NextRevocationAttemptAtUtc, nextAttemptAtUtc)
                .SetProperty(token => token.LastRevocationErrorCode, Short(errorCode)), cancellationToken);

    public Task AbandonAsync(long id, string errorCode, DateTimeOffset nowUtc, CancellationToken cancellationToken = default) =>
        dbContext.ProviderTokens.Where(token => token.Id == id && token.RevocationRequestedAtUtc != null)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(token => token.RevocationAttemptCount, token => token.RevocationAttemptCount + 1)
                .SetProperty(token => token.LastRevocationErrorCode, Short(errorCode))
                .SetProperty(token => token.RevocationAbandonedAtUtc, nowUtc)
                .SetProperty(token => token.SealedRefreshToken, Array.Empty<byte>())
                .SetProperty(token => token.SubjectHash, (byte[]?)null), cancellationToken);

    public async Task<AppleRevocationStats> GetStatsAsync(CancellationToken cancellationToken = default) =>
        new(
            await Waiting().CountAsync(cancellationToken),
            await dbContext.ProviderTokens.CountAsync(token => token.RevocationAbandonedAtUtc != null, cancellationToken));

    private IQueryable<ProviderToken> Waiting() =>
        dbContext.ProviderTokens.AsNoTracking()
            .Where(token => token.RevocationRequestedAtUtc != null && token.RevocationAbandonedAtUtc == null);

    private static string Short(string code) => code.Length <= ProviderToken.ErrorCodeMaxLength ? code : code[..ProviderToken.ErrorCodeMaxLength];
}

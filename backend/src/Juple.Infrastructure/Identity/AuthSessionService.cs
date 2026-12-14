using Juple.Application.Identity;
using Juple.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Juple.Infrastructure.Identity;

/// <summary>
/// Marks a session and its tokens revoked directly in SQL. Token validation reads both on every request (entry validation, no
/// entity caching), so every API replica refuses the session's access tokens from the next request on.
/// </summary>
public sealed class AuthSessionService(JupleDbContext dbContext) : IAuthSessionService
{
    public Task EndAsync(long sessionId, CancellationToken cancellationToken = default) =>
        RevokeAsync(session => session.Id == sessionId || session.ParentSessionId == sessionId, cancellationToken);

    public async Task<bool> TryUseAsync(long tokenId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default)
    {
        var usedAt = nowUtc.UtcDateTime;
        // Only the use date is claimed here: the status is OpenIddict's to change when it issues the successor (changing it first
        // makes it refuse to). A token that was used has a date from then on, so no second claim can succeed.
        return await dbContext.Set<JupleOAuthToken>()
            .Where(token => token.Id == tokenId && token.Status == Statuses.Valid && token.RedemptionDate == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(token => token.RedemptionDate, usedAt), cancellationToken) == 1;
    }

    public Task EndDerivedAsync(long parentSessionId, CancellationToken cancellationToken = default) =>
        RevokeAsync(session => session.ParentSessionId == parentSessionId, cancellationToken);

    private async Task RevokeAsync(System.Linq.Expressions.Expression<Func<JupleOAuthSession, bool>> predicate, CancellationToken cancellationToken)
    {
        var ids = await dbContext.Set<JupleOAuthSession>().Where(predicate).Select(session => session.Id).ToListAsync(cancellationToken);
        if (ids.Count == 0)
        {
            return;
        }

        // The session first: a refresh that is running right now can no longer pass validation once this commits.
        await dbContext.Set<JupleOAuthSession>().Where(session => ids.Contains(session.Id))
            .ExecuteUpdateAsync(setters => setters.SetProperty(session => session.Status, Statuses.Revoked), cancellationToken);
        await dbContext.Set<JupleOAuthToken>().Where(token => ids.Contains(token.Authorization!.Id))
            .ExecuteUpdateAsync(setters => setters.SetProperty(token => token.Status, Statuses.Revoked), cancellationToken);
    }
}

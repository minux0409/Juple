using Juple.Application.Identity;
using Juple.Domain.Identity;
using Juple.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Juple.Infrastructure.Identity;

public sealed class AuthFlowStore(JupleDbContext dbContext) : IAuthFlowStore
{
    public async Task<AuthFlow> CreateAsync(AuthFlow flow, CancellationToken cancellationToken = default)
    {
        dbContext.AuthFlows.Add(flow);
        await dbContext.SaveChangesAsync(cancellationToken);
        return flow;
    }

    public Task<AuthFlow?> FindByKeyAsync(AuthFlowKind kind, byte[] keyHash, DateTimeOffset nowUtc, CancellationToken cancellationToken = default) =>
        dbContext.AuthFlows.AsNoTracking()
            .SingleOrDefaultAsync(flow => flow.KeyHash == keyHash && flow.Kind == kind && flow.ExpiresAtUtc > nowUtc, cancellationToken);

    public Task<AuthFlow?> FindByTicketAsync(byte[] ticketHash, DateTimeOffset nowUtc, CancellationToken cancellationToken = default) =>
        dbContext.AuthFlows.AsNoTracking()
            .SingleOrDefaultAsync(flow => flow.TicketHash == ticketHash && flow.ExpiresAtUtc > nowUtc, cancellationToken);

    public async Task<bool> TryConsumeAsync(long flowId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default) =>
        await dbContext.AuthFlows
            .Where(flow => flow.Id == flowId && flow.ConsumedAtUtc == null && flow.ExpiresAtUtc > nowUtc)
            .ExecuteUpdateAsync(setters => setters.SetProperty(flow => flow.ConsumedAtUtc, nowUtc), cancellationToken) == 1;

    public async Task<bool> TryConsumeTicketAsync(long flowId, DateTimeOffset nowUtc, CancellationToken cancellationToken = default) =>
        await dbContext.AuthFlows
            .Where(flow => flow.Id == flowId && flow.TicketHash != null && flow.TicketConsumedAtUtc == null && flow.ExpiresAtUtc > nowUtc)
            .ExecuteUpdateAsync(setters => setters.SetProperty(flow => flow.TicketConsumedAtUtc, nowUtc), cancellationToken) == 1;

    public Task SetResultAsync(long flowId, byte[] ticketHash, long? resultUserId, string? failure, CancellationToken cancellationToken = default) =>
        dbContext.AuthFlows.Where(flow => flow.Id == flowId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(flow => flow.TicketHash, ticketHash)
                .SetProperty(flow => flow.ResultUserId, resultUserId)
                .SetProperty(flow => flow.Failure, failure), cancellationToken);
}

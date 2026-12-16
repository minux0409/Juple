using Juple.Application.Admin;

namespace Juple.UnitTests.Users;

/// <summary>An in-memory admin.AdminIdentities / admin.AdminUsers: registered operator sign-ins and the users holding a grant row.</summary>
public sealed class FakeAdminIdentityStore : IAdminIdentityStore
{
    public HashSet<(Guid Tenant, Guid Object)> Identities { get; } = [];

    public HashSet<long> Operators { get; } = [];

    public int ContainsCalls { get; private set; }

    public Task<long?> FindUserIdAsync(Guid tenantId, Guid objectId, CancellationToken cancellationToken = default) => Task.FromResult<long?>(null);

    public Task<bool> ContainsAsync(Guid tenantId, Guid objectId, CancellationToken cancellationToken = default)
    {
        ContainsCalls++;
        return Task.FromResult(Identities.Contains((tenantId, objectId)));
    }

    public Task<bool> IsOperatorAsync(long userId, CancellationToken cancellationToken = default) => Task.FromResult(Operators.Contains(userId));
}

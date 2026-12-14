using Juple.Infrastructure.Identity;

using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using OpenIddict.EntityFrameworkCore;

namespace Juple.Api.Authentication;

// OpenIddict's stores memoize parsed JSON columns in the container's IMemoryCache without sizing the entries. The API's shared cache
// has a SizeLimit (which then rejects them), so the stores get a cache of their own. It holds parsed values keyed by the column text:
// no session or token state, so nothing here can outlive a revocation.

/// <summary>The stores' private cache.</summary>
public sealed class JupleOAuthParseCache : IDisposable
{
    public IMemoryCache Cache { get; } = new MemoryCache(new MemoryCacheOptions());

    public void Dispose() => Cache.Dispose();
}

public sealed class JupleClientStore(JupleOAuthParseCache parsed, IOpenIddictEntityFrameworkCoreContext db, IOptionsMonitor<OpenIddictEntityFrameworkCoreOptions> options)
    : OpenIddictEntityFrameworkCoreApplicationStore<JupleOAuthClient, JupleOAuthSession, JupleOAuthToken, long>(parsed.Cache, db, options);

public sealed class JupleSessionStore(JupleOAuthParseCache parsed, IOpenIddictEntityFrameworkCoreContext db, IOptionsMonitor<OpenIddictEntityFrameworkCoreOptions> options)
    : OpenIddictEntityFrameworkCoreAuthorizationStore<JupleOAuthSession, JupleOAuthClient, JupleOAuthToken, long>(parsed.Cache, db, options);

public sealed class JupleTokenStore(JupleOAuthParseCache parsed, IOpenIddictEntityFrameworkCoreContext db, IOptionsMonitor<OpenIddictEntityFrameworkCoreOptions> options)
    : OpenIddictEntityFrameworkCoreTokenStore<JupleOAuthToken, JupleOAuthClient, JupleOAuthSession, long>(parsed.Cache, db, options);

public sealed class JupleScopeStore(JupleOAuthParseCache parsed, IOpenIddictEntityFrameworkCoreContext db, IOptionsMonitor<OpenIddictEntityFrameworkCoreOptions> options)
    : OpenIddictEntityFrameworkCoreScopeStore<JupleOAuthScope, long>(parsed.Cache, db, options);

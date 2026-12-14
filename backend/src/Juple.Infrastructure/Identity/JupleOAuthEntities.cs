using OpenIddict.EntityFrameworkCore.Models;

namespace Juple.Infrastructure.Identity;

// OpenIddict's entities with Juple's bigint keys, stored as identity.OAuth*. An OpenIddict "authorization" is what Juple calls a session.

public sealed class JupleOAuthClient : OpenIddictEntityFrameworkCoreApplication<long, JupleOAuthSession, JupleOAuthToken>;

public sealed class JupleOAuthSession : OpenIddictEntityFrameworkCoreAuthorization<long, JupleOAuthClient, JupleOAuthToken>
{
    /// <summary>Set for a derived session (the share extension's): ending the parent ends it.</summary>
    public long? ParentSessionId { get; set; }
}

public sealed class JupleOAuthScope : OpenIddictEntityFrameworkCoreScope<long>;

public sealed class JupleOAuthToken : OpenIddictEntityFrameworkCoreToken<long, JupleOAuthClient, JupleOAuthSession>;

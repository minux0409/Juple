namespace Juple.Domain.Identity;

/// <summary>
/// Juple's own sign-in (Google / Apple brokered by the Juple API) is one more identity provider with its own "tenant": a Juple
/// customer's ExternalIdentity is (<see cref="TenantId"/>, a random per-account object id) and Juple access tokens carry the same
/// pair as <c>tid</c> / <c>oid</c>. Every existing ownership check therefore works unchanged. The value is not a secret and is no
/// Entra tenant; it must never change once an account exists.
/// </summary>
public static class JupleIdentity
{
    public static readonly Guid TenantId = new("6a75706c-6500-4a75-9000-000000000001");
}

/// <summary>The external provider a person signs in with. Persisted - never renumber.</summary>
public enum IdentityProvider : byte
{
    Google = 1,
    Apple = 2,
}

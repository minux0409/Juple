using Microsoft.AspNetCore.Authorization;
using Microsoft.Identity.Web;

namespace Juple.Api.Authentication;

public static class AuthorizationPolicies
{
    public const string JupleUser = "JupleUser";

    /// <summary>
    /// The Admin Web's API (api/v1/admin): everything JupleUser requires, plus an ACTIVE grant in admin.AdminUsers for the internal
    /// user the token maps to (ActiveAdminAuthorizationHandler).
    /// </summary>
    public const string JupleAdmin = "JupleAdmin";

    /// <summary>The checks every signed-in Juple request needs: an authenticated principal, the API scope, a tenant and an object id.</summary>
    public static void RequireJupleIdentity(AuthorizationPolicyBuilder policy, string requiredScope)
    {
        policy.RequireAuthenticatedUser();
        // A Juple token by its own scopes (the share scope only where an endpoint opts in); an Entra token by the API's delegated scope.
        policy.RequireAssertion(context => JupleTokens.IsJuple(context.User)
            ? JupleTokens.MayAccess(context)
            : HasDelegatedScope(context.User, requiredScope));
        policy.RequireAssertion(context =>
            Guid.TryParse(context.User.GetTenantId(), out _)
            && Guid.TryParse(context.User.GetObjectId(), out _));
    }

    /// <summary>Registers both policies; the Admin one is JupleUser plus the active-admin requirement.</summary>
    /// <param name="adminScheme">
    /// Set when the default scheme also accepts Juple tokens: the Admin API then authenticates with Entra alone, so a Juple token is
    /// not even read there.
    /// </param>
    public static AuthorizationBuilder AddJuplePolicies(this AuthorizationBuilder builder, string requiredScope, string? adminScheme = null) =>
        builder
            .AddPolicy(JupleUser, policy => RequireJupleIdentity(policy, requiredScope))
            .AddPolicy(JupleAdmin, policy =>
            {
                if (adminScheme is not null)
                {
                    policy.AddAuthenticationSchemes(adminScheme);
                }

                RequireJupleIdentity(policy, requiredScope);
                policy.RequireAssertion(context => !JupleTokens.IsJuple(context.User));
                policy.AddRequirements(new ActiveAdminRequirement());
            });

    private static bool HasDelegatedScope(System.Security.Claims.ClaimsPrincipal principal, string requiredScope) =>
        principal.FindAll("scp").Concat(principal.FindAll("http://schemas.microsoft.com/identity/claims/scope"))
            .SelectMany(claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Contains(requiredScope, StringComparer.Ordinal);
}

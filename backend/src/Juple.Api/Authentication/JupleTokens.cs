using System.Security.Claims;
using Juple.Application.Identity;
using Juple.Domain.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Identity.Web;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Juple.Api.Authentication;

/// <summary>Marks an endpoint the share extension's restricted session may call. Everything else refuses it.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class AllowShareSessionAttribute : Attribute;

/// <summary>The shape of Juple's own access tokens. Clients treat them as opaque (they are encrypted).</summary>
public static class JupleTokens
{
    public const string Audience = "juple-api";
    public const string ApiScope = "juple.api";
    public const string ShareScope = "juple.share";

    public const string WebClient = "juple-web";
    public const string AndroidClient = "juple-android";
    public const string IosClient = "juple-ios";

    public const string AppleNativeGrant = "urn:juple:grant:apple_native";
    public const string ShareSessionGrant = "urn:juple:grant:share_session";

    /// <summary>Carried by a re-authentication's authorization code: the session it supersedes. Never in an access token.</summary>
    public const string ReplacesSessionClaim = "juple_replaces";

    /// <summary>The one-time proof of a re-authentication, for one sensitive action (see SensitiveActionProofs).</summary>
    public const string ProofClaim = "juple_proof";

    public static ClaimsPrincipal Create(SocialAccount account, DateTimeOffset authenticatedAtUtc, IEnumerable<string> scopes)
    {
        var identity = new ClaimsIdentity(TokenValidationParameters.DefaultAuthenticationType, Claims.Name, Claims.Role);
        var objectId = account.ObjectId.ToString("D");
        identity.SetClaim(Claims.Subject, objectId);
        identity.SetClaim("oid", objectId);
        identity.SetClaim("tid", JupleIdentity.TenantId.ToString("D"));
        identity.SetClaim("idp", account.Provider == IdentityProvider.Google ? "https://accounts.google.com" : "https://appleid.apple.com");
        // Set only here, at an interactive sign-in: refreshing keeps it, so "signed in again just now" cannot be refreshed into being.
        identity.SetClaim("auth_time", authenticatedAtUtc.ToUnixTimeSeconds());
        var principal = new ClaimsPrincipal(identity);
        principal.SetScopes(scopes);
        principal.SetResources(Audience);
        SetDestinations(principal);
        return principal;
    }

    public static void SetDestinations(ClaimsPrincipal principal) =>
        principal.SetDestinations(claim => claim.Type == ReplacesSessionClaim ? [] : [Destinations.AccessToken]);

    /// <summary>
    /// Caps both lifetimes at the session's absolute end (auth_time + 365 days), which refreshing never moves.
    /// False = that end has passed (or the token carries no sign-in time): issue nothing.
    /// </summary>
    public static bool TryLimitToSessionEnd(ClaimsPrincipal principal, DateTimeOffset nowUtc, out TimeSpan refreshLifetime)
    {
        refreshLifetime = default;
        if (!long.TryParse(principal.GetClaim("auth_time"), out var seconds))
        {
            return false;
        }

        var remaining = DateTimeOffset.FromUnixTimeSeconds(seconds).AddDays(JupleAuthOptions.SessionAbsoluteDays) - nowUtc;
        if (remaining <= TimeSpan.Zero)
        {
            return false;
        }

        var access = TimeSpan.FromMinutes(JupleAuthOptions.AccessTokenMinutes);
        var refresh = TimeSpan.FromDays(JupleAuthOptions.RefreshTokenDays);
        principal.SetAccessTokenLifetime(remaining < access ? remaining : access);
        refreshLifetime = remaining < refresh ? remaining : refresh;
        principal.SetRefreshTokenLifetime(refreshLifetime);
        return true;
    }

    public static bool IsJuple(ClaimsPrincipal principal) =>
        Guid.TryParse(principal.GetTenantId(), out var tenant) && tenant == JupleIdentity.TenantId;

    /// <summary>A Juple token may do what its scope says; the share scope only where an endpoint opts in.</summary>
    public static bool MayAccess(AuthorizationHandlerContext context) =>
        context.User.HasScope(ApiScope)
        || (context.User.HasScope(ShareScope)
            && context.Resource is HttpContext http
            && http.GetEndpoint()?.Metadata.GetMetadata<AllowShareSessionAttribute>() is not null);
}

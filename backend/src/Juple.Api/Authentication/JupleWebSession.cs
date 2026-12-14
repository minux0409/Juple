using Juple.Application.Identity;
using Juple.Domain.Identity;
using Microsoft.AspNetCore;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace Juple.Api.Authentication;

/// <summary>
/// The Web app's refresh token never reaches page script: for client juple-web it is read from, and written to, an HttpOnly cookie
/// on the API's own host, scoped to the token endpoint. The page only ever holds the short-lived access token, in memory.
/// SameSite=Strict (juple.co.kr and api.juple.co.kr are one site) plus an Origin allow-list guard against cross-site requests.
/// </summary>
public static class JupleWebSession
{
    public const string CookieName = "__Secure-juple-web-rt";
    public const string CookiePath = "/connect/token";
    public const string CorsPolicy = "JupleWebSession";
    private const string ResponseKey = "juple.web-session";

    /// <summary>Who the issued tokens are for: lets a tab notice another tab signed in as someone else.</summary>
    public sealed record Issued(Guid AccountId, IdentityProvider Provider, TimeSpan CookieLifetime);

    /// <summary>The origins of the Web app's redirect URIs - the only pages that may use the cookie.</summary>
    public static string[] Origins(JupleAuthOptions options) => options.Enabled
        ? [.. options.WebRedirectUris.Select(uri => new Uri(uri).GetLeftPart(UriPartial.Authority)).Distinct(StringComparer.OrdinalIgnoreCase)]
        : [];

    public static void Describe(HttpContext context, Issued issued) => context.Items[ResponseKey] = issued;

    public static void Clear(HttpResponse response) => response.Cookies.Delete(CookieName, Options(null));

    private static CookieOptions Options(TimeSpan? maxAge) => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Strict,
        Path = CookiePath,
        MaxAge = maxAge,
        IsEssential = true,
    };

    /// <summary>Before validation: checks the calling page and puts the cookie's token into the refresh request.</summary>
    public sealed class ReadCookie(JupleAuthOptions options) : IOpenIddictServerHandler<ExtractTokenRequestContext>
    {
        public ValueTask HandleAsync(ExtractTokenRequestContext context)
        {
            if (context.Request is not { ClientId: JupleTokens.WebClient } request || context.Transaction.GetHttpRequest() is not { } http)
            {
                return default;
            }

            var origin = http.Headers.Origin.ToString();
            if (!Origins(options).Contains(origin, StringComparer.OrdinalIgnoreCase))
            {
                context.Reject(Errors.InvalidRequest, "origin_not_allowed");
                return default;
            }

            if (request.IsRefreshTokenGrantType())
            {
                // Only ever the cookie: a token in the body is ignored.
                request.RefreshToken = http.Cookies[CookieName];
                if (string.IsNullOrEmpty(request.RefreshToken))
                {
                    context.Reject(Errors.InvalidGrant, "no_session");
                }
            }

            return default;
        }
    }

    /// <summary>Before the response is written: moves the new refresh token into the cookie.</summary>
    public sealed class WriteCookie : IOpenIddictServerHandler<ApplyTokenResponseContext>
    {
        public ValueTask HandleAsync(ApplyTokenResponseContext context)
        {
            if (context.Request?.ClientId != JupleTokens.WebClient || context.Transaction.GetHttpRequest()?.HttpContext is not { } http)
            {
                return default;
            }

            if (context.Response.RefreshToken is { } token && http.Items[ResponseKey] is Issued issued)
            {
                http.Response.Cookies.Append(CookieName, token, Options(issued.CookieLifetime));
                context.Response["juple_account"] = issued.AccountId.ToString("D");
                context.Response["juple_provider"] = issued.Provider == IdentityProvider.Google ? "google" : "apple";
            }

            // Never in a body the page can read - including the case where nothing was described.
            context.Response.RefreshToken = null;
            if ((string?)context.Response[RefreshFailureReason.Parameter] == RefreshFailureReason.Ended)
            {
                Clear(http.Response);
            }

            return default;
        }
    }
}

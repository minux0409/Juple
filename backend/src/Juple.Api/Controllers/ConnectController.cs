using Juple.Api.Authentication;
using Juple.Api.Billing;
using Juple.Api.Configuration;
using Juple.Application.Identity;
using Juple.Domain.Identity;
using Juple.Infrastructure.Identity;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using OpenIddict.Validation;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Juple.Api.Controllers;

/// <summary>
/// The OAuth endpoints (authorization code + PKCE). OpenIddict has already validated client, redirect URI, PKCE and grant
/// permissions when an action runs; the actions decide who the person is.
/// </summary>
[ApiExplorerSettings(IgnoreApi = true)]
[AllowAnonymous]
[RequiresJupleSignIn]
[EnableCors(JupleWebSession.CorsPolicy)]
[EnableRateLimiting(RateLimitPolicies.SignIn)]
public sealed class ConnectController : ControllerBase
{
    private const string TicketParameter = "juple_ticket";

    [HttpGet("~/connect/authorize")]
    public async Task<IActionResult> AuthorizeAsync(
        [FromServices] SocialSignInService signIn,
        [FromServices] JupleAuthOptions options,
        [FromServices] TimeProvider timeProvider,
        [FromServices] JupleSignInPilot pilot,
        CancellationToken cancellationToken)
    {
        var request = HttpContext.GetOpenIddictServerRequest()!;
        var ticket = (string?)request[TicketParameter];
        if (ticket is null)
        {
            if (!TryParseProvider((string?)request["provider"], out var provider))
            {
                return Refuse(Errors.InvalidRequest, "provider_required");
            }

            try
            {
                var start = await signIn.StartBrowserAsync(
                    provider, Request.QueryString.Value!, (string?)request["juple_reauth"],
                    SignInCallbacks.CallbackUri(options, provider), cancellationToken);
                Response.Cookies.Append(SignInCallbacks.BinderCookie(start.FlowId), start.Binder, SignInCallbacks.BinderCookieOptions());
                return Redirect(start.ProviderUri.AbsoluteUri);
            }
            catch (ExternalSignInException exception)
            {
                return Refuse(Errors.AccessDenied, exception.Code);
            }
        }

        var original = "?" + string.Join('&', Request.QueryString.Value!.TrimStart('?').Split('&')
            .Where(part => !part.StartsWith(TicketParameter + "=", StringComparison.Ordinal)));
        var outcome = await signIn.RedeemTicketAsync(
            ticket, flowId => Request.Cookies[SignInCallbacks.BinderCookie(flowId)], original, cancellationToken);
        if (outcome.Account is not { } account)
        {
            return Refuse(Errors.AccessDenied, outcome.Failure!);
        }

        if (!await pilot.AllowsAsync(account.ObjectId, cancellationToken))
        {
            return Refuse(Errors.AccessDenied, JupleSignInPilot.RefusedCode);
        }

        var principal = JupleTokens.Create(account, timeProvider.GetUtcNow(), request.GetScopes());
        if (outcome.ReplacesSessionId is { } replaced)
        {
            principal.SetClaim(JupleTokens.ReplacesSessionClaim, replaced.ToString());
            JupleTokens.SetDestinations(principal);
        }

        await AddProofAsync(principal, signIn, account.UserId, outcome.Purpose, cancellationToken);

        return SignIn(principal, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    [HttpPost("~/connect/token")]
    [AnonymousMutationReviewed("OAuth token endpoint: OpenIddict validates the grant; each branch proves who the caller is.")]
    public async Task<IActionResult> TokenAsync(
        [FromServices] SocialSignInService signIn,
        [FromServices] ISocialAccountStore accounts,
        [FromServices] IAuthSessionService sessionService,
        [FromServices] IOpenIddictAuthorizationManager sessions,
        [FromServices] IOpenIddictApplicationManager clients,
        [FromServices] OpenIddictValidationService validation,
        [FromServices] TimeProvider timeProvider,
        [FromServices] JupleSignInThrottle throttle,
        [FromServices] JupleSignInPilot pilot,
        [FromServices] ILogger<ConnectController> logger,
        CancellationToken cancellationToken)
    {
        var request = HttpContext.GetOpenIddictServerRequest()!;
        if (request.IsAuthorizationCodeGrantType() || request.IsRefreshTokenGrantType())
        {
            var principal = (await HttpContext.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme)).Principal!;
            SocialAccount? account = null;
            if (!Guid.TryParse(principal.GetClaim(Claims.Subject), out var objectId)
                || (account = await accounts.FindByObjectIdAsync(objectId, cancellationToken)) is null)
            {
                if (long.TryParse(principal.GetAuthorizationId(), out var orphan))
                {
                    await sessionService.EndAsync(orphan, cancellationToken);
                }

                return Refuse(Errors.InvalidGrant, "account_not_found");
            }

            // Taken off the Pilot list since: this session ends here.
            if (!await pilot.AllowsAsync(objectId, cancellationToken))
            {
                if (long.TryParse(principal.GetAuthorizationId(), out var refused))
                {
                    await sessionService.EndAsync(refused, cancellationToken);
                }

                return Refuse(Errors.InvalidGrant, JupleSignInPilot.RefusedCode);
            }

            if (request.IsRefreshTokenGrantType() && principal.GetAuthorizationId() is { } current
                && throttle.Refuse("refresh", current) is { } wait)
            {
                await JupleSignInThrottle.WriteRefusalAsync(HttpContext, wait);
                return new EmptyResult();
            }

            var now = timeProvider.GetUtcNow();
            if (!JupleTokens.TryLimitToSessionEnd(principal, now, out var lifetime))
            {
                if (long.TryParse(principal.GetAuthorizationId(), out var over))
                {
                    await sessionService.EndAsync(over, cancellationToken);
                }

                return Refuse(Errors.InvalidGrant, "session_expired");
            }

            // Single use, decided by one database update: a second request with the same token gets nothing (RefreshFailureReason
            // tells it the session is still alive). After the leeway a reuse revokes the whole session (OpenIddict).
            if (!long.TryParse(principal.GetTokenId(), out var presented)
                || !await sessionService.TryUseAsync(presented, now, cancellationToken))
            {
                HttpContext.Items[RefreshFailureReason.ConflictItem] = true;
                return Refuse(Errors.InvalidGrant, "already_used");
            }

            var replaced = principal.GetClaim(JupleTokens.ReplacesSessionClaim);
            principal.RemoveClaims(JupleTokens.ReplacesSessionClaim);
            if (request.IsAuthorizationCodeGrantType() && long.TryParse(replaced, out var replacedSession))
            {
                await sessionService.EndAsync(replacedSession, cancellationToken);
            }

            JupleTokens.SetDestinations(principal);
            JupleWebSession.Describe(HttpContext, new(account.ObjectId, account.Provider, lifetime));
            return SignIn(principal, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        }

        if (request.GrantType == JupleTokens.AppleNativeGrant)
        {
            var outcome = await signIn.SignInWithAppleNativeAsync(
                (string?)request["identity_token"], (string?)request["apple_code"], (string?)request["nonce"],
                (string?)request["juple_reauth"], (string?)request["ui_locales"], (string?)request["juple_tz"], cancellationToken);
            if (outcome.Account is not { } account)
            {
                if (outcome.PilotRefusedKey is { } key)
                {
                    logger.LogWarning("auth.pilot.refused Key={Key}", key);
                }

                return Refuse(Errors.InvalidGrant, outcome.Failure!);
            }

            if (outcome.ReplacesSessionId is { } replaced)
            {
                await sessionService.EndAsync(replaced, cancellationToken);
            }

            var signedIn = JupleTokens.Create(account, timeProvider.GetUtcNow(), [Scopes.OfflineAccess, JupleTokens.ApiScope]);
            await AddProofAsync(signedIn, signIn, account.UserId, outcome.Purpose, cancellationToken);
            JupleTokens.TryLimitToSessionEnd(signedIn, timeProvider.GetUtcNow(), out _);
            return SignIn(signedIn, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        }

        if (request.GrantType == JupleTokens.ShareSessionGrant)
        {
            return await ShareSessionAsync(request, accounts, sessionService, sessions, clients, validation, throttle, pilot, timeProvider, cancellationToken);
        }

        return Refuse(Errors.UnsupportedGrantType, "unsupported_grant_type");
    }

    /// <summary>
    /// A second, independent session for the share extension, derived from the app's: it can only save shares, rotates on its own
    /// (no refresh collision with the app) and ends whenever the app's session ends.
    /// </summary>
    private async Task<IActionResult> ShareSessionAsync(
        OpenIddictRequest request,
        ISocialAccountStore accounts,
        IAuthSessionService sessionService,
        IOpenIddictAuthorizationManager sessions,
        IOpenIddictApplicationManager clients,
        OpenIddictValidationService validation,
        JupleSignInThrottle throttle,
        JupleSignInPilot pilot,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        System.Security.Claims.ClaimsPrincipal app;
        try
        {
            app = await validation.ValidateAccessTokenAsync((string?)request["subject_token"] ?? string.Empty, cancellationToken);
        }
        catch (Exception exception) when (exception is OpenIddictExceptions.ProtocolException or ArgumentException)
        {
            return Refuse(Errors.InvalidGrant, "session_ended");
        }

        if (!app.HasScope(JupleTokens.ApiScope) || !app.GetPresenters().Contains(request.ClientId!)
            || !Guid.TryParse(app.GetClaim(Claims.Subject), out var objectId)
            || !long.TryParse(app.GetAuthorizationId(), out var parentSession)
            || await accounts.FindByObjectIdAsync(objectId, cancellationToken) is not { } account
            || !await pilot.AllowsAsync(objectId, cancellationToken))
        {
            return Refuse(Errors.InvalidGrant, "not_allowed");
        }

        if (throttle.Refuse("share", parentSession.ToString()) is { } wait)
        {
            await JupleSignInThrottle.WriteRefusalAsync(HttpContext, wait);
            return new EmptyResult();
        }

        // One share session per app session: asking again replaces it.
        await sessionService.EndDerivedAsync(parentSession, cancellationToken);
        var signedInAt = long.TryParse(app.GetClaim("auth_time"), out var seconds)
            ? DateTimeOffset.FromUnixTimeSeconds(seconds)
            : DateTimeOffset.UnixEpoch;
        var principal = JupleTokens.Create(account, signedInAt, [Scopes.OfflineAccess, JupleTokens.ShareScope]);
        // Same sign-in time, so the same absolute end: a share session never outlives what its app session could.
        if (!JupleTokens.TryLimitToSessionEnd(principal, timeProvider.GetUtcNow(), out _))
        {
            return Refuse(Errors.InvalidGrant, "session_expired");
        }

        var client = await clients.FindByClientIdAsync(request.ClientId!, cancellationToken);
        var session = (JupleOAuthSession)await sessions.CreateAsync(
            principal, principal.GetClaim(Claims.Subject)!, (await clients.GetIdAsync(client!, cancellationToken))!,
            AuthorizationTypes.Permanent, principal.GetScopes(), cancellationToken);
        session.ParentSessionId = parentSession;
        await sessions.UpdateAsync(session, cancellationToken);
        principal.SetAuthorizationId(await sessions.GetIdAsync(session, cancellationToken));

        // The app may have signed out while this ran: its end must not leave the derived session behind.
        if (await sessions.FindByIdAsync(parentSession.ToString(), cancellationToken) is not { } parent
            || !await sessions.HasStatusAsync(parent, Statuses.Valid, cancellationToken))
        {
            await sessionService.EndAsync(session.Id, cancellationToken);
            return Refuse(Errors.InvalidGrant, "session_ended");
        }

        return SignIn(principal, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    /// <summary>A completed re-authentication carries its one-time proof; expiry and single use are enforced where it is spent.</summary>
    private static async Task AddProofAsync(
        System.Security.Claims.ClaimsPrincipal principal, SocialSignInService signIn, long userId, SensitiveAction? purpose,
        CancellationToken cancellationToken)
    {
        if (purpose is { } action)
        {
            principal.SetClaim(JupleTokens.ProofClaim, await signIn.CreateActionProofAsync(userId, action, cancellationToken));
            JupleTokens.SetDestinations(principal);
        }
    }

    private IActionResult Refuse(string error, string description) =>
        Forbid(
            new AuthenticationProperties(new Dictionary<string, string?>
            {
                [OpenIddictServerAspNetCoreConstants.Properties.Error] = error,
                [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = description,
            }),
            OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);

    private static bool TryParseProvider(string? value, out IdentityProvider provider)
    {
        provider = value == "apple" ? IdentityProvider.Apple : IdentityProvider.Google;
        return value is "google" or "apple";
    }
}

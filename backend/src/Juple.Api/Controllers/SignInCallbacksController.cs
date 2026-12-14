using Juple.Api.Authentication;
using Juple.Api.Billing;
using Juple.Api.Configuration;
using Juple.Application.Identity;
using Juple.Domain.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;

namespace Juple.Api.Controllers;

/// <summary>Where Google and Apple send the browser back, and the nonce for native Sign in with Apple.</summary>
[ApiController]
[Route("api/v1/auth")]
[AllowAnonymous]
[RequiresJupleSignIn]
[EnableRateLimiting(RateLimitPolicies.SignIn)]
public sealed class SignInCallbacks : ControllerBase
{
    public static Uri CallbackUri(JupleAuthOptions options, IdentityProvider provider) =>
        new(new Uri(options.Issuer!), $"api/v1/auth/{(provider == IdentityProvider.Google ? "google" : "apple")}/callback");

    public static string BinderCookie(long flowId) => $"__Host-juple-flow-{flowId}";

    /// <summary>SameSite=None because Apple returns with a cross-site form POST; the value is random and only ever compared by hash.</summary>
    public static CookieOptions BinderCookieOptions() => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.None,
        Path = "/",
        MaxAge = TimeSpan.FromMinutes(10),
        IsEssential = true,
    };

    [HttpGet("google/callback")]
    public Task<IActionResult> GoogleAsync(
        [FromQuery] string? state, [FromQuery] string? code, [FromQuery] string? error,
        [FromServices] SocialSignInService signIn, [FromServices] JupleAuthOptions options, CancellationToken cancellationToken) =>
        CompleteAsync(IdentityProvider.Google, state, code, error, signIn, options, cancellationToken);

    [HttpPost("apple/callback")]
    [Consumes("application/x-www-form-urlencoded")]
    [AnonymousMutationReviewed("Apple's form_post redirect: accepted only with the one-time state and the starting browser's cookie.")]
    public Task<IActionResult> AppleAsync(
        [FromForm] string? state, [FromForm] string? code, [FromForm] string? error,
        [FromServices] SocialSignInService signIn, [FromServices] JupleAuthOptions options, CancellationToken cancellationToken) =>
        CompleteAsync(IdentityProvider.Apple, state, code, error, signIn, options, cancellationToken);

    [HttpPost("apple/nonce")]
    [AnonymousMutationReviewed("Issues a random one-time nonce; rate limited; nothing about any account.")]
    public async Task<IActionResult> AppleNonceAsync([FromServices] SocialSignInService signIn, CancellationToken cancellationToken)
    {
        var (nonce, expiresAtUtc) = await signIn.CreateAppleNonceAsync(cancellationToken);
        return Ok(new { nonce, expiresAtUtc });
    }

    /// <summary>
    /// Sign in with Apple server-to-server notifications (the URL registered in the Apple Developer portal). Nothing in the body is
    /// believed before Apple's signature, issuer, audience and time check out. 200 for anything handled, including repeats.
    /// </summary>
    [HttpPost("apple/notifications")]
    [Consumes("application/json")]
    [RequestSizeLimit(32 * 1024)]
    [AnonymousMutationReviewed("Apple server-to-server notification: acted on only after Apple's signature is verified; idempotent.")]
    public async Task<IActionResult> AppleNotificationAsync(
        [FromBody] AppleNotificationRequest request,
        [FromServices] IAppleNotificationReader reader,
        [FromServices] IAppleNotificationStore store,
        [FromServices] TimeProvider timeProvider,
        [FromServices] ILogger<SignInCallbacks> logger,
        CancellationToken cancellationToken)
    {
        AppleNotification notification;
        try
        {
            notification = await reader.ReadAsync(request.Payload ?? string.Empty, cancellationToken);
        }
        catch (ExternalSignInException exception) when (exception.Code == "provider_metadata_unavailable")
        {
            // Our problem, not Apple's message: ask it to come again.
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
        catch (ExternalSignInException)
        {
            return BadRequest();
        }

        string outcome;
        try
        {
            outcome = await store.ApplyAsync(notification, timeProvider.GetUtcNow(), cancellationToken);
        }
        catch (ExternalSignInException exception) when (exception.Code == "authorization_undetermined")
        {
            // Apple could not say whether the revocation is in force: nothing was changed or recorded, so it can come again.
            logger.LogError("auth.apple.notification.undetermined Type={Type}", KnownType(notification.Type));
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        // Never the subject, address or payload.
        if (outcome is AppleNotificationOutcomes.ReviewRequired or AppleNotificationOutcomes.OperatorProtected)
        {
            logger.LogError("auth.apple.notification.review Type={Type} Outcome={Outcome}", KnownType(notification.Type), outcome);
        }
        else
        {
            logger.LogInformation("auth.apple.notification Type={Type} Outcome={Outcome}", KnownType(notification.Type), outcome);
        }

        return Ok();
    }

    /// <summary>The logged type comes from this list, never from the message's own text.</summary>
    private static string KnownType(string type) => type switch
    {
        AppleNotificationTypes.ConsentRevoked or AppleNotificationTypes.AccountDeleted or AppleNotificationTypes.AccountDelete
            or AppleNotificationTypes.EmailDisabled or AppleNotificationTypes.EmailEnabled => type,
        _ => "other",
    };

    public sealed record AppleNotificationRequest(string? Payload);

    /// <summary>
    /// Pilot mode: what a not-yet-listed account sees. The key names this provider account for the operator to add; it grants
    /// nothing by itself. It is hex and a fixed provider name, so nothing here comes from the request.
    /// </summary>
    private ContentResult PilotRefusedPage(string key)
    {
        Response.Headers.CacheControl = "no-store";
        return new ContentResult
        {
            StatusCode = StatusCodes.Status403Forbidden,
            ContentType = "text/html; charset=utf-8",
            Content = $"""
                <!doctype html><html lang="ko"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
                <meta name="robots" content="noindex"><title>Juple</title>
                <body style="font-family:system-ui,sans-serif;margin:2rem;line-height:1.6">
                <p>새 로그인은 아직 테스트 중입니다. 테스터라면 아래 코드를 담당자에게 전달해 주세요.<br>
                This sign-in is still being tested. Testers: send the code below to your contact.</p>
                <p style="word-break:break-all"><code>{key}</code></p>
                </body></html>
                """,
        };
    }

    private async Task<IActionResult> CompleteAsync(
        IdentityProvider provider, string? state, string? code, string? error,
        SocialSignInService signIn, JupleAuthOptions options, CancellationToken cancellationToken)
    {
        var result = await signIn.CompleteBrowserAsync(
            provider, state, code, error, flowId => Request.Cookies[BinderCookie(flowId)], CallbackUri(options, provider), cancellationToken);
        if (result is null)
        {
            // Unknown, expired, replayed or foreign: nothing to resume. Back to the Web sign-in with a plain reason, never a code.
            return Redirect(QueryHelpers.AddQueryString(options.WebRedirectUris[0], "error", SignInFailures.ExpiredRequest));
        }

        if (result.PilotRefusedKey is { } key)
        {
            HttpContext.RequestServices.GetRequiredService<ILogger<SignInCallbacks>>().LogWarning("auth.pilot.refused Key={Key}", key);
            return PilotRefusedPage(key);
        }

        return Redirect($"/connect/authorize{result.AuthorizeQuery}&juple_ticket={Uri.EscapeDataString(result.Ticket)}");
    }
}

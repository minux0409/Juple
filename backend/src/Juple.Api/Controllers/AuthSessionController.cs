using Juple.Api.Authentication;
using Juple.Application.Identity;
using Juple.Application.Users.CurrentUser;
using Juple.Domain.Identity;
using OpenIddict.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Juple.Api.Controllers;

[ApiController]
[Route("api/v1/auth/session")]
[Authorize(Policy = AuthorizationPolicies.JupleUser)]
[Juple.Api.Safety.AllowWithoutTermsAcceptance]
[Juple.Api.Billing.AllowWhenSubscriptionExpired]
public sealed class AuthSessionController : ControllerBase
{
    [HttpGet]
    public IActionResult Get() => NoContent();

    /// <summary>
    /// Signs this session out on the server: its refresh tokens, its access tokens and the share extension's derived session stop
    /// working on every replica. An Entra session has nothing stored here - its sign-out stays on the device.
    /// </summary>
    [HttpPost("~/api/v1/auth/logout")]
    [AllowShareSession]
    [Microsoft.AspNetCore.Cors.EnableCors(JupleWebSession.CorsPolicy)]
    public async Task<IActionResult> LogoutAsync([FromServices] IAuthSessionService sessions, CancellationToken cancellationToken)
    {
        if (JupleTokens.IsJuple(User) && long.TryParse(User.GetAuthorizationId(), out var sessionId))
        {
            await sessions.EndAsync(sessionId, cancellationToken);
            JupleWebSession.Clear(Response);
        }

        return NoContent();
    }

    /// <summary>
    /// Starts "prove it is still you": the returned one-time ticket goes into the next sign-in (juple_reauth), which must come back
    /// as the same Google / Apple account. Google and Apple cannot be forced to ask for a password, so this proves a fresh sign-in
    /// round trip, not a re-typed credential.
    /// </summary>
    [HttpPost("~/api/v1/auth/reauthentication")]
    [RequiresJupleSignIn]
    public async Task<IActionResult> ReauthenticationAsync(
        [FromBody] ReauthenticationRequest request,
        [FromServices] SocialSignInService signIn,
        [FromServices] IExternalIdentityAccessor identity,
        [FromServices] ICurrentJupleUserAccessor currentUser,
        [FromServices] JupleSignInThrottle throttle,
        CancellationToken cancellationToken)
    {
        if (!JupleTokens.IsJuple(User) || !long.TryParse(User.GetAuthorizationId(), out var sessionId))
        {
            return NotFound();
        }

        SensitiveAction? purpose = request.Purpose switch
        {
            "deleteAccount" => SensitiveAction.DeleteAccount,
            "dataExport" => SensitiveAction.DataExport,
            "collectionLockReset" => SensitiveAction.CollectionLockReset,
            _ => null,
        };
        if (purpose is not { } action)
        {
            return BadRequest(new ProblemDetails { Status = StatusCodes.Status400BadRequest, Title = "Unknown re-authentication purpose." });
        }

        var user = await currentUser.GetRequiredAsync(identity.GetRequired(), cancellationToken);
        if (throttle.Refuse("reauthentication", user.UserId.ToString(System.Globalization.CultureInfo.InvariantCulture)) is { } wait)
        {
            await JupleSignInThrottle.WriteRefusalAsync(HttpContext, wait);
            return new EmptyResult();
        }

        return Ok(new { ticket = await signIn.CreateReauthenticationTicketAsync(user.UserId, sessionId, action, cancellationToken) });
    }

    /// <param name="Purpose">"deleteAccount", "dataExport" or "collectionLockReset": what the sign-in may then be used for, once.</param>
    public sealed record ReauthenticationRequest(string? Purpose);
}
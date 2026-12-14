using Juple.Application.Identity;
using OpenIddict.Abstractions;
using OpenIddict.Validation;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static OpenIddict.Validation.OpenIddictValidationEvents;

namespace Juple.Api.Authentication;

/// <summary>
/// Pilot mode only: every request with a Juple access token is checked against the list again, so removing a tester takes effect
/// with the new configuration and not when a token expires.
/// </summary>
public sealed class JupleSignInPilotTokenGate(JupleSignInPilot pilot) : IOpenIddictValidationHandler<ProcessAuthenticationContext>
{
    public async ValueTask HandleAsync(ProcessAuthenticationContext context)
    {
        if (context.AccessTokenPrincipal is { } principal
            && (!Guid.TryParse(principal.GetClaim(Claims.Subject), out var objectId)
                || !await pilot.AllowsAsync(objectId, context.CancellationToken)))
        {
            context.Reject(Errors.InvalidToken, "This account is not part of the sign-in test.");
        }
    }
}

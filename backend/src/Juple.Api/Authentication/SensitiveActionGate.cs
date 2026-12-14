using System.Security.Claims;
using Juple.Application.Identity;
using Juple.Domain.Identity;

namespace Juple.Api.Authentication;

/// <summary>
/// The extra step of a sensitive action for a Google / Apple session: spend the one-time proof that re-authentication made for
/// exactly this action. An Entra session has no such proof - its rule stays the recent auth_time the services already require,
/// which is also still required of Juple sessions.
/// </summary>
public static class SensitiveActionGate
{
    /// <exception cref="Juple.Application.Collections.Locking.RecentAuthenticationRequiredException">No valid proof.</exception>
    public static Task RequireAsync(
        this SensitiveActionProofs proofs, ClaimsPrincipal user, long userId, SensitiveAction action, CancellationToken cancellationToken) =>
        JupleTokens.IsJuple(user)
            ? proofs.ConsumeAsync(user.FindFirst(JupleTokens.ProofClaim)?.Value, userId, action, cancellationToken)
            : Task.CompletedTask;
}

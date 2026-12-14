using Juple.Application.Collections.Locking;
using Juple.Domain.Identity;

namespace Juple.Application.Identity;

/// <summary>
/// Spends the proof of a re-authentication: it must exist, be unexpired, belong to this account, be for this kind of action and
/// not have been used. Anything else is <see cref="RecentAuthenticationRequiredException"/> - a sign-in a few minutes old is not
/// enough by itself, and one proof never authorizes a second action.
/// </summary>
public sealed class SensitiveActionProofs(IAuthFlowStore flows, TimeProvider timeProvider)
{
    public async Task ConsumeAsync(string? proof, long userId, SensitiveAction action, CancellationToken cancellationToken = default)
    {
        var now = timeProvider.GetUtcNow();
        var flow = string.IsNullOrEmpty(proof)
            ? null
            : await flows.FindByKeyAsync(AuthFlowKind.ActionProof, SocialSignInService.HashOf(proof), now, cancellationToken);
        if (flow is null || flow.UserId != userId || flow.Purpose != action
            || !await flows.TryConsumeAsync(flow.Id, now, cancellationToken))
        {
            throw new RecentAuthenticationRequiredException();
        }
    }
}

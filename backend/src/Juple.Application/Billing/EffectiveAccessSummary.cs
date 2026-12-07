using Juple.Domain.Billing;

namespace Juple.Application.Billing;

/// <summary>Which independent right is giving the account its access right now.</summary>
public enum EffectiveAccessSource
{
    None,
    StoreSubscription,
    Complimentary,
    Trial,
}

/// <summary>
/// The account's effective access as the Admin sees it: the SAME decision the app gets (<see cref="EntitlementCalculator"/>) plus which right
/// produced it. Read-only and side-effect free: an unsettled official trial is never settled here (that happens only on the person's own
/// bootstrap), so it is evaluated as "no trial".
/// </summary>
public sealed record EffectiveAccessSummary(EntitlementStatus? Status, bool CanWrite, EffectiveAccessSource Source, DateTimeOffset? AccessEndsAtUtc)
{
    public static EffectiveAccessSummary Describe(
        bool programEnabled,
        TrialWindow? trial,
        IReadOnlyCollection<PurchaseAccess> purchases,
        ComplimentaryAccess complimentary,
        DateTimeOffset nowUtc)
    {
        var livePurchase = purchases.Where(purchase => purchase.IsLiveAt(nowUtc))
            .OrderBy(purchase => purchase.State == StorePurchaseState.GracePeriod ? 1 : 0)
            .ThenByDescending(purchase => purchase.AccessEndsAtUtc)
            .FirstOrDefault();

        if (!programEnabled)
        {
            // Not launched: nobody is restricted and no status is claimed; an active grant is still reported.
            return complimentary.ActiveUntilUtc is { } grantEnd
                ? new(EntitlementStatus.Active, true, EffectiveAccessSource.Complimentary, grantEnd)
                : new(null, true, EffectiveAccessSource.None, null);
        }

        if (livePurchase is null && complimentary.ActiveUntilUtc is null && trial is null && complimentary.LastEndedAtUtc is null
            && !purchases.Any(purchase => purchase.AccessEndsAtUtc is not null && purchase.State is not StorePurchaseState.Pending))
        {
            // Nothing has been settled yet (the official trial starts on the person's next sign-in): no status to report.
            return new(null, false, EffectiveAccessSource.None, null);
        }

        var entitlement = EntitlementCalculator.Effective(trial, purchases, nowUtc, complimentary);
        if (livePurchase is not null)
        {
            return new(entitlement.Status, entitlement.CanWrite, EffectiveAccessSource.StoreSubscription, livePurchase.AccessEndsAtUtc);
        }
        if (complimentary.ActiveUntilUtc is { } activeEnd)
        {
            return new(entitlement.Status, entitlement.CanWrite, EffectiveAccessSource.Complimentary, activeEnd);
        }
        return entitlement.Status == EntitlementStatus.Trial
            ? new(entitlement.Status, entitlement.CanWrite, EffectiveAccessSource.Trial, entitlement.TrialEndsAtUtc)
            : new(entitlement.Status, entitlement.CanWrite, EffectiveAccessSource.None, entitlement.AccessFrozenAtUtc);
    }
}

using Juple.Application.Billing;
using Juple.Domain.Billing;

namespace Juple.UnitTests.Billing;

/// <summary>
/// The three rights (Admin complimentary membership, store subscription, official trial) are independent: a refunded or expired store
/// purchase never cancels an operator grant, and an ended grant falls back to whatever else is still live.
/// </summary>
public sealed class EffectiveAccessSummaryTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 3, 0, 0, TimeSpan.Zero);
    private static readonly TrialWindow EndedTrial = new(Now.AddDays(-40), Now.AddDays(-10));
    private static readonly TrialWindow LiveTrial = new(Now.AddDays(-10), Now.AddDays(20));
    private static readonly DateTimeOffset GrantEnd2070 = new(2070, 11, 30, 15, 19, 0, TimeSpan.Zero);

    private static PurchaseAccess Refunded => new(StorePurchaseState.Revoked, EntitlementReason.Refunded, Now.AddDays(-3));
    private static PurchaseAccess StoreExpired => new(StorePurchaseState.Expired, EntitlementReason.Cancelled, Now.AddDays(-3));
    private static PurchaseAccess Paid => new(StorePurchaseState.Active, EntitlementReason.None, Now.AddDays(25));

    private static EffectiveAccessSummary Describe(TrialWindow? trial, ComplimentaryAccess complimentary, params PurchaseAccess[] purchases) =>
        EffectiveAccessSummary.Describe(true, trial, purchases, complimentary, Now);

    private static void AssertBootstrapAgrees(TrialWindow? trial, ComplimentaryAccess complimentary, PurchaseAccess[] purchases, EffectiveAccessSummary summary)
    {
        var entitlement = EntitlementCalculator.Effective(trial, purchases, Now, complimentary);
        Assert.Equal(entitlement.Status, summary.Status);
        Assert.Equal(entitlement.CanWrite, summary.CanWrite);
    }

    [Fact]
    public void ActiveGrant_WithARefundedStorePurchase_IsActive_FromTheGrant()
    {
        var complimentary = new ComplimentaryAccess(GrantEnd2070, null);
        var summary = Describe(EndedTrial, complimentary, Refunded);

        Assert.Equal(EntitlementStatus.Active, summary.Status);
        Assert.True(summary.CanWrite);
        Assert.Equal(EffectiveAccessSource.Complimentary, summary.Source);
        Assert.Equal(GrantEnd2070, summary.AccessEndsAtUtc);
        AssertBootstrapAgrees(EndedTrial, complimentary, [Refunded], summary);
        Assert.Equal(GrantEnd2070, EntitlementCalculator.Effective(EndedTrial, [Refunded], Now, complimentary).ComplimentaryAccessEndsAtUtc);
    }

    [Fact]
    public void ActiveGrant_WithAnExpiredStorePurchase_IsActive_FromTheGrant()
    {
        var summary = Describe(EndedTrial, new(GrantEnd2070, null), StoreExpired);

        Assert.Equal(EntitlementStatus.Active, summary.Status);
        Assert.Equal(EffectiveAccessSource.Complimentary, summary.Source);
    }

    [Fact]
    public void ActiveGrant_AndALivePaidSubscription_ReportTheSubscription_AndKeepTheGrant()
    {
        var complimentary = new ComplimentaryAccess(GrantEnd2070, null);
        var summary = Describe(EndedTrial, complimentary, Paid);

        Assert.Equal(EntitlementStatus.Active, summary.Status);
        Assert.Equal(EffectiveAccessSource.StoreSubscription, summary.Source);
        Assert.Equal(GrantEnd2070, EntitlementCalculator.Effective(EndedTrial, [Paid], Now, complimentary).ComplimentaryAccessEndsAtUtc);
    }

    [Fact]
    public void EndedGrant_WithALivePaidSubscription_IsActive_FromTheSubscription()
    {
        var summary = Describe(EndedTrial, new(null, Now.AddDays(-1)), Paid);

        Assert.Equal(EntitlementStatus.Active, summary.Status);
        Assert.Equal(EffectiveAccessSource.StoreSubscription, summary.Source);
    }

    [Fact]
    public void RevokedGrant_FallsBackToTheLiveTrial()
    {
        var summary = Describe(LiveTrial, new(null, Now.AddHours(-1)));

        Assert.Equal(EntitlementStatus.Trial, summary.Status);
        Assert.Equal(EffectiveAccessSource.Trial, summary.Source);
        Assert.True(summary.CanWrite);
    }

    [Fact]
    public void RevokedGrant_WithNothingElse_IsExpired_AtTheRevocation()
    {
        var revokedAt = Now.AddHours(-1);
        var complimentary = new ComplimentaryAccess(null, revokedAt);
        var summary = Describe(EndedTrial, complimentary, Refunded);

        Assert.Equal(EntitlementStatus.Expired, summary.Status);
        Assert.False(summary.CanWrite);
        Assert.Equal(EffectiveAccessSource.None, summary.Source);
        Assert.Equal(revokedAt, summary.AccessEndsAtUtc);
        AssertBootstrapAgrees(EndedTrial, complimentary, [Refunded], summary);
    }

    [Fact]
    public void LiveTrial_IsTrial()
    {
        var summary = Describe(LiveTrial, default);

        Assert.Equal(EntitlementStatus.Trial, summary.Status);
        Assert.Equal(LiveTrial.EndsAtUtc, summary.AccessEndsAtUtc);
    }

    [Fact]
    public void EverythingEnded_IsExpired_AndCannotWrite()
    {
        var summary = Describe(EndedTrial, new(null, Now.AddDays(-2)), StoreExpired);

        Assert.Equal(EntitlementStatus.Expired, summary.Status);
        Assert.False(summary.CanWrite);
    }

    [Fact]
    public void AutoRenewOff_WithPaidTimeLeft_IsStillActive()
    {
        var canceled = new PurchaseAccess(StorePurchaseState.Canceled, EntitlementReason.Cancelled, Now.AddDays(5));
        var summary = Describe(EndedTrial, default, canceled);

        Assert.Equal(EntitlementStatus.Active, summary.Status);
        Assert.Equal(EffectiveAccessSource.StoreSubscription, summary.Source);
        Assert.Equal(Now.AddDays(5), summary.AccessEndsAtUtc);
    }

    [Fact]
    public void GrantWithLessThanADayLeft_IsStillActive()
    {
        var summary = Describe(EndedTrial, new(Now.AddMinutes(30), null), Refunded);

        Assert.Equal(EntitlementStatus.Active, summary.Status);
        Assert.Equal(EffectiveAccessSource.Complimentary, summary.Source);
    }

    [Fact]
    public void UnsettledAccount_WithNoRight_ReportsNoStatus_InsteadOfThrowing()
    {
        var summary = Describe(null, default);

        Assert.Null(summary.Status);
        Assert.Equal(EffectiveAccessSource.None, summary.Source);
    }

    [Fact]
    public void ProgramOff_StillReportsAnActiveGrant()
    {
        var summary = EffectiveAccessSummary.Describe(false, null, [], new(GrantEnd2070, null), Now);

        Assert.Equal(EntitlementStatus.Active, summary.Status);
        Assert.Equal(EffectiveAccessSource.Complimentary, summary.Source);
    }
}

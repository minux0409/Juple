using Juple.Application.Billing.GooglePlay;
using Juple.Domain.Billing;
using Juple.UnitTests.Billing.GooglePlay;

namespace Juple.UnitTests.Billing;

public sealed class StoreOrderReferenceTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void TheStoresOrderNumberIsKept_AndALaterAnswerWithoutOneDoesNotEraseIt()
    {
        var snapshot = GoogleTestData.Snapshot(GoogleSubscriptionState.Active, expiry: Now.AddDays(30)) with { OrderId = "GPA.1111-2222" };
        var purchase = new StorePurchase(1, StoreSource.GooglePlay, "juple_monthly", new byte[32], [1], Now);

        purchase.ApplyVerified(GooglePurchaseNormalizer.Normalize(snapshot, Now), "monthly", Now, Now);
        Assert.Equal("GPA.1111-2222", purchase.StoreOrderReference);

        purchase.ApplyVerified(GooglePurchaseNormalizer.Normalize(snapshot with { OrderId = null }, Now), "monthly", Now, Now);
        Assert.Equal("GPA.1111-2222", purchase.StoreOrderReference);

        purchase.ApplyVerified(GooglePurchaseNormalizer.Normalize(snapshot with { OrderId = new string('x', 200) }, Now), "monthly", Now, Now);
        Assert.Equal("GPA.1111-2222", purchase.StoreOrderReference);
    }
}

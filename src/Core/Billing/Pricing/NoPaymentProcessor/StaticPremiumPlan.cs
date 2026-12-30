namespace Bit.Core.Billing.Pricing.NoPaymentProcessor;

/// <summary>
/// The FedRAMP catalog's copy of the cloud Premium plan, with every price set to zero and every Stripe price ID
/// removed.
/// </summary>
public sealed class StaticPremiumPlan : Premium.Plan
{
    public StaticPremiumPlan()
    {
        Name = "Premium";
        LegacyYear = null;
        Available = true;
        Seat = new Premium.Purchasable { Provided = 1 };
        Storage = new Premium.Purchasable { Provided = 5 };
    }
}

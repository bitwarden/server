namespace Bit.Core.Billing.Organizations.Models;

public record OrganizationMetadata(
    bool IsOnSecretsManagerStandalone,
    int OrganizationOccupiedSeats,
    bool SubscriptionChangesBlocked)
{
    public static OrganizationMetadata Default => new OrganizationMetadata(
        false,
        0,
        false);
}

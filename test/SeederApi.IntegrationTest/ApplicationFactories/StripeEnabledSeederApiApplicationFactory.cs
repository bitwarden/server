using Bit.Seeder.Services;

namespace Bit.SeederApi.IntegrationTest.ApplicationFactories;

/// <summary>
/// The default SeederApi host with the real Stripe payment and organization billing services, and no basic-auth
/// accounts.
/// </summary>
public class StripeEnabledSeederApiApplicationFactory : SeederApiApplicationFactory
{
    /// <summary>
    /// Builds the host and creates its database schema.
    /// </summary>
    public StripeEnabledSeederApiApplicationFactory()
        : base(DefaultOptions with { Accounts = [], SubstituteStripeServices = false })
    {
    }

    /// <summary>
    /// Resolves the Stripe billing services in a new scope and returns their concrete types.
    /// </summary>
    internal (Type Organization, Type User) GetStripeBillingServiceTypes()
    {
        using var scope = Services.CreateScope();
        return (
            scope.ServiceProvider.GetRequiredService<IOrganizationStripeBillingService>().GetType(),
            scope.ServiceProvider.GetRequiredService<IUserStripeBillingService>().GetType());
    }
}

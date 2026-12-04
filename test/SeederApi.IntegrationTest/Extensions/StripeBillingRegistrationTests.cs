using Bit.Seeder.Services;
using Bit.SeederApi.IntegrationTest.ApplicationFactories;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Extensions;

/// <summary>
/// Startup validation already proves the SeederApi's Stripe billing registrations resolve, except for the real
/// <c>OrganizationBillingService</c>, which the other test hosts substitute.
/// </summary>
public class StripeBillingRegistrationTests : IClassFixture<StripeEnabledSeederApiApplicationFactory>
{
    private readonly StripeEnabledSeederApiApplicationFactory _factory;

    public StripeBillingRegistrationTests(StripeEnabledSeederApiApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public void BillingServices_ResolveWithTheRealCoreBillingGraph()
    {
        var (organization, user) = _factory.GetStripeBillingServiceTypes();

        Assert.Equal(typeof(OrganizationStripeBillingService), organization);
        Assert.Equal(typeof(UserStripeBillingService), user);
    }
}

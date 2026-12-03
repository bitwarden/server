using Bit.Core.AdminConsole.Entities;
using Bit.Seeder.Options;
using Bit.Seeder.Services;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using NSubstitute.ClearExtensions;

namespace Bit.SeederApi.IntegrationTest.ApplicationFactories;

/// <summary>
/// The default SeederApi host with a substitute <see cref="IOrganizationStripeBillingService"/>, so nothing reaches
/// Stripe or the pricing service.
/// </summary>
public class OrganizationStripeBillingSeederApiApplicationFactory : SeederApiApplicationFactory
{
    private readonly IOrganizationStripeBillingService _billingService;

    /// <summary>
    /// Builds the host and creates its database schema.
    /// </summary>
    public OrganizationStripeBillingSeederApiApplicationFactory()
        : this(Substitute.For<IOrganizationStripeBillingService>())
    {
    }

    private OrganizationStripeBillingSeederApiApplicationFactory(IOrganizationStripeBillingService billingService)
        : base(DefaultOptions with
        {
            ConfigureServices = services =>
            {
                services.RemoveAll<IOrganizationStripeBillingService>();
                services.AddSingleton(billingService);
            }
        })
    {
        _billingService = billingService;
    }

    /// <summary>
    /// Makes billing set the billed organization's gateway customer id to <paramref name="customerId"/> and its
    /// subscription id to <paramref name="subscriptionId"/>.
    /// </summary>
    internal void SimulateBillingSucceeds(string customerId, string subscriptionId)
    {
        _billingService
            .When(s => s.CreateSubscriptionAsync(Arg.Any<Organization>(), Arg.Any<StripeBillingOptions>()))
            .Do(call =>
            {
                var organization = call.Arg<Organization>();
                organization.GatewayCustomerId = customerId;
                organization.GatewaySubscriptionId = subscriptionId;
            });
    }

    /// <summary>
    /// Makes billing fail with an <see cref="InvalidOperationException"/> that has <paramref name="message"/> and
    /// <paramref name="innerException"/>.
    /// </summary>
    internal void SimulateBillingFails(string message, Exception innerException)
    {
        _billingService
            .CreateSubscriptionAsync(Arg.Any<Organization>(), Arg.Any<StripeBillingOptions>())
            .Returns(Task.FromException(new InvalidOperationException(message, innerException)));
    }

    /// <summary>
    /// Fails the test unless <paramref name="organizationId"/> was billed exactly once, with
    /// <paramref name="options"/>, since the last <see cref="ResetBilling"/>.
    /// </summary>
    internal Task AssertBilledOnceAsync(Guid organizationId, StripeBillingOptions options) =>
        _billingService.Received(1).CreateSubscriptionAsync(
            Arg.Is<Organization>(o => o.Id == organizationId),
            options);

    /// <summary>
    /// Fails the test if any organization was billed since the last <see cref="ResetBilling"/>.
    /// </summary>
    internal Task AssertNotBilledAsync() =>
        _billingService.DidNotReceiveWithAnyArgs().CreateSubscriptionAsync(default!, default!);

    /// <summary>
    /// Clears the simulated billing outcome and the recorded billing calls.
    /// </summary>
    internal void ResetBilling() => _billingService.ClearSubstitute(ClearOptions.All);
}

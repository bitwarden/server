using Bit.Core.AdminConsole.Entities;
using Bit.Core.Billing;
using Bit.Core.Billing.Enums;
using Bit.Core.Billing.Organizations.Models;
using Bit.Core.Billing.Organizations.Services;
using Bit.Core.Billing.Pricing;
using Bit.Core.Enums;
using Bit.Core.Exceptions;
using Bit.Core.Models.Business;
using Bit.Core.Models.StaticStore;
using Bit.Core.Settings;
using Bit.Seeder.Data.Enums;
using Bit.Seeder.Options;

namespace Bit.Seeder.Services;

/// <summary>
/// Drives the production billing path (<see cref="OrganizationSale.From"/> →
/// <see cref="IOrganizationBillingService.Finalize"/>) against the shared Stripe <c>sk_test_</c> account.
/// </summary>
/// <remarks>
/// Reusing the Core services is deliberate rather than convenient: <c>OrganizationSale</c>'s constructor is
/// internal to <c>Bit.Core</c>, so <c>From</c> is the only way to build one, and going through it means seeded
/// orgs get the same customer, subscription, and trial shape a real signup does.
/// </remarks>
public sealed class OrganizationStripeBillingService(
    GlobalSettings globalSettings,
    IOrganizationBillingService organizationBillingService,
    IPricingClient pricingClient) : IOrganizationStripeBillingService
{
    /// <summary>
    /// Throws when the host is not configured for Stripe test-mode billing or the plan cannot be billed.
    /// </summary>
    public void ValidateConfiguration(PlanType planType)
    {
        StripeSettingValidator.Validate(globalSettings);

        if (planType == PlanType.Free)
        {
            throw new InvalidOperationException(
                "The Free plan has no Stripe subscription, so it cannot be seeded with Stripe billing. " +
                "Choose a paid plan (e.g. teams-monthly, enterprise-annually) or drop the billing opt-in.");
        }
    }

    /// <summary>
    /// Creates the organization's Stripe customer and subscription through the production billing service.
    /// </summary>
    public async Task CreateSubscriptionAsync(Organization organization, StripeBillingOptions options)
    {
        ValidateConfiguration(organization.PlanType);

        try
        {
            var plan = await pricingClient.GetPlanOrThrow(organization.PlanType);
            var signup = BuildSignup(organization, plan, options);

            await organizationBillingService.Finalize(OrganizationSale.From(organization, signup));
        }
        catch (Exception ex) when (ex is Stripe.StripeException or BillingException or BadRequestException
            or NotFoundException or HttpRequestException)
        {
            throw new InvalidOperationException(
                $"Stripe billing failed for organization '{organization.Id}', which was already committed to the " +
                $"database. Gateway customer: {organization.GatewayCustomerId ?? "<none>"}, subscription: " +
                $"{organization.GatewaySubscriptionId ?? "<none>"}. Cancel any orphaned Stripe objects before " +
                $"re-seeding: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Translates the already-seeded organization back into the signup shape the billing services expect.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Seat and storage quantities on <see cref="OrganizationSignup"/> are <em>additional</em> amounts on top
    /// of what the plan already bundles, while the seeded organization records absolute totals — hence the
    /// back-computation, clamped at zero so a plan whose base exceeds the seeded total never bills negative.
    /// </para>
    /// <para>
    /// The card, country, postal code, and tax ID come from <see cref="StripeBillingOptions.Profile"/>.
    /// <c>TaxIdType</c> stays unset because Core never reads it: it infers the type from the country and
    /// <c>TaxIdNumber</c>, and rejects a number it can't infer before calling Stripe.
    /// </para>
    /// <para>
    /// Secrets Manager is included only when <see cref="Organization.SmSeats"/> has a value and the plan offers
    /// it. The signup then carries the Secrets Manager seats and machine accounts above the plan's base. A Teams
    /// or Enterprise organization seeded without the Secrets Manager opt-in has <c>SmSeats</c> NULL, and inventing
    /// a quantity from NULL would bill for seats nobody asked for. That organization keeps
    /// <c>UseSecretsManager = 1</c> in the database, and its Stripe subscription has no Secrets Manager items.
    /// </para>
    /// </remarks>
    internal static OrganizationSignup BuildSignup(Organization organization, Plan plan, StripeBillingOptions options)
    {
        var address = options.Profile.Address;
        var signup = new OrganizationSignup
        {
            Plan = organization.PlanType,
            AdditionalSeats = AdditionalOver(organization.Seats, plan.PasswordManager.BaseSeats),
            AdditionalStorageGb = (short)AdditionalOver(organization.MaxStorageGb, plan.PasswordManager.BaseStorageGb),
            PaymentMethodType = PaymentMethodType.Card,
            PaymentToken = options.Profile.Card.PaymentMethodId,
            TaxInfo = new TaxInfo
            {
                BillingAddressCountry = address.Country,
                BillingAddressPostalCode = address.PostalCode,
                TaxIdNumber = address.TaxId,
            },
            InitiationPath = "Seeder",
            SkipTrial = options.SkipTrial,
            TrialLength = options.SkipTrial ? null : options.TrialDays,
        };

        if (organization.SmSeats.HasValue && plan.SecretsManager is not null)
        {
            signup.UseSecretsManager = true;
            signup.AdditionalSmSeats = AdditionalOver(organization.SmSeats, plan.SecretsManager.BaseSeats);
            signup.AdditionalServiceAccounts =
                AdditionalOver(organization.SmServiceAccounts, plan.SecretsManager.BaseServiceAccount);
        }

        return signup;
    }

    private static int AdditionalOver(int? total, int baseIncluded) => Math.Max(0, (total ?? 0) - baseIncluded);
}

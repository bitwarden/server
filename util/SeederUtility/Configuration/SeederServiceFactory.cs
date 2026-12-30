using AutoMapper;
using Bit.Core.Billing.Services;
using Bit.Core.Entities;
using Bit.Core.Services;
using Bit.Infrastructure.EntityFramework.Repositories;
using Bit.Seeder.Options;
using Bit.Seeder.Recipes;
using Bit.Seeder.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Bit.SeederUtility.Configuration;

internal static class SeederServiceFactory
{
    internal static SeederServiceScope Create(SeederServiceOptions options)
    {
        var services = new ServiceCollection();
        ServiceCollectionExtension.ConfigureServices(services, enableMangling: options.EnableMangling);
        var provider = services.BuildServiceProvider();
        var scope = provider.CreateScope();
        return new SeederServiceScope(provider, scope, options.DisableDataProtection);
    }
}

internal record SeederServiceOptions
{
    internal required bool EnableMangling { get; init; }

    internal required bool DisableDataProtection { get; init; }
}

internal sealed class SeederServiceScope : IDisposable
{
    internal DatabaseContext Db { get; }

    internal IMapper Mapper { get; }

    internal IPasswordHasher<User> PasswordHasher { get; }

    internal IManglerService Mangler { get; }

    internal Func<ILicensingService> LicensingService { get; }

    internal IAttachmentStorageService AttachmentStorageService { get; }

    internal Func<IOrganizationStripeBillingService> OrganizationStripeBillingService { get; }

    internal Func<IUserStripeBillingService> UserStripeBillingService { get; }

    internal ISeederLicenseSigner LicenseSigner { get; }

    internal ILoggerFactory LoggerFactory { get; }

    internal SeederDependencies ToDependencies()
        => new(Db, Mapper, PasswordHasher, Mangler, LicensingService, AttachmentStorageService, LicenseSigner, LoggerFactory)
        {
            OrganizationStripeBillingService = OrganizationStripeBillingService,
            UserStripeBillingService = UserStripeBillingService,
            DisableDataProtection = _disableDataProtection,
        };

    internal ProviderRecipe CreateProviderRecipe()
        => ActivatorUtilities.CreateInstance<ProviderRecipe>(_scope.ServiceProvider, ToDependencies());

    private readonly ServiceProvider _provider;

    private readonly IServiceScope _scope;

    private readonly bool _disableDataProtection;

    internal SeederServiceScope(ServiceProvider provider, IServiceScope scope, bool disableDataProtection)
    {
        _provider = provider;
        _scope = scope;
        _disableDataProtection = disableDataProtection;
        var sp = scope.ServiceProvider;
        Db = sp.GetRequiredService<DatabaseContext>();
        Mapper = sp.GetRequiredService<IMapper>();
        PasswordHasher = sp.GetRequiredService<IPasswordHasher<User>>();
        Mangler = sp.GetRequiredService<IManglerService>();
        LicensingService = sp.GetRequiredService<ILicensingService>;
        AttachmentStorageService = sp.GetRequiredService<IAttachmentStorageService>();
        // Deferred so the billing DI graph (IOrganizationBillingService -> IBraintreeGateway, IStripeAdapter,
        // ISubscriberService -> IPriceIncreaseScheduler -> IFeatureService) is only constructed by commands
        // that actually opt into Stripe billing, not on every command. Closes over the scope, not the root
        // provider: the billing graph is scoped and transient throughout, and capturing it on the root
        // provider would outlive the DbContext it depends on.
        OrganizationStripeBillingService = () => sp.GetRequiredService<IOrganizationStripeBillingService>();
        UserStripeBillingService = () => sp.GetRequiredService<IUserStripeBillingService>();
        LicenseSigner = sp.GetRequiredService<ISeederLicenseSigner>();
        LoggerFactory = sp.GetRequiredService<ILoggerFactory>();
    }

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
    }
}

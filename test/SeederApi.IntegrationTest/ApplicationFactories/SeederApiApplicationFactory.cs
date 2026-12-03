using System.Text.Json;
using AspNetCoreRateLimit;
using Bit.Core.AdminConsole.Enums.Provider;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.Billing.Enums;
using Bit.Core.Billing.Organizations.Services;
using Bit.Core.Billing.Services;
using Bit.Core.Enums;
using Bit.Core.Platform.Mail.Delivery;
using Bit.Core.Platform.Push;
using Bit.Core.Platform.PushRegistration.Internal;
using Bit.Core.Repositories;
using Bit.Core.Services;
using Bit.Infrastructure.EntityFramework.AdminConsole.Models;
using Bit.Infrastructure.EntityFramework.Auth.Models;
using Bit.Infrastructure.EntityFramework.Billing.Models;
using Bit.Infrastructure.EntityFramework.Models;
using Bit.Infrastructure.EntityFramework.Pam.Models;
using Bit.Infrastructure.EntityFramework.Providers.Models;
using Bit.Infrastructure.EntityFramework.Repositories;
using Bit.Infrastructure.EntityFramework.SecretsManager.Models;
using Bit.Seeder.Queries;
using Bit.Seeder.Scenes;
using Bit.Seeder.Services;
using Bit.SeederApi.Models.Request;
using Bit.SeederApi.Models.Response;
using Bit.Test.Common.Helpers;
using Duende.IdentityModel.Client;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;
using CorePolicy = Bit.Core.AdminConsole.Entities.Policy;
using NoopRepos = Bit.Core.Repositories.Noop;
using Policy = Bit.Infrastructure.EntityFramework.AdminConsole.Models.Policy;
using Secret = Bit.Infrastructure.EntityFramework.SecretsManager.Models.Secret;

namespace Bit.SeederApi.IntegrationTest.ApplicationFactories;

/// <summary>
/// Runs the SeederApi host in process over an in-memory SQLite database that this factory owns. Tests reach the
/// host through the HTTP client accessors and the intent methods. The default variant does not record plays and
/// has one basic-auth account.
/// </summary>
public class SeederApiApplicationFactory : IAsyncLifetime
{
    private static readonly (string Username, string Password) _defaultAccount = ("username", "pass");

    private readonly SeederApiApplicationFactoryOptions _options;
    private readonly SqliteConnection _connection;
    private readonly WebApplicationFactory<Startup> _factory;
    private readonly Lazy<HttpClient> _seedClient;

    /// <summary>
    /// Builds the default host and creates its database schema.
    /// </summary>
    public SeederApiApplicationFactory()
        : this(DefaultOptions)
    {
    }

    private protected SeederApiApplicationFactory(SeederApiApplicationFactoryOptions options)
    {
        _options = options;
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        _factory = new WebApplicationFactory<Startup>().WithWebHostBuilder(ConfigureWebHost);

        using (var scope = _factory.Services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<DatabaseContext>().Database.EnsureCreated();
        }

        _seedClient = new Lazy<HttpClient>(CreateAuthenticatedClient);
    }

    private protected IServiceProvider Services => _factory.Services;

    private protected static SeederApiApplicationFactoryOptions DefaultOptions => new()
    {
        NullLicenseCertificate = true,
        Accounts = [_defaultAccount]
    };

    private protected static SeederApiApplicationFactoryOptions InPlayOptions => new()
    {
        PlayIdTracking = true,
        Accounts = [_defaultAccount]
    };

    /// <summary>
    /// Creates a client that sends no credentials.
    /// </summary>
    internal HttpClient CreateClient() => _factory.CreateClient();

    /// <summary>
    /// Creates a client that signs every request with this host's first basic-auth account.
    /// </summary>
    internal HttpClient CreateAuthenticatedClient()
    {
        if (_options.Accounts.Count == 0)
        {
            throw new InvalidOperationException("This host has no basic-auth accounts.");
        }

        var (username, password) = _options.Accounts[0];
        var client = _factory.CreateClient();
        client.SetBasicAuthentication(username, password);
        return client;
    }

    /// <inheritdoc />
    public Task InitializeAsync() => Task.CompletedTask;

    /// <inheritdoc />
    public async Task DisposeAsync()
    {
        if (_seedClient.IsValueCreated)
        {
            _seedClient.Value.Dispose();
        }

        await _factory.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private async Task<T> QueryAsync<T>(Func<DatabaseContext, Task<T>> query)
    {
        using var scope = _factory.Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<DatabaseContext>());
    }

    private async Task WithServicesAsync(Func<IServiceProvider, Task> action)
    {
        using var scope = _factory.Services.CreateScope();
        await action(scope.ServiceProvider);
    }

    private void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Tests never change the configuration files, so the host does not watch them. On macOS, a test run that
        // builds more than 256 hosts with these watches hangs. The host reads this before it adds the files.
        builder.UseSetting("hostBuilder:reloadConfigOnChange", "false");

        builder.ConfigureAppConfiguration(config =>
        {
            // Turn OpenTelemetry off. As the first source, any later source such as an environment variable can
            // turn it back on.
            config.Sources.Insert(0, new MemoryConfigurationSource
            {
                InitialData = new Dictionary<string, string?>
                {
                    { "OpenTelemetry:Enabled", "false" },
                    { "OTEL_SDK_DISABLED", "true" }
                }
            });

            config.SetBasePath(AppContext.BaseDirectory)
                .AddJsonFile("appsettings.json")
                .AddJsonFile("appsettings.Development.json");

            // The legacy test base loaded the Identity project's user secrets, and this host still does.
            config.AddUserSecrets("bitwarden-Identity");

            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                // AddDatabaseRepositories registers the EF repositories for this provider. The connection string
                // is never used, because the DbContext options are replaced below.
                { "globalSettings:databaseProvider", "postgres" },
                { "globalSettings:postgreSql:connectionString", "Host=localhost;Username=test;Password=test;Database=test" },
                // An empty Redis connection string selects the in-memory distributed cache.
                { "globalSettings:distributedCache:redis:connectionString", "" },
                { "globalSettings:attachment:connectionString", null },
                { "globalSettings:events:connectionString", null },
                { "globalSettings:send:connectionString", null },
                { "globalSettings:notifications:connectionString", null },
                { "globalSettings:storage:connectionString", null },
                // With no development directory, IdentityServer uses an ephemeral signing key.
                { "globalSettings:developmentDirectory", null },
                { "globalSettings:enableEmailVerification", "true" },
                { "globalSettings:disableUserRegistration", "false" },
                { "globalSettings:disableEmailNewDevice", "false" },
                { "globalSettings:webPush:vapidPublicKey", "BGBtAM0bU3b5jsB14IjBYarvJZ6rWHilASLudTTYDDBi7a-3kebo24Yus_xYeOMZ863flAXhFAbkL6GVSrxgErg" },
                { "globalSettings:launchDarkly:flagValues:web-push", "true" }
            });

            config.AddInMemoryCollection(VariantSettings());
        });

        builder.ConfigureTestServices(services =>
        {
            services.Remove(services.First(sd => sd.ServiceType == typeof(DbContextOptions<DatabaseContext>)));

            // Keep data protection keys in memory. Register this before the database: the EF model keeps the data
            // protector of the first provider that builds it, and every host in the process shares that model.
            services.AddDataProtection().UseEphemeralDataProtectionProvider();

            services.AddScoped(sp => new DbContextOptionsBuilder<DatabaseContext>()
                .UseSqlite(_connection)
                .UseApplicationServiceProvider(sp)
                .Options);

            // Seeded names and emails are stored as given.
            services.TryAddSingleton<IManglerService, NoOpManglerService>();

            Replace<ILicensingService, NoopLicensingService>(services);
            Replace<IPushRegistrationService, NoopPushRegistrationService>(services);
            // Events are written to the test database instead of Azure storage.
            Replace<IEventWriteService, RepositoryEventWriteService>(services);
            Replace<IEventRepository, EventRepository>(services);
            Replace<IMailDeliveryService, NoopMailDeliveryService>(services);
            Replace<IInstallationDeviceRepository, NoopRepos.InstallationDeviceRepository>(services);

            // Requests come from the whitelisted address that the startup filter sets, so the rate limiter
            // doesn't fail tests.
            services.Configure<IpRateLimitOptions>(options =>
            {
                options.IpWhitelist = [FakeRemoteIpStartupFilter.WhitelistedIp];
            });
            services.AddSingleton<IStartupFilter, FakeRemoteIpStartupFilter>();

            services.AddSingleton<ILoggerFactory, NullLoggerFactory>();

            if (_options.SubstituteStripeServices)
            {
                Replace(services, Substitute.For<IStripePaymentService>());
                Replace(services, Substitute.For<IOrganizationBillingService>());
            }

            if (!_options.PlayIdTracking)
            {
                services.AddSingleton<IPlayIdService, NeverPlayIdServices>();
                services.AddHttpContextAccessor();
            }

            _options.ConfigureServices?.Invoke(services);

            // The scheduled jobs are not under test, and running them in parallel hosts causes errors.
            var jobsHostedService = services.First(sd =>
                sd.ServiceType == typeof(IHostedService) && sd.ImplementationType == typeof(Jobs.JobsHostedService));
            services.Remove(jobsHostedService);
        });
    }

    private Dictionary<string, string?> VariantSettings()
    {
        var settings = new Dictionary<string, string?>();

        if (_options.PlayIdTracking)
        {
            settings["globalSettings:testPlayIdTrackingEnabled"] = "true";
        }

        if (_options.SelfHosted)
        {
            settings["globalSettings:selfHosted"] = "true";
            // AddPush rejects self-hosted startup without an installation id.
            settings["globalSettings:installation:id"] = "10000000-0000-0000-0000-000000000000";
            // Self-hosted keeps data protection keys under /etc/bitwarden by default, which CI can't write to.
            settings["globalSettings:dataProtection:directory"] =
                Path.Join(Path.GetTempPath(), $"seeder-dp-{Guid.NewGuid()}");
        }

        if (_options.NullLicenseCertificate)
        {
            // A developer's user secrets must not change how license signing behaves.
            settings["globalSettings:licenseCertificatePath"] = null;
            settings["globalSettings:licenseCertificatePassword"] = null;
        }

        for (var i = 0; i < _options.Accounts.Count; i++)
        {
            settings[$"seederSettings:Accounts:{i}:Username"] = _options.Accounts[i].Username;
            settings[$"seederSettings:Accounts:{i}:Password"] = _options.Accounts[i].Password;
        }

        return settings;
    }

    private static void Replace<TService, TImplementation>(IServiceCollection services)
        where TService : class
        where TImplementation : class, TService
    {
        services.RemoveAll<TService>();
        services.AddSingleton<TService, TImplementation>();
    }

    private static void Replace<TService>(IServiceCollection services, TService implementation)
        where TService : class
    {
        services.RemoveAll<TService>();
        services.AddSingleton(implementation);
    }

    /// <summary>
    /// Posts a scene to POST /seed under <paramref name="playId"/> with the authenticated client and returns the
    /// raw response.
    /// </summary>
    internal Task<HttpResponseMessage> PostSceneRequestAsync(string playId, string template, object arguments) =>
        _seedClient.Value.PostAsJsonAsync("/seed", new SeedRequestModel
        {
            Template = template,
            Arguments = JsonSerializer.SerializeToElement(arguments, arguments.GetType())
        }, playId);

    /// <summary>
    /// Posts a scene, fails the test unless it succeeds, and returns the scene's result.
    /// </summary>
    internal async Task<JsonElement> PostSceneAsync(string playId, string template, object arguments)
    {
        var response = await PostSceneRequestAsync(playId, template, arguments);
        await Assert.SuccessResponseAsync(response);

        var model = await response.Content.ReadFromJsonAsync<SceneResponseModel>();
        Assert.NotNull(model);
        Assert.NotNull(model!.Result);
        return (JsonElement)model.Result!;
    }

    /// <summary>
    /// Seeds a verified user with a random email under <paramref name="playId"/>.
    /// </summary>
    internal async Task<SeededUser> SeedUserAsync(string playId)
    {
        var result = await PostSceneAsync(playId, nameof(SingleUserScene), new SingleUserScene.Request
        {
            Email = $"user-{Guid.NewGuid():N}@example.com",
            Password = "asdfasdfasdf",
            EmailVerified = true
        });

        return new SeededUser(result.GetProperty("userId").GetGuid(), result.GetProperty("decryptedKeyB64").GetString()!);
    }

    /// <summary>
    /// Seeds a 10-seat Enterprise organization and its owner under <paramref name="playId"/>.
    /// </summary>
    internal async Task<SeededOrganization> SeedOrganizationAsync(string playId)
    {
        var owner = await SeedUserAsync(playId);
        var result = await PostSceneAsync(playId, nameof(SingleOrganizationScene), new SingleOrganizationScene.Request
        {
            OwnerUserId = owner.UserId,
            PlanType = PlanType.EnterpriseAnnually,
            Name = "Guard Org",
            Domain = $"guard-{Guid.NewGuid():N}.example.com",
            Seats = 10
        });

        return new SeededOrganization(
            result.GetProperty("organizationId").GetGuid(),
            result.GetProperty("organizationUserId").GetGuid(),
            result.GetProperty("organizationKeyB64").GetString()!,
            owner);
    }

    /// <summary>
    /// Seeds a folder in <paramref name="user"/>'s vault and returns its id.
    /// </summary>
    internal async Task<Guid> SeedFolderAsync(string playId, SeededUser user)
    {
        var result = await PostSceneAsync(playId, nameof(UserFolderScene), new UserFolderScene.Request
        {
            UserId = user.UserId,
            UserKeyB64 = user.UserKeyB64,
            FolderName = "Folder"
        });

        return result.GetProperty("folderId").GetGuid();
    }

    // The SeederApi exposes no read or write for the rows below, so these methods reach the host's database and
    // repositories through DI. A host running outside the test process would need the API to expose them.

    internal Task<User> GetUserAsync(Guid userId) =>
        QueryAsync(db => db.Users.SingleAsync(u => u.Id == userId));

    internal Task<User> GetUserWithoutTrackingAsync(Guid userId) =>
        QueryAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == userId));

    internal Task<string> GetUserEmailAsync(Guid userId) =>
        QueryAsync(db => db.Users.Where(u => u.Id == userId).Select(u => u.Email).SingleAsync());

    internal Task<bool> UserExistsWithEmailAsync(string email) =>
        QueryAsync(db => db.Users.AnyAsync(u => u.Email == email));

    internal bool UserExistsWithEmailEndingWith(string email)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DatabaseContext>();
        return db.Users.Any(u => u.Email.EndsWith(email));
    }

    internal Task<bool> EitherUserExistsAsync(Guid userId, Guid otherUserId) =>
        QueryAsync(db => db.Users.AnyAsync(u => u.Id == userId || u.Id == otherUserId));

    internal Task<AuthRequest> GetAuthRequestAsync(Guid authRequestId) =>
        QueryAsync(db => db.AuthRequests.SingleAsync(ar => ar.Id == authRequestId));

    internal Task<bool> AuthRequestExistsForUserAsync(Guid userId) =>
        QueryAsync(db => db.AuthRequests.AnyAsync(ar => ar.UserId == userId));

    internal Task<bool> SsoUserLinkExistsAsync(Guid userId, Guid organizationId) =>
        QueryAsync(db => db.SsoUsers.AnyAsync(su => su.UserId == userId && su.OrganizationId == organizationId));

    internal Task<SsoUser> GetSsoUserAsync(Guid organizationId, Guid userId) =>
        QueryAsync(db => db.SsoUsers.SingleAsync(su => su.OrganizationId == organizationId && su.UserId == userId));

    internal Task<bool> UserCipherExistsAsync(Guid cipherId, Guid userId) =>
        QueryAsync(db => db.Ciphers.AnyAsync(c => c.Id == cipherId && c.UserId == userId));

    internal Task<Organization> GetOrganizationAsync(Guid organizationId) =>
        QueryAsync(db => db.Organizations.SingleAsync(o => o.Id == organizationId));

    internal Task<List<Organization>> GetOrganizationsAsync(Guid organizationId, Guid otherOrganizationId) =>
        QueryAsync(db => db.Organizations
            .Where(o => o.Id == organizationId || o.Id == otherOrganizationId)
            .ToListAsync());

    internal Task<bool> OrganizationExistsAsync(Guid organizationId) =>
        QueryAsync(db => db.Organizations.AnyAsync(o => o.Id == organizationId));

    internal Task<bool> OrganizationExistsWithNameAsync(string name) =>
        QueryAsync(db => db.Organizations.AnyAsync(o => o.Name == name));

    internal Task<bool> OrganizationExistsWithNameStartingWithAsync(string namePrefix) =>
        QueryAsync(db => db.Organizations.AnyAsync(o => o.Name.StartsWith(namePrefix)));

    internal Task<bool> PlanMigrationCohortExistsAsync(string cohortName) =>
        QueryAsync(db => db.OrganizationPlanMigrationCohorts.AnyAsync(c => c.Name == cohortName));

    internal Task<OrganizationUser> GetOrganizationUserAsync(Guid organizationUserId) =>
        QueryAsync(db => db.OrganizationUsers.SingleAsync(ou => ou.Id == organizationUserId));

    internal Task<bool> OrganizationUserExistsForUserOrEmailAsync(Guid organizationId, Guid userId, string email) =>
        QueryAsync(db => db.OrganizationUsers.AnyAsync(ou =>
            ou.OrganizationId == organizationId
            && (ou.UserId == userId || ou.Email == email)));

    internal Task<List<Policy>> GetPoliciesAsync(Guid organizationId) =>
        QueryAsync(db => db.Policies
            .Where(p => p.OrganizationId == organizationId).ToListAsync());

    internal Task<int> CountAccessRulesAsync(Guid organizationId) =>
        QueryAsync(db => db.AccessRules.CountAsync(r => r.OrganizationId == organizationId));

    internal Task<bool> AccessRuleExistsAsync(Guid accessRuleId, Guid organizationId) =>
        QueryAsync(db => db.AccessRules.AnyAsync(r =>
            r.Id == accessRuleId && r.OrganizationId == organizationId));

    internal Task<bool> CollectionExistsAsync(Guid collectionId, Guid organizationId) =>
        QueryAsync(db => db.Collections.AnyAsync(c =>
            c.Id == collectionId && c.OrganizationId == organizationId));

    internal Task<bool> CollectionIsGovernedByAccessRuleAsync(Guid collectionId, Guid accessRuleId) =>
        QueryAsync(db => db.Collections.AnyAsync(c =>
            c.Id == collectionId && c.AccessRuleId == accessRuleId));

    internal Task<bool> GroupExistsAsync(Guid groupId, Guid organizationId) =>
        QueryAsync(db => db.Groups.AnyAsync(g =>
            g.Id == groupId && g.OrganizationId == organizationId));

    internal Task<bool> OrganizationCipherExistsAsync(Guid cipherId, Guid organizationId) =>
        QueryAsync(db => db.Ciphers.AnyAsync(c =>
            c.Id == cipherId && c.OrganizationId == organizationId));

    internal Task<int> CountEventsAsync(Guid organizationId, Guid? actingUserId) =>
        QueryAsync(db => db.Events.CountAsync(e =>
            e.OrganizationId == organizationId && e.ActingUserId == actingUserId));

    /// <summary>
    /// Saves <paramref name="policy"/> through the policy repository, which sets its id.
    /// </summary>
    internal Task AddPolicyAsync(CorePolicy policy) =>
        WithServicesAsync(services => services.GetRequiredService<IPolicyRepository>().CreateAsync(policy));

    /// <summary>
    /// Sets the organization's status to <see cref="OrganizationStatusType.Managed"/>, as a provider-managed client.
    /// </summary>
    internal Task MarkOrganizationProviderManagedAsync(Guid organizationId) =>
        WithServicesAsync(async services =>
        {
            var organizationRepository = services.GetRequiredService<IOrganizationRepository>();
            var organization = await organizationRepository.GetByIdAsync(organizationId);
            organization!.Status = OrganizationStatusType.Managed;
            await organizationRepository.ReplaceAsync(organization);
        });

    internal Task<Provider> GetProviderAsync(Guid providerId) =>
        QueryAsync(db => db.Providers.SingleAsync(p => p.Id == providerId));

    internal Task<bool> ProviderExistsAsync(Guid providerId) =>
        QueryAsync(db => db.Providers.AnyAsync(p => p.Id == providerId));

    internal Task<bool> ProviderExistsWithNameAsync(string name) =>
        QueryAsync(db => db.Providers.AnyAsync(p => p.Name == name));

    internal Task<bool> ProviderExistsWithNameEndingWithAsync(string providerName) =>
        QueryAsync(db => db.Providers.AnyAsync(p => p.Name!.EndsWith(providerName)));

    internal Task<ProviderUser> GetProviderAdminAsync(Guid providerId) =>
        QueryAsync(db => db.ProviderUsers.SingleAsync(pu =>
            pu.ProviderId == providerId && pu.Type == ProviderUserType.ProviderAdmin));

    internal Task<ProviderUser> GetProviderUserAsync(Guid providerUserId) =>
        QueryAsync(db => db.ProviderUsers.SingleAsync(pu => pu.Id == providerUserId));

    internal Task<bool> ProviderUserExistsAsync(Guid providerUserId) =>
        QueryAsync(db => db.ProviderUsers.AnyAsync(pu => pu.Id == providerUserId));

    internal Task<bool> ProviderHasUsersAsync(Guid providerId) =>
        QueryAsync(db => db.ProviderUsers.AnyAsync(pu => pu.ProviderId == providerId));

    internal Task<bool> UserIsProviderUserAsync(Guid userId) =>
        QueryAsync(db => db.ProviderUsers.AnyAsync(pu => pu.UserId == userId));

    internal Task<ProviderOrganization> GetProviderOrganizationAsync(Guid providerId) =>
        QueryAsync(db => db.ProviderOrganizations.SingleAsync(po => po.ProviderId == providerId));

    internal Task<bool> ProviderHasOrganizationsAsync(Guid providerId) =>
        QueryAsync(db => db.ProviderOrganizations.AnyAsync(po => po.ProviderId == providerId));

    internal Task<bool> ProviderOrganizationExistsAsync(Guid providerId, Guid organizationId) =>
        QueryAsync(db => db.ProviderOrganizations.AnyAsync(po =>
            po.ProviderId == providerId && po.OrganizationId == organizationId));

    internal Task<bool> OrganizationHasProviderAsync(Guid organizationId) =>
        QueryAsync(db => db.ProviderOrganizations.AnyAsync(po => po.OrganizationId == organizationId));

    internal Task<bool> EitherOrganizationHasProviderAsync(Guid organizationId, Guid otherOrganizationId) =>
        QueryAsync(db => db.ProviderOrganizations.AnyAsync(po =>
            po.OrganizationId == organizationId || po.OrganizationId == otherOrganizationId));

    internal Task<int> CountProviderOrganizationsAsync(Guid organizationId) =>
        QueryAsync(db => db.ProviderOrganizations.CountAsync(po => po.OrganizationId == organizationId));

    internal Task<List<ProviderPlan>> GetProviderPlansAsync(Guid providerId) =>
        QueryAsync(db => db.ProviderPlans.Where(pp => pp.ProviderId == providerId).ToListAsync());

    internal Task<ProviderPlan> GetProviderPlanAsync(Guid providerId) =>
        QueryAsync(db => db.ProviderPlans.SingleAsync(pp => pp.ProviderId == providerId));

    internal Task<bool> ProviderHasPlansAsync(Guid providerId) =>
        QueryAsync(db => db.ProviderPlans.AnyAsync(pp => pp.ProviderId == providerId));

    internal Task<Project> GetProjectAsync(Guid projectId) =>
        QueryAsync(db => db.Project.SingleAsync(p => p.Id == projectId));

    internal Task<Secret> GetSecretWithProjectsAsync(Guid secretId) =>
        QueryAsync(db => db.Secret.Include(s => s.Projects).SingleAsync(s => s.Id == secretId));

    internal Task<ServiceAccount> GetServiceAccountAsync(Guid serviceAccountId) =>
        QueryAsync(db => db.ServiceAccount.SingleAsync(sa => sa.Id == serviceAccountId));

    internal Task<UserProjectAccessPolicy> GetUserProjectAccessPolicyAsync(Guid organizationUserId, Guid projectId) =>
        QueryAsync(db => db.UserProjectAccessPolicy.SingleAsync(ap =>
            ap.OrganizationUserId == organizationUserId && ap.GrantedProjectId == projectId));

    internal Task<ServiceAccountProjectAccessPolicy> GetServiceAccountProjectAccessPolicyAsync(
        Guid serviceAccountId, Guid projectId) =>
        QueryAsync(db => db.ServiceAccountProjectAccessPolicy.SingleAsync(ap =>
            ap.ServiceAccountId == serviceAccountId && ap.GrantedProjectId == projectId));

    internal Task<ApiKey> GetApiKeyAsync(Guid apiKeyId) =>
        QueryAsync(db => db.ApiKeys.SingleAsync(k => k.Id == apiKeyId));

    internal Task<int> CountApiKeysAsync(Guid apiKeyId) =>
        QueryAsync(db => db.ApiKeys.CountAsync(k => k.Id == apiKeyId));

    internal Task<bool> ServiceAccountHasApiKeyAsync(Guid serviceAccountId) =>
        QueryAsync(db => db.ApiKeys.AnyAsync(k => k.ServiceAccountId == serviceAccountId));

    internal Task<bool> OrganizationHasProjectsAsync(Guid organizationId) =>
        QueryAsync(db => db.Project.AnyAsync(p => p.OrganizationId == organizationId));

    internal Task<bool> OrganizationHasSecretsAsync(Guid organizationId) =>
        QueryAsync(db => db.Secret.AnyAsync(s => s.OrganizationId == organizationId));

    internal Task<bool> OrganizationUserHasProjectAccessPolicyAsync(Guid organizationUserId) =>
        QueryAsync(db => db.UserProjectAccessPolicy.AnyAsync(ap => ap.OrganizationUserId == organizationUserId));

    internal Task<bool> ProjectHasUserAccessPolicyAsync(Guid projectId) =>
        QueryAsync(db => db.UserProjectAccessPolicy.AnyAsync(ap => ap.GrantedProjectId == projectId));

    internal Task<bool> ProjectHasGroupAccessPolicyAsync(Guid projectId) =>
        QueryAsync(db => db.GroupProjectAccessPolicy.AnyAsync(ap => ap.GrantedProjectId == projectId));

    internal Task<PamTargetSystem> GetPamTargetSystemAsync(Guid targetSystemId) =>
        QueryAsync(db => db.PamTargetSystems.SingleAsync(t => t.Id == targetSystemId));

    internal Task<PamAccessConnector> GetPamAccessConnectorAsync(Guid accessConnectorId) =>
        QueryAsync(db => db.PamAccessConnectors.SingleAsync(c => c.Id == accessConnectorId));

    internal Task<bool> PamAssignmentExistsAsync(Guid assignmentId, Guid accessConnectorId, Guid targetSystemId) =>
        QueryAsync(db => db.PamAccessConnectorTargetAssignments.AnyAsync(a =>
            a.Id == assignmentId && a.AccessConnectorId == accessConnectorId && a.TargetSystemId == targetSystemId));

    internal Task<PamRotationConfig> GetPamRotationConfigAsync(Guid rotationConfigId) =>
        QueryAsync(db => db.PamRotationConfigs.SingleAsync(c => c.Id == rotationConfigId));

    internal Task<PamRotationJob> GetPamRotationJobAsync(Guid jobId) =>
        QueryAsync(db => db.PamRotationJobs.SingleAsync(j => j.Id == jobId));

    internal Task<PamRotationJobStateQuery.Response> GetPamRotationJobStateAsync(Guid jobId) =>
        PostQueryAsync<PamRotationJobStateQuery.Response>(nameof(PamRotationJobStateQuery),
            new PamRotationJobStateQuery.Request { JobId = jobId });

    internal Task<PamAccessConnectorStateQuery.Response> GetPamAccessConnectorStateAsync(Guid accessConnectorId) =>
        PostQueryAsync<PamAccessConnectorStateQuery.Response>(nameof(PamAccessConnectorStateQuery),
            new PamAccessConnectorStateQuery.Request { AccessConnectorId = accessConnectorId });

    internal Task<OrganizationCipherQuery.Response> GetOrganizationCipherStateAsync(Guid cipherId) =>
        PostQueryAsync<OrganizationCipherQuery.Response>(nameof(OrganizationCipherQuery),
            new OrganizationCipherQuery.Request { CipherId = cipherId });

    private async Task<TResponse> PostQueryAsync<TResponse>(string template, object arguments)
    {
        var response = await _seedClient.Value.PostAsJsonAsync("/query", new QueryRequestModel
        {
            Template = template,
            Arguments = JsonSerializer.SerializeToElement(arguments, arguments.GetType())
        });
        await Assert.SuccessResponseAsync(response);

        var result = await response.Content.ReadFromJsonAsync<TResponse>();
        Assert.NotNull(result);
        return result;
    }
}

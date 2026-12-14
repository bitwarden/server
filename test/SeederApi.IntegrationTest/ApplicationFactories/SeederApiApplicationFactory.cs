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
using Bit.Pam.Enums;
using Bit.Seeder.Options;
using Bit.Seeder.Queries;
using Bit.Seeder.Scenes;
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
/// Runs the SeederApi host in process over an in-memory SQLite database that this factory owns.
/// </summary>
/// <remarks>
/// The SeederApi has no endpoints for the rows the read and write intent methods touch, so those methods use the
/// host's services directly. A host outside the test process would need endpoints for them.
/// </remarks>
public class SeederApiApplicationFactory : IAsyncLifetime
{
    private static readonly (string Username, string Password) _defaultAccount = ("username", "pass");

    /// <summary>
    /// Settings every variant shares. They apply after the configuration files and user secrets.
    /// </summary>
    /// <remarks>
    /// <c>globalSettings:databaseProvider</c> makes the host register the EF repositories. The factory replaces the
    /// host's DbContext options with its in-memory SQLite connection, so the PostgreSQL connection string is never used.
    /// </remarks>
    private static readonly Dictionary<string, string?> _sharedSettings = new()
    {
        { "globalSettings:databaseProvider", "postgres" },
        { "globalSettings:postgreSql:connectionString", "Host=localhost;Username=test;Password=test;Database=test" },
        { "globalSettings:distributedCache:redis:connectionString", "" },
        { "globalSettings:attachment:connectionString", null },
        { "globalSettings:events:connectionString", null },
        { "globalSettings:send:connectionString", null },
        { "globalSettings:notifications:connectionString", null },
        { "globalSettings:storage:connectionString", null },
        { "globalSettings:developmentDirectory", null }
    };

    private readonly SeederApiApplicationFactoryOptions _options;
    private readonly SqliteConnection _connection;
    private readonly WebApplicationFactory<Startup> _factory;
    private readonly Lazy<HttpClient> _seedClient;

    /// <summary>
    /// Builds a host that records no plays and has one basic-auth account, and creates its database schema.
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

    private protected IServiceProvider Services => _factory.Services;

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

    /// <summary>
    /// Creates a client that sends no credentials.
    /// </summary>
    internal HttpClient CreateClient() => _factory.CreateClient();

    /// <summary>
    /// Creates a client that signs every request with this host's first basic-auth account.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The host has no basic-auth accounts.
    /// </exception>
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

    /// <summary>
    /// Posts the <paramref name="template"/> scene to POST /seed under <paramref name="playId"/> and returns the
    /// response without checking it.
    /// </summary>
    internal Task<HttpResponseMessage> PostSceneRequestAsync(string playId, string template, object arguments) =>
        _seedClient.Value.PostAsJsonAsync("/seed", new SeedRequestModel
        {
            Template = template,
            Arguments = JsonSerializer.SerializeToElement(arguments, arguments.GetType())
        }, playId);

    /// <summary>
    /// Posts the <paramref name="template"/> scene, fails the test unless it succeeds, and returns the scene's result.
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
    /// Seeds a 10-seat Enterprise organization and its owner under <paramref name="playId"/>, with any plan feature
    /// <paramref name="overrides"/>.
    /// </summary>
    internal async Task<SeededOrganization> SeedOrganizationAsync(string playId, OrganizationOverrides? overrides = null)
    {
        var owner = await SeedUserAsync(playId);
        var result = await PostSceneAsync(playId, nameof(SingleOrganizationScene), new SingleOrganizationScene.Request
        {
            OwnerUserId = owner.UserId,
            PlanType = PlanType.EnterpriseAnnually,
            Name = "Guard Org",
            Domain = $"guard-{Guid.NewGuid():N}.example.com",
            Seats = 10,
            Overrides = overrides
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

    internal Task<User> GetUserAsync(Guid userId) =>
        QueryAsync(db => db.Users.SingleAsync(u => u.Id == userId));

    internal Task<User> GetUserWithoutTrackingAsync(Guid userId) =>
        QueryAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == userId));

    internal Task<string> GetUserEmailAsync(Guid userId) =>
        QueryAsync(db => db.Users.Where(u => u.Id == userId).Select(u => u.Email).SingleAsync());

    internal Task<bool> UserExistsAsync(Guid userId) =>
        QueryAsync(db => db.Users.AnyAsync(u => u.Id == userId));

    /// <summary>
    /// Matches the email as given, or as the mangler writes it (<c>local+id@domain</c>).
    /// </summary>
    internal bool UserExistsWithEmailOrMangledEmail(string email)
    {
        var atIndex = email.IndexOf('@');
        var mangledLocalPartPrefix = $"{email[..atIndex]}+";
        var domainSuffix = email[atIndex..];

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DatabaseContext>();
        return db.Users.Any(u =>
            u.Email == email || (u.Email.StartsWith(mangledLocalPartPrefix) && u.Email.EndsWith(domainSuffix)));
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

    internal Task<bool> OrganizationExistsWithNameEndingWithAsync(string name) =>
        QueryAsync(db => db.Organizations.AnyAsync(o => o.Name.EndsWith(name)));

    internal Task<bool> OrganizationExistsWithNameContainingAsync(string value) =>
        QueryAsync(db => db.Organizations.AnyAsync(o => o.Name.Contains(value)));

    /// <summary>
    /// Reads the organization's invite link through <see cref="IOrganizationInviteLinkRepository"/>, as the server
    /// does when the link is opened, so <c>Code</c> comes back unprotected.
    /// </summary>
    internal async Task<Core.AdminConsole.Entities.OrganizationInviteLink?> GetOrganizationInviteLinkAsync(
        Guid organizationId)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IOrganizationInviteLinkRepository>()
            .GetByOrganizationIdAsync(organizationId);
    }

    internal Task<bool> OrganizationInviteLinkExistsAsync(Guid organizationId) =>
        QueryAsync(db => db.OrganizationInviteLinks.AnyAsync(l => l.OrganizationId == organizationId));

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

    /// <summary>
    /// The status the server derives now for the access request and the lease it produced, if any.
    /// </summary>
    internal Task<(AccessRequestStatus Status, AccessLeaseStatus? LeaseStatus)> GetAccessRequestStatusAsync(
        Guid accessRequestId) =>
        QueryAsync(async db =>
        {
            var now = DateTime.UtcNow;
            var request = await db.AccessRequests.SingleAsync(r => r.Id == accessRequestId);
            var lease = await db.AccessLeases.SingleOrDefaultAsync(l => l.AccessRequestId == accessRequestId);
            var status = AccessStatusDerivation.ComputeStatus(request.Action, lease is not null,
                request.ExtensionOfLeaseId is not null, request.NotAfter, now);
            AccessLeaseStatus? leaseStatus = lease is null
                ? null
                : AccessStatusDerivation.ComputeLeaseStatus(lease.Action, lease.NotAfter, now);
            return (status, leaseStatus);
        });

    internal Task<List<AccessDecision>> GetAccessDecisionsAsync(Guid accessRequestId) =>
        QueryAsync(db => db.AccessDecisions.Where(d => d.AccessRequestId == accessRequestId).ToListAsync());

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
    /// Saves <paramref name="policy"/> and sets its id.
    /// </summary>
    internal Task AddPolicyAsync(CorePolicy policy) =>
        WithServicesAsync(services => services.GetRequiredService<IPolicyRepository>().CreateAsync(policy));

    /// <summary>
    /// Sets the status of <paramref name="organizationId"/> to <see cref="OrganizationStatusType.Managed"/>.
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

    private static void DisableOpenTelemetryUnlessOverridden(IConfigurationBuilder config) =>
        config.Sources.Insert(0, new MemoryConfigurationSource
        {
            InitialData = new Dictionary<string, string?>
            {
                { "OpenTelemetry:Enabled", "false" },
                { "OTEL_SDK_DISABLED", "true" }
            }
        });

    private static void RemoveScheduledJobs(IServiceCollection services) =>
        services.Remove(services.First(sd =>
            sd.ServiceType == typeof(IHostedService) && sd.ImplementationType == typeof(Jobs.JobsHostedService)));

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
        builder.UseSetting("hostBuilder:reloadConfigOnChange", "false");

        builder.ConfigureAppConfiguration(config =>
        {
            DisableOpenTelemetryUnlessOverridden(config);

            config.SetBasePath(AppContext.BaseDirectory)
                .AddJsonFile("appsettings.json")
                .AddJsonFile("appsettings.Development.json");

            config.AddInMemoryCollection(_sharedSettings);
            config.AddInMemoryCollection(VariantSettings());
        });

        builder.ConfigureTestServices(services =>
        {
            services.Remove(services.First(sd => sd.ServiceType == typeof(DbContextOptions<DatabaseContext>)));

            services.AddDataProtection().UseEphemeralDataProtectionProvider();

            services.AddScoped(sp => new DbContextOptionsBuilder<DatabaseContext>()
                .UseSqlite(_connection)
                .UseApplicationServiceProvider(sp)
                .Options);

            Replace<ILicensingService, NoopLicensingService>(services);
            Replace<IPushRegistrationService, NoopPushRegistrationService>(services);
            Replace<IEventWriteService, RepositoryEventWriteService>(services);
            Replace<IEventRepository, EventRepository>(services);
            Replace<IMailDeliveryService, NoopMailDeliveryService>(services);
            Replace<IInstallationDeviceRepository, NoopRepos.InstallationDeviceRepository>(services);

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

            RemoveScheduledJobs(services);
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
            settings["globalSettings:installation:id"] = "10000000-0000-0000-0000-000000000000";
            settings["globalSettings:dataProtection:directory"] =
                Path.Join(Path.GetTempPath(), $"seeder-dp-{Guid.NewGuid()}");
        }

        if (_options.NullLicenseCertificate)
        {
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

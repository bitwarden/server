using System.Text.Json;
using AutoMapper;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.Billing.Enums;
using Bit.Core.Billing.Organizations.Services;
using Bit.Core.Billing.Services;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Platform.Mail.Delivery;
using Bit.Core.Platform.Push;
using Bit.Core.Platform.PushRegistration.Internal;
using Bit.Core.Repositories;
using Bit.Core.Services;
using Bit.Infrastructure.EntityFramework.Repositories;
using Bit.Seeder.Models;
using Bit.Seeder.Options;
using Bit.Seeder.Recipes;
using Bit.Seeder.Scenes;
using Bit.Seeder.Services;
using Bit.SeederApi.Models.Request;
using Bit.SeederApi.Models.Response;
using Bit.SeederApi.Services;
using Bit.Test.Common.Helpers;
using Duende.IdentityModel.Client;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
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

namespace Bit.SeederApi.IntegrationTest.Fixtures.Hosts;

/// <summary>
/// Runs the SeederApi host in process over an in-memory SQLite database that this factory owns.
/// </summary>
/// <remarks>
/// The SeederApi has no endpoints for the rows the write intent methods touch, so those methods use the host's
/// services directly. A host outside the test process would need endpoints for them.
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

        Data = new SeededDataSource(_factory.Services, _seedClient);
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

    internal SeededDataSource Data { get; }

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

    /// <summary>
    /// Seeds a provider, its members and its clients through <see cref="ProviderRecipe"/>.
    /// </summary>
    internal async Task<ProviderSeedResult> SeedProviderAsync(ProviderOptions options)
    {
        using var scope = _factory.Services.CreateScope();
        var services = scope.ServiceProvider;
        var deps = new SeederDependencies(
            services.GetRequiredService<DatabaseContext>(),
            services.GetRequiredService<IMapper>(),
            services.GetRequiredService<IPasswordHasher<User>>(),
            services.GetRequiredService<IManglerService>(),
            services.GetRequiredService<Func<ILicensingService>>(),
            services.GetRequiredService<IAttachmentStorageService>(),
            services.GetRequiredService<ISeederLicenseSigner>(),
            services.GetRequiredService<ILoggerFactory>());
        return await ActivatorUtilities.CreateInstance<ProviderRecipe>(services, deps).SeedAsync(options);
    }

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

    private static void DisableOpenTelemetryUnlessOverridden(IConfigurationBuilder config) =>
        config.Sources.Insert(0, new MemoryConfigurationSource
        {
            InitialData = new Dictionary<string, string?>
            {
                { "OpenTelemetry:Enabled", "false" },
                { "OTEL_SDK_DISABLED", "true" }
            }
        });

    private static void RemoveHostedService<THostedService>(IServiceCollection services)
        where THostedService : IHostedService =>
        services.Remove(services.First(sd =>
            sd.ServiceType == typeof(IHostedService) && sd.ImplementationType == typeof(THostedService)));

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

            RemoveHostedService<Jobs.JobsHostedService>(services);
            RemoveHostedService<SshKeyPoolFillService>(services);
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
}

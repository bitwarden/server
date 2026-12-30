using AutoMapper;
using Bit.Core.Entities;
using Bit.Infrastructure.EntityFramework.Repositories;
using Bit.RustSDK;
using Bit.Seeder.Models;
using Bit.Seeder.Pipeline;
using Bit.Seeder.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Xunit;
using static Bit.SeederApi.IntegrationTest.Steps.SeederStepTestHelpers;

namespace Bit.SeederApi.IntegrationTest.Pipeline;

public sealed class SecretsManagerPresetTests : IDisposable
{
    private const string _presetName = "features.vault";

    private readonly SqliteConnection _connection;
    private readonly ServiceCollection _services = new();
    private readonly ServiceProvider _databaseProvider;
    private readonly DatabaseContext _db;

    public SecretsManagerPresetTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        var databaseServices = new ServiceCollection();
        databaseServices.AddLogging();
        databaseServices.AddDataProtection();
        databaseServices.AddDbContext<DatabaseContext>(opts =>
        {
            opts.UseSqlite(_connection);

            // EF caches the model per context type, so a cached one would carry the converters of an earlier
            // test's disposed IDataProtector.
            opts.ReplaceService<IModelCacheKeyFactory, NonCachingModelCacheKeyFactory>();
        });
        databaseServices.AddAutoMapper(typeof(UserRepository));

        _databaseProvider = databaseServices.BuildServiceProvider();
        _db = _databaseProvider.GetRequiredService<DatabaseContext>();
        _db.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _databaseProvider.Dispose();
        _connection.Dispose();
    }

    [Fact]
    public async Task Preset_WithMachineAccountsAndGrants_SeedsEachAccountAndGrantItNamesAsync()
    {
        var result = await SeedAsync(
            new SeedSecretsManagerGrant { User = "julian.marsh", Project = "ci-runners" },
            new SeedSecretsManagerGrant { User = "julian.marsh", MachineAccount = "ci-deploy", Write = true },
            new SeedSecretsManagerGrant { Group = "Finance", Project = "analytics-api", Write = true },
            new SeedSecretsManagerGrant { Group = "Finance", MachineAccount = "audit-export" });

        var names = ReadSeededNames(result);
        Assert.Equal(
            ["machine account audit-export", "machine account ci-deploy"],
            _db.ServiceAccount.AsEnumerable().Select(a => names[a.Id]).Order());
        Assert.Equal(
            [
                ("group Finance", "machine account audit-export", true, false),
                ("group Finance", "project analytics-api", true, true),
                ("machine account ci-deploy", "project analytics-api", true, false),
                ("machine account ci-deploy", "project ci-runners", true, true),
                ("user julian.marsh", "machine account ci-deploy", true, true),
                ("user julian.marsh", "project ci-runners", true, false)
            ],
            ReadGrants(names));
    }

    [Fact]
    public async Task Preset_WithTheSameGrantInAnotherCase_SeedsItOnceAsync()
    {
        var result = await SeedAsync(
            new SeedSecretsManagerGrant { User = "julian.marsh", Project = "ci-runners" },
            new SeedSecretsManagerGrant { User = "Julian.Marsh", Project = "ci-runners" });

        Assert.Single(ReadGrants(ReadSeededNames(result)), g => g.Grantee == "user julian.marsh");
    }

    [Fact]
    public async Task Preset_WithAccessTokens_ReturnsATokenForEachStoredApiKeyAsync()
    {
        var result = await SeedAsync();

        var names = ReadSeededNames(result);
        var stored = _db.ApiKeys.ToDictionary(k => k.Id.ToString());
        Assert.Equal(
            [("ci-deploy", "github-actions"), ("ci-deploy", "local-debugging")],
            result.Credentials.AccessTokens.Select(t => (t.MachineAccount, t.Name)));
        Assert.Equal(
            [("machine account ci-deploy", "github-actions"), ("machine account ci-deploy", "local-debugging")],
            result.Credentials.AccessTokens
                .Select(t => stored[t.Token.Split('.')[1]])
                .Select(k => (names[k.ServiceAccountId.GetValueOrDefault()], Decrypt(k.Name, result))));
    }

    [Fact]
    public async Task Preset_WithAMachineAccountCount_SeedsThatManyWithoutAccessAsync()
    {
        var reader = new StubSeedReader().Add($"presets.{_presetName}", new SeedPreset
        {
            Organization = new SeedPresetOrganization
            {
                Name = "Acme",
                Domain = "acme.example",
                Seats = 10,
                SecretsManager = new SeedPresetSecretsManager()
            },
            Secrets = new SeedPresetSecrets { MachineAccounts = 3 }
        });

        var result = await SeedAsync(reader);

        Assert.Equal(
            ["payments-api-development", "payments-api-production", "payments-api-staging"],
            _db.ServiceAccount.AsEnumerable().Select(a => Decrypt(a.Name, result)).Order());
        Assert.Empty(_db.ApiKeys);
        Assert.Empty(_db.AccessPolicies);
    }

    [Fact]
    public void Preset_WithAGrantThatBreaksARule_IsRejectedWithNothingToRun()
    {
        var reader = NewReader(new SeedSecretsManagerGrant { User = "julian.marsh", Project = "ci-runners", Read = false });

        var ex = Assert.Throws<InvalidOperationException>(() => PresetLoader.RegisterRecipe(_presetName, reader, _services));

        Assert.Contains("grants user 'julian.marsh' access to project 'ci-runners' without read", ex.Message);
        Assert.Empty(_services);
    }

    private Task<PipelineExecutionResult> SeedAsync(params SeedSecretsManagerGrant[] grants) => SeedAsync(NewReader(grants));

    private async Task<PipelineExecutionResult> SeedAsync(StubSeedReader reader)
    {
        _services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();
        _services.AddSingleton<IManglerService>(new NoOpManglerService());
        _services.AddSingleton<ISeedReader>(reader);
        _services.AddSingleton(new SeederSettings());
        PresetLoader.RegisterRecipe(_presetName, reader, _services);
        await using var provider = _services.BuildServiceProvider();
        var committer = new BulkCommitter(
            _db,
            _databaseProvider.GetRequiredService<IMapper>(),
            disableDataProtection: false,
            manglingEnabled: false,
            playId: null);

        return await new RecipeExecutor(_presetName, provider, committer).ExecuteAsync();
    }

    private static StubSeedReader NewReader(params SeedSecretsManagerGrant[] grants) => new StubSeedReader()
        .Add($"presets.{_presetName}", new SeedPreset
        {
            Organization = new SeedPresetOrganization
            {
                Name = "Acme",
                Domain = "acme.example",
                Seats = 10,
                SecretsManager = new SeedPresetSecretsManager()
            },
            Roster = new SeedPresetRoster { Fixture = "team" },
            Secrets = new SeedPresetSecrets { Fixture = "vault" },
            SecretsManagerGrants = [.. grants]
        })
        .Add("rosters.team", new SeedRoster
        {
            Users =
            [
                new SeedRosterUser { FirstName = "Ada", LastName = "Owner", Role = "owner" },
                new SeedRosterUser { FirstName = "Julian", LastName = "Marsh" }
            ],
            Groups = [new SeedRosterGroup { Name = "Finance", Members = ["julian.marsh"] }]
        })
        .Add("secrets.vault", new SeedSecretCatalog
        {
            Projects = [new SeedProject { Name = "ci-runners" }, new SeedProject { Name = "analytics-api" }],
            Secrets = [],
            MachineAccounts =
            [
                new SeedMachineAccount
                {
                    Name = "ci-deploy",
                    AccessTokens =
                    [
                        new SeedAccessToken { Name = "github-actions" },
                        new SeedAccessToken { Name = "local-debugging" }
                    ],
                    Grants =
                    [
                        new SeedMachineAccountGrant { Project = "ci-runners", Write = true },
                        new SeedMachineAccountGrant { Project = "analytics-api" }
                    ]
                },
                new SeedMachineAccount { Name = "audit-export" }
            ]
        });

    private Dictionary<Guid, string> ReadSeededNames(PipelineExecutionResult result)
    {
        var users = _db.OrganizationUsers.Include(ou => ou.User).AsEnumerable()
            .Select(ou => (ou.Id, Name: $"user {ou.User.Email.Split('@')[0]}"));
        var groups = _db.Groups.AsEnumerable().Select(g => (g.Id, Name: $"group {g.Name}"));
        var projects = _db.Project.AsEnumerable().Select(p => (p.Id, Name: $"project {Decrypt(p.Name, result)}"));
        var machineAccounts = _db.ServiceAccount.AsEnumerable()
            .Select(a => (a.Id, Name: $"machine account {Decrypt(a.Name, result)}"));

        return users.Concat(groups).Concat(projects).Concat(machineAccounts).ToDictionary(e => e.Id, e => e.Name);
    }

    private List<(string Grantee, string Target, bool Read, bool Write)> ReadGrants(Dictionary<Guid, string> names) =>
        [.. _db.Database.SqlQueryRaw<AccessPolicyRow>(
            """
            SELECT COALESCE("OrganizationUserId", "GroupId", "ServiceAccountId") AS "GranteeId",
                   COALESCE("GrantedProjectId", "GrantedServiceAccountId") AS "GrantedId",
                   "Read",
                   "Write"
            FROM "AccessPolicy"
            """)
            .AsEnumerable()
            .Select(p => (names[p.GranteeId], names[p.GrantedId], p.Read, p.Write))
            .Order()];

    private static string Decrypt(string encrypted, PipelineExecutionResult result)
    {
        Assert.NotNull(result.Credentials.OrganizationKeyB64);
        return RustSdkService.DecryptString(encrypted, result.Credentials.OrganizationKeyB64);
    }

    private sealed record AccessPolicyRow(Guid GranteeId, Guid GrantedId, bool Read, bool Write);

    private sealed class NonCachingModelCacheKeyFactory : IModelCacheKeyFactory
    {
        public object Create(DbContext context, bool designTime) => new object();
    }
}

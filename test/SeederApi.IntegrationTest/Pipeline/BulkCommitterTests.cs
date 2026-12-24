using AutoMapper;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.Entities;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.Utilities;
using Bit.Infrastructure.EntityFramework.Repositories;
using Bit.Seeder.Data.Enums;
using Bit.Seeder.Factories;
using Bit.Seeder.Pipeline;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Pipeline;

/// <summary>
/// Verifies what <see cref="BulkCommitter"/> writes to the raw <c>User.Key</c> and <c>User.MasterPassword</c>
/// columns with data protection enabled and disabled, against an in-memory SQLite database.
/// </summary>
public sealed class BulkCommitterTests : IDisposable
{
    private const string _key = "2.known-key";
    private const string _masterPassword = "known-hash";
    private const string _dataProtectionPrefix = "P|";

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _provider;
    private readonly DatabaseContext _db;

    public BulkCommitterTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        services.AddDbContext<DatabaseContext>(opts =>
        {
            opts.UseSqlite(_connection);

            // EF caches the model per context type, so a cached one would carry the converters of an earlier
            // test's disposed IDataProtector. The protected-path test is the first to call Protect on non-null values.
            opts.ReplaceService<IModelCacheKeyFactory, NonCachingModelCacheKeyFactory>();
        });
        services.AddAutoMapper(typeof(UserRepository));

        _provider = services.BuildServiceProvider();
        _db = _provider.GetRequiredService<DatabaseContext>();
        _db.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _provider.Dispose();
        _connection.Dispose();
    }

    [Fact]
    public void Commit_ProtectionDisabled_WritesKeyAndMasterPasswordUnchanged()
    {
        CommitUser(disableDataProtection: true);

        Assert.Equal(_key, ReadRawKey());
        Assert.Equal(_masterPassword, ReadRawMasterPassword());
    }

    [Fact]
    public void Commit_ProtectionEnabled_WritesKeyAndMasterPasswordWithPrefix()
    {
        CommitUser(disableDataProtection: false);

        Assert.StartsWith(_dataProtectionPrefix, ReadRawKey());
        Assert.StartsWith(_dataProtectionPrefix, ReadRawMasterPassword());
    }

    [Fact]
    public void Commit_SecretInProject_WritesProjectSecretJoinAndVersion()
    {
        var organization = new Organization
        {
            Id = CombGuid.Generate(),
            Name = "Acme",
            BillingEmail = "billing@acme.example",
            Plan = "Enterprise"
        };
        var project = new Project { Id = CombGuid.Generate(), OrganizationId = organization.Id, Name = "2.name" };
        var secret = new Secret
        {
            Id = CombGuid.Generate(),
            OrganizationId = organization.Id,
            Key = "2.key",
            Value = "2.value",
            Note = "2.note"
        };
        var context = new SeederContext(_provider);
        context.Organizations.Add(organization);
        context.Projects.Add(project);
        context.Secrets.Add(secret);
        context.ProjectSecrets.Add((project.Id, secret.Id));
        context.SecretVersions.Add(new SecretVersion
        {
            Id = CombGuid.Generate(),
            SecretId = secret.Id,
            Value = "2.value",
            VersionDate = secret.RevisionDate
        });

        Commit(context, disableDataProtection: false);

        var written = _db.Secret.AsNoTracking().Include(s => s.Projects).Include(s => s.SecretVersions).Single();
        Assert.Equal((secret.Id, "2.key", "2.value", "2.note"), (written.Id, written.Key, written.Value, written.Note));
        var writtenProject = Assert.Single(written.Projects);
        Assert.Equal((project.Id, "2.name"), (writtenProject.Id, writtenProject.Name));
        var version = Assert.Single(written.SecretVersions);
        Assert.Equal((written.Value, written.RevisionDate), (version.Value, version.VersionDate));
    }

    [Fact]
    public void Commit_MachineAccountWithTokenAndPolicies_WritesRowsWithTheirDiscriminators()
    {
        var organization = new Organization
        {
            Id = CombGuid.Generate(),
            Name = "Acme",
            BillingEmail = "billing@acme.example",
            Plan = "Enterprise"
        };
        var member = new OrganizationUser { Id = CombGuid.Generate(), OrganizationId = organization.Id };
        var group = new Group { Id = CombGuid.Generate(), OrganizationId = organization.Id, Name = "Finance" };
        var project = new Project { Id = CombGuid.Generate(), OrganizationId = organization.Id, Name = "2.project" };
        var account = new ServiceAccount { Id = CombGuid.Generate(), OrganizationId = organization.Id, Name = "2.account" };
        var token = new ApiKey
        {
            Id = CombGuid.Generate(),
            ServiceAccountId = account.Id,
            Name = "2.token",
            ClientSecretHash = "hash",
            Scope = "[\"api.secrets\"]",
            EncryptedPayload = "2.payload",
            Key = "2.key"
        };
        var context = new SeederContext(_provider);
        context.Organizations.Add(organization);
        context.OrganizationUsers.Add(member);
        context.Groups.Add(group);
        context.Projects.Add(project);
        context.ServiceAccounts.Add(account);
        context.ApiKeys.Add(token);
        context.AccessPolicies.AddRange(
        [
            AccessPolicySeeder.Create(GranteeType.OrganizationUser, member.Id, GrantableType.Project, project.Id, read: true, write: false),
            AccessPolicySeeder.Create(GranteeType.OrganizationUser, member.Id, GrantableType.ServiceAccount, account.Id, read: true, write: true),
            AccessPolicySeeder.Create(GranteeType.Group, group.Id, GrantableType.Project, project.Id, read: true, write: true),
            AccessPolicySeeder.Create(GranteeType.Group, group.Id, GrantableType.ServiceAccount, account.Id, read: true, write: false),
            AccessPolicySeeder.Create(GranteeType.ServiceAccount, account.Id, GrantableType.Project, project.Id, read: true, write: true)
        ]);

        Commit(context, disableDataProtection: false);

        var writtenAccount = _db.ServiceAccount.AsNoTracking().Single();
        Assert.Equal((account.Id, organization.Id, "2.account"), (writtenAccount.Id, writtenAccount.OrganizationId, writtenAccount.Name));
        var writtenToken = _db.ApiKeys.AsNoTracking().Single();
        Assert.Equal(
            (token.Id, account.Id, "2.token", "hash", token.Scope, "2.payload", "2.key"),
            (writtenToken.Id, writtenToken.ServiceAccountId, writtenToken.Name, writtenToken.ClientSecretHash,
                writtenToken.Scope, writtenToken.EncryptedPayload, writtenToken.Key));
        Assert.Equal(
            [
                new("group_project", group.Id, project.Id, true, true),
                new("group_service_account", group.Id, account.Id, true, false),
                new("service_account_project", account.Id, project.Id, true, true),
                new("user_project", member.Id, project.Id, true, false),
                new("user_service_account", member.Id, account.Id, true, true)
            ],
            ReadRawAccessPolicies());
    }

    private void Commit(SeederContext context, bool disableDataProtection) =>
        new BulkCommitter(
            _db,
            _provider.GetRequiredService<IMapper>(),
            disableDataProtection,
            manglingEnabled: true,
            playId: null).Commit(context);

    private void CommitUser(bool disableDataProtection)
    {
        var context = new SeederContext(_provider);
        context.Users.Add(new User
        {
            Id = CombGuid.Generate(),
            Email = $"bulk-committer-{Guid.NewGuid():N}@bw.example",
            SecurityStamp = Guid.NewGuid().ToString(),
            ApiKey = "test-api-key",
            Key = _key,
            MasterPassword = _masterPassword,
        });

        Commit(context, disableDataProtection);
    }

    private string ReadRawKey() =>
        _db.Database.SqlQueryRaw<string>("SELECT \"Key\" AS \"Value\" FROM \"User\"").Single();

    private string ReadRawMasterPassword() =>
        _db.Database.SqlQueryRaw<string>("SELECT \"MasterPassword\" AS \"Value\" FROM \"User\"").Single();

    private List<AccessPolicyRow> ReadRawAccessPolicies() =>
        [.. _db.Database.SqlQueryRaw<AccessPolicyRow>(
            """
            SELECT "Discriminator",
                   COALESCE("OrganizationUserId", "GroupId", "ServiceAccountId") AS "GranteeId",
                   COALESCE("GrantedProjectId", "GrantedServiceAccountId") AS "GrantedId",
                   "Read",
                   "Write"
            FROM "AccessPolicy"
            ORDER BY "Discriminator"
            """)];

    private sealed record AccessPolicyRow(string Discriminator, Guid GranteeId, Guid GrantedId, bool Read, bool Write);

    private sealed class NonCachingModelCacheKeyFactory : IModelCacheKeyFactory
    {
        public object Create(DbContext context, bool designTime) => new object();
    }
}

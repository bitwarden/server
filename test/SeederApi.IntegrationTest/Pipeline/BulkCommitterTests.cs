using AutoMapper;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.Entities;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.Utilities;
using Bit.Infrastructure.EntityFramework.Repositories;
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

    private sealed class NonCachingModelCacheKeyFactory : IModelCacheKeyFactory
    {
        public object Create(DbContext context, bool designTime) => new object();
    }
}

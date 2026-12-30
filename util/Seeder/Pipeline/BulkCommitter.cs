using AutoMapper;
using Bit.Core.SecretsManager.Entities;
using Bit.Infrastructure.EntityFramework.Repositories;
using LinqToDB;
using LinqToDB.Data;
using LinqToDB.EntityFrameworkCore;
using LinqToDB.Mapping;
using Microsoft.EntityFrameworkCore;
using EfAccessPolicy = Bit.Infrastructure.EntityFramework.SecretsManager.Models.AccessPolicy;
using EfApiKey = Bit.Infrastructure.EntityFramework.SecretsManager.Models.ApiKey;
using EfCipher = Bit.Infrastructure.EntityFramework.Vault.Models.Cipher;
using EfCollection = Bit.Infrastructure.EntityFramework.AdminConsole.Models.Collection;
using EfCollectionCipher = Bit.Infrastructure.EntityFramework.Models.CollectionCipher;
using EfCollectionGroup = Bit.Infrastructure.EntityFramework.AdminConsole.Models.CollectionGroup;
using EfCollectionUser = Bit.Infrastructure.EntityFramework.AdminConsole.Models.CollectionUser;
using EfFolder = Bit.Infrastructure.EntityFramework.Vault.Models.Folder;
using EfGroup = Bit.Infrastructure.EntityFramework.Models.Group;
using EfGroupProjectAccessPolicy = Bit.Infrastructure.EntityFramework.SecretsManager.Models.GroupProjectAccessPolicy;
using EfGroupServiceAccountAccessPolicy = Bit.Infrastructure.EntityFramework.SecretsManager.Models.GroupServiceAccountAccessPolicy;
using EfGroupUser = Bit.Infrastructure.EntityFramework.Models.GroupUser;
using EfOrganization = Bit.Infrastructure.EntityFramework.AdminConsole.Models.Organization;
using EfOrganizationApiKey = Bit.Infrastructure.EntityFramework.Models.OrganizationApiKey;
using EfOrganizationDomain = Bit.Infrastructure.EntityFramework.Models.OrganizationDomain;
using EfOrganizationUser = Bit.Infrastructure.EntityFramework.Models.OrganizationUser;
using EfPlayItem = Bit.Infrastructure.EntityFramework.Models.PlayItem;
using EfPolicy = Bit.Infrastructure.EntityFramework.AdminConsole.Models.Policy;
using EfProject = Bit.Infrastructure.EntityFramework.SecretsManager.Models.Project;
using EfSecret = Bit.Infrastructure.EntityFramework.SecretsManager.Models.Secret;
using EfSecretVersion = Bit.Infrastructure.EntityFramework.SecretsManager.Models.SecretVersion;
using EfServiceAccount = Bit.Infrastructure.EntityFramework.SecretsManager.Models.ServiceAccount;
using EfServiceAccountProjectAccessPolicy = Bit.Infrastructure.EntityFramework.SecretsManager.Models.ServiceAccountProjectAccessPolicy;
using EfSsoConfig = Bit.Infrastructure.EntityFramework.Auth.Models.SsoConfig;
using EfUser = Bit.Infrastructure.EntityFramework.Models.User;
using EfUserProjectAccessPolicy = Bit.Infrastructure.EntityFramework.SecretsManager.Models.UserProjectAccessPolicy;
using EfUserServiceAccountAccessPolicy = Bit.Infrastructure.EntityFramework.SecretsManager.Models.UserServiceAccountAccessPolicy;

namespace Bit.Seeder.Pipeline;

/// <summary>
/// Flushes accumulated entities from <see cref="SeederContext"/> to the database via BulkCopy.
/// </summary>
/// <remarks>
/// Entities are committed in foreign-key-safe order (Organizations → OrgApiKeys → Policies → Users → OrgUsers → … → Folders → Ciphers → Projects → Secrets → ProjectSecrets → SecretVersions → ServiceAccounts → ApiKeys → AccessPolicies).
/// Most Core entities require AutoMapper conversion to their EF counterparts before insert.
/// Cipher uses a seeder-internal <see cref="CipherBulkRow"/> projection — see <see cref="BulkInsertCiphers"/>.
/// With data protection disabled, User uses <see cref="UserBulkRow"/> — see <see cref="BulkInsertUnprotectedUsers"/>.
/// Each list is cleared after insert so the context is ready for the next pipeline run.
/// With a play id, <c>PlayItem</c> rows follow the Organization and User inserts directly, so a later failure in
/// the same commit still leaves those rows tracked.
///
/// CollectionUser, CollectionGroup and SecretVersion require an explicit table name in BulkCopyOptions because
/// they lack .ToTable() mappings in DatabaseContext, so LinqToDB cannot resolve their table names
/// automatically. Table names vary by provider — SQL Server uses singular names while EF Core-managed
/// providers use pluralized names.
/// </remarks>
/// <seealso cref="SeederContext"/>
/// <seealso cref="RecipeExecutor"/>
internal sealed class BulkCommitter(
    DatabaseContext db,
    IMapper mapper,
    bool disableDataProtection,
    bool manglingEnabled,
    string? playId)
{
    internal void Commit(SeederContext context)
    {
        EnsureUserEmailsUnique(context.Users);
        var organizationPlayItems = CreatePlayItems(context.Organizations, Core.Entities.PlayItem.Create);
        var userPlayItems = CreatePlayItems(context.Users, Core.Entities.PlayItem.Create);

        MapCopyAndClear<Core.AdminConsole.Entities.Organization, EfOrganization>(context.Organizations);

        MapCopyAndClear<Core.Entities.PlayItem, EfPlayItem>(organizationPlayItems);

        MapCopyAndClear<Core.Entities.OrganizationDomain, EfOrganizationDomain>(context.OrganizationDomains);

        MapAndCopy<Core.Entities.OrganizationApiKey, EfOrganizationApiKey>(context.OrganizationApiKey);

        MapCopyAndClear<Core.AdminConsole.Entities.Policy, EfPolicy>(context.Policies);

        CommitSsoConfigs(context.SsoConfigs);

        if (disableDataProtection)
        {
            BulkInsertUnprotectedUsers(context.Users);
        }
        else
        {
            MapCopyAndClear<Core.Entities.User, EfUser>(context.Users);
        }

        MapCopyAndClear<Core.Entities.PlayItem, EfPlayItem>(userPlayItems);

        MapCopyAndClear<Core.Entities.OrganizationUser, EfOrganizationUser>(context.OrganizationUsers);

        MapCopyAndClear<Core.AdminConsole.Entities.Group, EfGroup>(context.Groups);

        MapCopyAndClear<Core.AdminConsole.Entities.GroupUser, EfGroupUser>(context.GroupUsers);

        MapCopyAndClear<Core.Entities.Collection, EfCollection>(context.Collections);

        MapCopyAndClear<Core.Entities.CollectionUser, EfCollectionUser>(context.CollectionUsers,
            GetTableName<EfCollectionUser>());

        MapCopyAndClear<Core.Entities.CollectionGroup, EfCollectionGroup>(context.CollectionGroups,
            GetTableName<EfCollectionGroup>());

        MapCopyAndClear<Core.Vault.Entities.Folder, EfFolder>(context.Folders);

        BulkInsertCiphers(context.Ciphers);

        MapCopyAndClear<Core.Entities.CollectionCipher, EfCollectionCipher>(context.CollectionCiphers);

        MapCopyAndClear<Project, EfProject>(context.Projects);

        MapCopyAndClear<Secret, EfSecret>(context.Secrets);

        CommitProjectSecrets(context.ProjectSecrets);

        MapCopyAndClear<SecretVersion, EfSecretVersion>(context.SecretVersions,
            GetTableName<EfSecretVersion>());

        MapCopyAndClear<ServiceAccount, EfServiceAccount>(context.ServiceAccounts);

        MapCopyAndClear<ApiKey, EfApiKey>(context.ApiKeys);

        CommitAccessPolicies(context.AccessPolicies);
    }

    /// <summary>
    /// Throws when mangling is disabled and any of <paramref name="users"/> has the email of an existing User.
    /// </summary>
    private void EnsureUserEmailsUnique(List<Core.Entities.User> users)
    {
        if (manglingEnabled || users.Count is 0)
        {
            return;
        }

        var emails = users.Select(u => u.Email).ToList();

        if (db.Users.Any(u => emails.Contains(u.Email)))
        {
            throw new InvalidOperationException(
                "A User with an email from this seed already exists in the database, so no rows were inserted. " +
                "Without mangling, the same data can be seeded only once per database. To seed it again, turn on " +
                "mangling: --mangle on the command line, or \"mangle\": true in the scene request.");
        }
    }

    /// <summary>
    /// Creates one PlayItem per entity, or none without a play id.
    /// </summary>
    private List<Core.Entities.PlayItem> CreatePlayItems<T>(
        List<T> entities,
        Func<T, string, Core.Entities.PlayItem> create)
    {
        if (playId is null)
        {
            return [];
        }

        var playItems = entities.Select(entity => create(entity, playId)).ToList();
        playItems.ForEach(playItem => playItem.SetNewId());

        return playItems;
    }

    /// <summary>
    /// Builds BulkCopy options without a timeout. SqlBulkCopy's 30-second default is too short for large
    /// presets against a remote database. Zero means no limit, which is acceptable for a dev tool: the
    /// operator can cancel the CLI, and a stuck SeederApi seed ends when that process is stopped.
    /// </summary>
    private static BulkCopyOptions WithoutTimeout(string? tableName = null) => new() { TableName = tableName, BulkCopyTimeout = 0 };

    /// <summary>
    /// Resolves the table name for an EF entity type from the EF Core model,
    /// falling back to the C# class name for SQL Server.
    /// </summary>
    private string? GetTableName<TEf>() where TEf : class =>
        db.Database.IsSqlServer()
            ? typeof(TEf).Name
            : db.Model.FindEntityType(typeof(TEf))?.GetTableName();

    private void MapCopyAndClear<TCore, TEf>(List<TCore> entities, string? tableName = null) where TEf : class
    {
        if (entities.Count is 0)
        {
            return;
        }

        var mapped = entities.Select(e => mapper.Map<TEf>(e));

        db.BulkCopy(WithoutTimeout(tableName), mapped);

        entities.Clear();
    }

    private void MapAndCopy<TCore, TEf>(TCore? entity) where TCore : class where TEf : class
    {
        if (entity is null)
        {
            return;
        }

        var mapped = mapper.Map<TEf>(entity);
        db.BulkCopy(WithoutTimeout(), new[] { mapped });
    }

    /// <summary>
    /// Commits SsoConfig rows via EF Add/SaveChanges rather than BulkCopy: <c>SsoConfig.Id</c> is a
    /// database identity (long) that the EF change tracker populates on insert. The EF model inherits
    /// the Core entity, so only the settable columns are copied (CreationDate/RevisionDate default to UtcNow).
    /// Organizations are already flushed (BulkCopy above), so the FK is satisfied.
    /// </summary>
    private void CommitSsoConfigs(List<Core.Auth.Entities.SsoConfig> ssoConfigs)
    {
        if (ssoConfigs.Count is 0)
        {
            return;
        }

        foreach (var config in ssoConfigs)
        {
            db.SsoConfigs.Add(new EfSsoConfig
            {
                OrganizationId = config.OrganizationId,
                Enabled = config.Enabled,
                Data = config.Data,
            });
        }

        db.SaveChanges();
        ssoConfigs.Clear();
    }

    /// <summary>
    /// Uses SaveChanges because <c>ProjectSecret</c> is EF's implicit join entity and has no class for BulkCopy to map.
    /// </summary>
    private void CommitProjectSecrets(List<(Guid ProjectId, Guid SecretId)> projectSecrets)
    {
        if (projectSecrets.Count is 0)
        {
            return;
        }

        db.Set<Dictionary<string, object>>("ProjectSecret").AddRange(projectSecrets.Select(ps =>
            new Dictionary<string, object>
            {
                ["ProjectsId"] = ps.ProjectId,
                ["SecretsId"] = ps.SecretId
            }));

        db.SaveChanges();
        projectSecrets.Clear();
    }

    /// <summary>
    /// Uses SaveChanges because every access policy type shares one table, and EF fills its <c>Discriminator</c>
    /// column from the entity type.
    /// </summary>
    private void CommitAccessPolicies(List<BaseAccessPolicy> accessPolicies)
    {
        if (accessPolicies.Count is 0)
        {
            return;
        }

        db.AccessPolicies.AddRange(accessPolicies.Select(MapAccessPolicy));

        db.SaveChanges();
        accessPolicies.Clear();
    }

    private EfAccessPolicy MapAccessPolicy(BaseAccessPolicy accessPolicy) => accessPolicy switch
    {
        UserProjectAccessPolicy => mapper.Map<EfUserProjectAccessPolicy>(accessPolicy),
        UserServiceAccountAccessPolicy => mapper.Map<EfUserServiceAccountAccessPolicy>(accessPolicy),
        GroupProjectAccessPolicy => mapper.Map<EfGroupProjectAccessPolicy>(accessPolicy),
        GroupServiceAccountAccessPolicy => mapper.Map<EfGroupServiceAccountAccessPolicy>(accessPolicy),
        ServiceAccountProjectAccessPolicy => mapper.Map<EfServiceAccountProjectAccessPolicy>(accessPolicy),
        _ => throw new InvalidOperationException($"Unsupported access policy type '{accessPolicy.GetType().Name}'.")
    };

    /// <summary>
    /// Bulk-inserts users via a <see cref="UserBulkRow"/> projection, which bypasses the EF
    /// <c>DataProtectionConverter</c> on <c>Key</c> and <c>MasterPassword</c>.
    /// The server reads unprefixed values as-is.
    /// </summary>
    private void BulkInsertUnprotectedUsers(List<Core.Entities.User> users)
    {
        if (users.Count is 0)
        {
            return;
        }

        db.BulkCopy(WithoutTimeout(GetTableName<EfUser>()), users.Select(UserBulkRow.From));
        users.Clear();
    }

    /// <summary>
    /// Bulk-inserts ciphers via a <see cref="CipherBulkRow"/> projection so the
    /// <c>Reprompt</c> column survives BulkCopy. LinqToDB's bulk path drops <c>CipherRepromptType?</c>
    /// on the EF model; projecting to <c>byte?</c> avoids the value-converter pipeline.
    /// Keep <see cref="CipherBulkRow"/> in sync with the <c>dbo.Cipher</c> schema.
    /// </summary>
    private void BulkInsertCiphers(List<Core.Vault.Entities.Cipher> ciphers)
    {
        if (ciphers.Count is 0)
        {
            return;
        }

        var tableName = GetTableName<EfCipher>();
        var rows = ciphers.Select(c => new CipherBulkRow
        {
            Id = c.Id,
            UserId = c.UserId,
            OrganizationId = c.OrganizationId,
            Type = (short)c.Type,
            Data = c.Data,
            Favorites = c.Favorites,
            Folders = c.Folders,
            Attachments = c.Attachments,
            CreationDate = c.CreationDate,
            RevisionDate = c.RevisionDate,
            DeletedDate = c.DeletedDate,
            Archives = c.Archives,
            Reprompt = c.Reprompt.HasValue ? (byte)c.Reprompt.Value : null,
            Key = c.Key,
        });

        db.BulkCopy(WithoutTimeout(tableName), rows);
        ciphers.Clear();
    }

    /// <summary>
    /// Seeder-internal projection of <c>dbo.Cipher</c> with primitive column types.
    /// Property names match DB column names exactly so LinqToDB maps them by convention.
    /// On SQLite, LinqToDB writes a <see cref="Guid"/> as a blob by default and EF writes it as text, so the IDs are
    /// mapped to text there. Otherwise no foreign key matches.
    /// </summary>
    private sealed class CipherBulkRow
    {
        [Column(DataType = DataType.Text, Configuration = ProviderName.SQLite)]
        public Guid Id { get; init; }

        [Column(DataType = DataType.Text, Configuration = ProviderName.SQLite)]
        public Guid? UserId { get; init; }

        [Column(DataType = DataType.Text, Configuration = ProviderName.SQLite)]
        public Guid? OrganizationId { get; init; }

        public short Type { get; init; }

        public string? Data { get; init; }

        public string? Favorites { get; init; }

        public string? Folders { get; init; }

        public string? Attachments { get; init; }

        public DateTime CreationDate { get; init; }

        public DateTime RevisionDate { get; init; }

        public DateTime? DeletedDate { get; init; }

        public string? Archives { get; init; }

        public byte? Reprompt { get; init; }

        public string? Key { get; init; }
    }
}

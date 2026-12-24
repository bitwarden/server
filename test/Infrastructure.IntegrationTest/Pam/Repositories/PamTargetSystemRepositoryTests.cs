using Bit.Core.Enums;
using Bit.Core.Repositories;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.SecretsManager.Repositories;
using Bit.Core.Utilities;
using Bit.Core.Vault.Entities;
using Bit.Core.Vault.Enums;
using Bit.Core.Vault.Repositories;
using Bit.Infrastructure.EntityFramework.Repositories;
using Bit.Infrastructure.IntegrationTest.AdminConsole;
using Bit.Infrastructure.IntegrationTest.Comparers;
using Bit.Pam.Entities;
using Bit.Pam.Enums;
using Bit.Pam.Repositories;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using EfRotationConfig = Bit.Infrastructure.EntityFramework.Pam.Models.PamRotationConfig;

namespace Bit.Infrastructure.IntegrationTest.Pam.Repositories;

public class PamTargetSystemRepositoryTests
{
    [DatabaseTheory, DatabaseData]
    public async Task CreateAsync_ThenRead_RoundTripsFields(
        IOrganizationRepository organizationRepository,
        IPamTargetSystemRepository pamTargetSystemRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;

        var target = await pamTargetSystemRepository.CreateAsync(new PamTargetSystem
        {
            OrganizationId = organization.Id,
            Name = "prod-mssql",
            Method = PamTargetSystemMethod.Automatic,
            SealedData = "sealed-envelope",
            WrappedKey = "2.iv|ct|mac",
            Status = PamTargetSystemStatus.Active,
            CreationDate = now,
            RevisionDate = now,
        });

        var persisted = await pamTargetSystemRepository.GetByIdAsync(target.Id);

        Assert.NotNull(persisted);
        Assert.Equal(organization.Id, persisted!.OrganizationId);
        Assert.Equal("prod-mssql", persisted.Name);
        Assert.Equal(PamTargetSystemMethod.Automatic, persisted.Method);
        Assert.Equal("sealed-envelope", persisted.SealedData);
        Assert.Equal("2.iv|ct|mac", persisted.WrappedKey);
        Assert.Equal(PamTargetSystemStatus.Active, persisted.Status);
    }

    // A target registered but not yet sealed, so the replace has to keep SealedData null.
    [DatabaseTheory, DatabaseData]
    public async Task ReplaceAsync_UpdatesFields(
        IOrganizationRepository organizationRepository,
        IPamTargetSystemRepository pamTargetSystemRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;

        var target = await pamTargetSystemRepository.CreateAsync(new PamTargetSystem
        {
            OrganizationId = organization.Id,
            Name = "manual-vault",
            Method = PamTargetSystemMethod.Manual,
            Status = PamTargetSystemStatus.PendingSeal,
            CreationDate = now,
            RevisionDate = now,
        });
        Assert.Null(target.SealedData);
        Assert.Null(target.WrappedKey);

        target.Name = "manual-vault-renamed";
        target.Status = PamTargetSystemStatus.Disabled;
        target.RevisionDate = now.AddMinutes(5);
        await pamTargetSystemRepository.ReplaceAsync(target);

        var persisted = await pamTargetSystemRepository.GetByIdAsync(target.Id);
        Assert.NotNull(persisted);
        Assert.Equal("manual-vault-renamed", persisted!.Name);
        Assert.Equal(PamTargetSystemStatus.Disabled, persisted.Status);
        Assert.Equal(now.AddMinutes(5), persisted.RevisionDate, LaxDateTimeComparer.Default);
        Assert.Null(persisted.SealedData);
        Assert.Null(persisted.WrappedKey);
    }

    [DatabaseTheory, DatabaseData]
    public async Task GetManyByOrganizationIdAsync_ScopesToOrganization(
        IOrganizationRepository organizationRepository,
        IPamTargetSystemRepository pamTargetSystemRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var otherOrganization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;

        var mine = await pamTargetSystemRepository.CreateAsync(BuildTarget(organization.Id, "mine", now));
        await pamTargetSystemRepository.CreateAsync(BuildTarget(otherOrganization.Id, "not-mine", now));

        var results = await pamTargetSystemRepository.GetManyByOrganizationIdAsync(organization.Id);

        var row = Assert.Single(results);
        Assert.Equal(mine.Id, row.Id);
    }

    [DatabaseTheory, DatabaseData]
    public async Task DeleteWithAssignmentsAsync_CascadesAssignments_ButRefusesWhileAConfigNamesTheTarget(
        IOrganizationRepository organizationRepository,
        IPamTargetSystemRepository pamTargetSystemRepository,
        IApiKeyRepository apiKeyRepository,
        IPamAccessConnectorRepository pamAccessConnectorRepository,
        ICipherRepository cipherRepository,
        IPamRotationConfigRepository pamRotationConfigRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var target = await pamTargetSystemRepository.CreateAsync(BuildTarget(organization.Id, "prod-entra", now));
        var accessConnector = await CreateEnrolledAccessConnectorAsync(
            apiKeyRepository, pamAccessConnectorRepository, organization.Id);
        await pamAccessConnectorRepository.CreateAssignmentAsync(new PamAccessConnectorTargetAssignment
        {
            Id = CombGuid.Generate(),
            AccessConnectorId = accessConnector.Id,
            TargetSystemId = target.Id,
            OrganizationId = organization.Id,
            CreationDate = now,
        });
        var cipher = await cipherRepository.CreateAsync(new Cipher
        {
            OrganizationId = organization.Id,
            Type = CipherType.Login,
            Data = "{\"originalSecret\":true}",
        });
        var config = await pamRotationConfigRepository.CreateAsync(new PamRotationConfig
        {
            OrganizationId = organization.Id,
            CipherId = cipher.Id,
            TargetSystemId = target.Id,
            SealedData = "sealed-blob",
            WrappedKey = "wrapped-key",
            RotateOnAccessEnd = false,
            Enabled = true,
            CreationDate = now,
            RevisionDate = now,
        });

        Assert.False(await pamTargetSystemRepository.DeleteWithAssignmentsAsync(target.Id));
        Assert.NotNull(await pamTargetSystemRepository.GetByIdAsync(target.Id));
        Assert.True(await pamAccessConnectorRepository.AssignmentExistsAsync(accessConnector.Id, target.Id));

        Assert.True(await pamRotationConfigRepository.DeleteWithJobsAsync(config.Id));

        // The assignment is deleted with the target instead of blocking on its NO ACTION FK.
        Assert.True(await pamTargetSystemRepository.DeleteWithAssignmentsAsync(target.Id));

        Assert.Null(await pamTargetSystemRepository.GetByIdAsync(target.Id));
        Assert.False(await pamAccessConnectorRepository.AssignmentExistsAsync(accessConnector.Id, target.Id));
        Assert.NotNull(await pamAccessConnectorRepository.GetByIdAsync(accessConnector.Id));
    }

    [DatabaseTheory, DatabaseData]
    public async Task DeleteWithAssignmentsAsync_WhileAConfigForTheTargetIsUncommitted_WaitsThenRefuses(
        Database database,
        IServiceProvider services,
        IOrganizationRepository organizationRepository,
        IPamTargetSystemRepository pamTargetSystemRepository,
        ICipherRepository cipherRepository)
    {
        Assert.SkipWhen(database.Type == SupportedDatabaseProviders.Sqlite,
            "SQLite admits one writer at a time, so the config insert cannot be open during the delete.");
        Assert.SkipWhen(database.Type == SupportedDatabaseProviders.SqlServer && !database.UseEf,
            "The test adds the config through EF.");

        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var target = await pamTargetSystemRepository.CreateAsync(BuildTarget(organization.Id, "racing", now));
        var cipher = await cipherRepository.CreateAsync(new Cipher
        {
            OrganizationId = organization.Id,
            Type = CipherType.Login,
            Data = "{\"originalSecret\":true}",
        });

        // The delete does not see the uncommitted config in its check. The FK makes the target delete wait for the
        // config insert, and then refuse the delete.
        using var scope = services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DatabaseContext>();
        await using var holder = await dbContext.Database.BeginTransactionAsync();
        dbContext.PamRotationConfigs.Add(new EfRotationConfig
        {
            Id = CombGuid.Generate(),
            OrganizationId = organization.Id,
            CipherId = cipher.Id,
            TargetSystemId = target.Id,
            SealedData = "sealed-blob",
            CreationDate = now,
            RevisionDate = now,
        });
        await dbContext.SaveChangesAsync();

        var delete = Task.Run(() => pamTargetSystemRepository.DeleteWithAssignmentsAsync(target.Id));
        Assert.True(delete != await Task.WhenAny(delete, Task.Delay(TimeSpan.FromSeconds(2))),
            "The delete finished while the config insert for the target was open.");

        await holder.CommitAsync();

        Assert.False(await delete.WaitAsync(TimeSpan.FromSeconds(15)));
        Assert.NotNull(await pamTargetSystemRepository.GetByIdAsync(target.Id));
    }

    [DatabaseTheory, DatabaseData]
    public async Task DeleteWithAssignmentsAsync_NoAssignments_DeletesTheTarget(
        IOrganizationRepository organizationRepository,
        IPamTargetSystemRepository pamTargetSystemRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var target = await pamTargetSystemRepository.CreateAsync(
            BuildTarget(organization.Id, "unassigned", DateTime.UtcNow));

        Assert.True(await pamTargetSystemRepository.DeleteWithAssignmentsAsync(target.Id));

        Assert.Null(await pamTargetSystemRepository.GetByIdAsync(target.Id));
    }

    private static async Task<PamAccessConnector> CreateEnrolledAccessConnectorAsync(
        IApiKeyRepository apiKeyRepository, IPamAccessConnectorRepository pamAccessConnectorRepository,
        Guid organizationId)
    {
        var apiKey = await apiKeyRepository.CreateAsync(new ApiKey
        {
            ServiceAccountId = null,
            Name = $"access-connector-{Guid.NewGuid()}",
            Scope = """["api.pam.rotation"]""",
            EncryptedPayload = "encrypted-payload",
            Key = "encrypted-key",
        });
        return await pamAccessConnectorRepository.CreateAsync(new PamAccessConnector
        {
            OrganizationId = organizationId,
            Name = $"access-connector-{Guid.NewGuid()}",
            ApiKeyId = apiKey.Id,
            Status = PamAccessConnectorStatus.Enabled,
        });
    }

    private static PamTargetSystem BuildTarget(Guid organizationId, string name, DateTime now) => new()
    {
        OrganizationId = organizationId,
        Name = name,
        Method = PamTargetSystemMethod.Automatic,
        Status = PamTargetSystemStatus.Active,
        CreationDate = now,
        RevisionDate = now,
    };
}

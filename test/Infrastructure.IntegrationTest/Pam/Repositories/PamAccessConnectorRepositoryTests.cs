using Bit.Core.Repositories;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.SecretsManager.Repositories;
using Bit.Core.Utilities;
using Bit.Infrastructure.IntegrationTest.AdminConsole;
using Bit.Infrastructure.IntegrationTest.Comparers;
using Bit.Pam.Entities;
using Bit.Pam.Enums;
using Bit.Pam.Repositories;
using Xunit;

namespace Bit.Infrastructure.IntegrationTest.Pam.Repositories;

[Collection(PamRepositoryTestCollection.Name)]
public class PamAccessConnectorRepositoryTests
{
    [DatabaseTheory, DatabaseData]
    public async Task CreateAsync_ThenRead_RoundTripsFields(
        IApiKeyRepository apiKeyRepository,
        IOrganizationRepository organizationRepository,
        IPamAccessConnectorRepository pamAccessConnectorRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var apiKey = await apiKeyRepository.CreateAsync(BuildAccessConnectorApiKey());

        var accessConnector = await pamAccessConnectorRepository.CreateAsync(new PamAccessConnector
        {
            OrganizationId = organization.Id,
            Name = "prod-access-connector",
            ApiKeyId = apiKey.Id,
            Status = PamAccessConnectorStatus.Enabled,
        });

        var persisted = await pamAccessConnectorRepository.GetByIdAsync(accessConnector.Id);

        Assert.NotNull(persisted);
        Assert.Equal(organization.Id, persisted!.OrganizationId);
        Assert.Equal("prod-access-connector", persisted.Name);
        Assert.Equal(apiKey.Id, persisted.ApiKeyId);
        Assert.Equal(PamAccessConnectorStatus.Enabled, persisted.Status);
        Assert.Null(persisted.LastHeartbeatDate);
    }

    // Backs token issuance in PamAccessConnectorClientProvider.
    [DatabaseTheory, DatabaseData]
    public async Task GetDetailsByApiKeyIdAsync_ReturnsAccessConnectorWithOrganizationLicensingFlags(
        IApiKeyRepository apiKeyRepository,
        IOrganizationRepository organizationRepository,
        IPamAccessConnectorRepository pamAccessConnectorRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        Assert.True(organization.Enabled);
        Assert.True(organization.UsePam);
        var apiKey = await apiKeyRepository.CreateAsync(BuildAccessConnectorApiKey());
        var accessConnector = await pamAccessConnectorRepository.CreateAsync(new PamAccessConnector
        {
            OrganizationId = organization.Id,
            Name = "prod-access-connector",
            ApiKeyId = apiKey.Id,
            Status = PamAccessConnectorStatus.Enabled,
        });

        var details = await pamAccessConnectorRepository.GetDetailsByApiKeyIdAsync(apiKey.Id);

        Assert.NotNull(details);
        Assert.Equal(accessConnector.Id, details!.Id);
        Assert.Equal(PamAccessConnectorStatus.Enabled, details.Status);
        Assert.True(details.OrganizationEnabled);
        Assert.True(details.OrganizationUsePam);

        // Flip UsePam only, so OrganizationEnabled staying true proves the two columns map independently.
        organization.UsePam = false;
        await organizationRepository.ReplaceAsync(organization);

        var afterLicenseLapse = await pamAccessConnectorRepository.GetDetailsByApiKeyIdAsync(apiKey.Id);
        Assert.NotNull(afterLicenseLapse);
        Assert.True(afterLicenseLapse!.OrganizationEnabled);
        Assert.False(afterLicenseLapse.OrganizationUsePam);
    }

    [DatabaseTheory, DatabaseData]
    public async Task GetDetailsByApiKeyIdAsync_UnknownApiKeyId_ReturnsNull(
        IPamAccessConnectorRepository pamAccessConnectorRepository)
    {
        Assert.Null(await pamAccessConnectorRepository.GetDetailsByApiKeyIdAsync(Guid.NewGuid()));
    }

    [DatabaseTheory, DatabaseData]
    public async Task UpdateHeartbeatAsync_ConditionalBump(
        IApiKeyRepository apiKeyRepository,
        IOrganizationRepository organizationRepository,
        IPamAccessConnectorRepository pamAccessConnectorRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var apiKey = await apiKeyRepository.CreateAsync(BuildAccessConnectorApiKey());
        var accessConnector = await pamAccessConnectorRepository.CreateAsync(new PamAccessConnector
        {
            OrganizationId = organization.Id,
            Name = "prod-access-connector",
            ApiKeyId = apiKey.Id,
            Status = PamAccessConnectorStatus.Enabled,
        });
        var minInterval = TimeSpan.FromSeconds(15);
        var firstHeartbeat = DateTime.UtcNow;

        // A null LastHeartbeatDate always bumps.
        await pamAccessConnectorRepository.UpdateHeartbeatAsync(accessConnector.Id, firstHeartbeat, minInterval);
        var afterFirst = await pamAccessConnectorRepository.GetByIdAsync(accessConnector.Id);
        Assert.NotNull(afterFirst!.LastHeartbeatDate);
        var recordedFirst = afterFirst.LastHeartbeatDate!.Value;

        await pamAccessConnectorRepository.UpdateHeartbeatAsync(
            accessConnector.Id, firstHeartbeat.AddSeconds(5), minInterval);
        var afterSecond = await pamAccessConnectorRepository.GetByIdAsync(accessConnector.Id);
        Assert.Equal(recordedFirst, afterSecond!.LastHeartbeatDate);

        // MinInterval is measured from the last recorded bump, not the ignored poll.
        var thirdHeartbeat = firstHeartbeat.AddSeconds(20);
        await pamAccessConnectorRepository.UpdateHeartbeatAsync(accessConnector.Id, thirdHeartbeat, minInterval);
        var afterThird = await pamAccessConnectorRepository.GetByIdAsync(accessConnector.Id);
        Assert.Equal(thirdHeartbeat, afterThird!.LastHeartbeatDate.Value, LaxDateTimeComparer.Default);
        Assert.NotEqual(recordedFirst, afterThird.LastHeartbeatDate);
    }

    [DatabaseTheory, DatabaseData]
    public async Task Assignment_CreateExistsDeleteReadByOrganization_RoundTrips(
        IApiKeyRepository apiKeyRepository,
        IOrganizationRepository organizationRepository,
        IPamTargetSystemRepository pamTargetSystemRepository,
        IPamAccessConnectorRepository pamAccessConnectorRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var target = await pamTargetSystemRepository.CreateAsync(new PamTargetSystem
        {
            OrganizationId = organization.Id,
            Name = "target",
            Method = PamTargetSystemMethod.Automatic,
            Status = PamTargetSystemStatus.Active,
            CreationDate = now,
            RevisionDate = now,
        });
        var apiKey = await apiKeyRepository.CreateAsync(BuildAccessConnectorApiKey());
        var accessConnector = await pamAccessConnectorRepository.CreateAsync(new PamAccessConnector
        {
            OrganizationId = organization.Id,
            Name = "access-connector",
            ApiKeyId = apiKey.Id,
            Status = PamAccessConnectorStatus.Enabled,
        });

        Assert.False(await pamAccessConnectorRepository.AssignmentExistsAsync(accessConnector.Id, target.Id));
        Assert.Empty(await pamAccessConnectorRepository.GetAssignmentsByOrganizationIdAsync(organization.Id));

        var assignment = new PamAccessConnectorTargetAssignment
        {
            Id = CombGuid.Generate(),
            AccessConnectorId = accessConnector.Id,
            TargetSystemId = target.Id,
            OrganizationId = organization.Id,
            CreationDate = now,
        };
        await pamAccessConnectorRepository.CreateAssignmentAsync(assignment);

        Assert.True(await pamAccessConnectorRepository.AssignmentExistsAsync(accessConnector.Id, target.Id));
        var assignments = await pamAccessConnectorRepository.GetAssignmentsByOrganizationIdAsync(organization.Id);
        var persisted = Assert.Single(assignments);
        Assert.Equal(assignment.Id, persisted.Id);
        Assert.Equal(accessConnector.Id, persisted.AccessConnectorId);
        Assert.Equal(target.Id, persisted.TargetSystemId);

        await pamAccessConnectorRepository.DeleteAssignmentAsync(accessConnector.Id, target.Id);

        Assert.False(await pamAccessConnectorRepository.AssignmentExistsAsync(accessConnector.Id, target.Id));
        Assert.Empty(await pamAccessConnectorRepository.GetAssignmentsByOrganizationIdAsync(organization.Id));
    }

    // Mirrors PamAccessConnector_Update, which declares only Name, Status and RevisionDate.
    [DatabaseTheory, DatabaseData]
    public async Task ReplaceAsync_OnlyPersistsNameStatusRevisionDate(
        IApiKeyRepository apiKeyRepository,
        IOrganizationRepository organizationRepository,
        IPamAccessConnectorRepository pamAccessConnectorRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var apiKey = await apiKeyRepository.CreateAsync(BuildAccessConnectorApiKey());
        var accessConnector = await pamAccessConnectorRepository.CreateAsync(new PamAccessConnector
        {
            OrganizationId = organization.Id,
            Name = "access-connector",
            ApiKeyId = apiKey.Id,
            Status = PamAccessConnectorStatus.Enabled,
        });
        var originalOrganizationId = accessConnector.OrganizationId;
        var originalApiKeyId = accessConnector.ApiKeyId;
        var newRevisionDate = DateTime.UtcNow.AddMinutes(10);

        accessConnector.Name = "renamed-access-connector";
        accessConnector.Status = PamAccessConnectorStatus.Disabled;
        accessConnector.RevisionDate = newRevisionDate;
        accessConnector.OrganizationId = Guid.NewGuid();
        accessConnector.ApiKeyId = Guid.NewGuid();
        await pamAccessConnectorRepository.ReplaceAsync(accessConnector);

        var persisted = await pamAccessConnectorRepository.GetByIdAsync(accessConnector.Id);
        Assert.NotNull(persisted);
        Assert.Equal("renamed-access-connector", persisted!.Name);
        Assert.Equal(PamAccessConnectorStatus.Disabled, persisted.Status);
        Assert.Equal(newRevisionDate, persisted.RevisionDate, LaxDateTimeComparer.Default);
        Assert.Equal(originalOrganizationId, persisted.OrganizationId);
        Assert.Equal(originalApiKeyId, persisted.ApiKeyId);
    }

    [DatabaseTheory, DatabaseData]
    public async Task DeleteAsync_RemovesTheAccessConnectorWithItsCredentialAndAssignments(
        IApiKeyRepository apiKeyRepository,
        IOrganizationRepository organizationRepository,
        IPamTargetSystemRepository pamTargetSystemRepository,
        IPamAccessConnectorRepository pamAccessConnectorRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var target = await pamTargetSystemRepository.CreateAsync(new PamTargetSystem
        {
            OrganizationId = organization.Id,
            Name = $"target-{Guid.NewGuid()}",
            Method = PamTargetSystemMethod.Automatic,
            Status = PamTargetSystemStatus.Active,
            CreationDate = now,
            RevisionDate = now,
        });
        var apiKey = await apiKeyRepository.CreateAsync(BuildAccessConnectorApiKey());
        var accessConnector = await pamAccessConnectorRepository.CreateAsync(new PamAccessConnector
        {
            OrganizationId = organization.Id,
            Name = "doomed-access-connector",
            ApiKeyId = apiKey.Id,
            Status = PamAccessConnectorStatus.Enabled,
        });
        // The assignment FK is ON DELETE NO ACTION, so the delete has to clear assignments first.
        await pamAccessConnectorRepository.CreateAssignmentAsync(new PamAccessConnectorTargetAssignment
        {
            Id = CombGuid.Generate(),
            AccessConnectorId = accessConnector.Id,
            TargetSystemId = target.Id,
            OrganizationId = organization.Id,
            CreationDate = now,
        });

        var survivingKey = await apiKeyRepository.CreateAsync(BuildAccessConnectorApiKey("survivor"));
        var survivor = await pamAccessConnectorRepository.CreateAsync(new PamAccessConnector
        {
            OrganizationId = organization.Id,
            Name = "surviving-access-connector",
            ApiKeyId = survivingKey.Id,
            Status = PamAccessConnectorStatus.Enabled,
        });

        // The delete reads ApiKeyId from the stored row, so this value must be ignored.
        accessConnector.ApiKeyId = survivingKey.Id;
        await pamAccessConnectorRepository.DeleteAsync(accessConnector);

        Assert.Null(await pamAccessConnectorRepository.GetByIdAsync(accessConnector.Id));
        Assert.Null(await apiKeyRepository.GetByIdAsync(apiKey.Id));
        Assert.Empty(await pamAccessConnectorRepository.GetAssignmentsByOrganizationIdAsync(organization.Id));

        Assert.NotNull(await pamAccessConnectorRepository.GetByIdAsync(survivor.Id));
        Assert.NotNull(await apiKeyRepository.GetByIdAsync(survivingKey.Id));
    }

    [DatabaseTheory, DatabaseData]
    public async Task OrganizationDeleteAsync_WithAccessConnector_DeletesItsCredential(
        IApiKeyRepository apiKeyRepository,
        IOrganizationRepository organizationRepository,
        IPamTargetSystemRepository pamTargetSystemRepository,
        IPamAccessConnectorRepository pamAccessConnectorRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var target = await pamTargetSystemRepository.CreateAsync(new PamTargetSystem
        {
            OrganizationId = organization.Id,
            Name = $"target-{Guid.NewGuid()}",
            Method = PamTargetSystemMethod.Automatic,
            Status = PamTargetSystemStatus.Active,
            CreationDate = now,
            RevisionDate = now,
        });
        var apiKey = await apiKeyRepository.CreateAsync(BuildAccessConnectorApiKey());
        var accessConnector = await pamAccessConnectorRepository.CreateAsync(new PamAccessConnector
        {
            OrganizationId = organization.Id,
            Name = "doomed-access-connector",
            ApiKeyId = apiKey.Id,
            Status = PamAccessConnectorStatus.Enabled,
        });
        await pamAccessConnectorRepository.CreateAssignmentAsync(new PamAccessConnectorTargetAssignment
        {
            Id = CombGuid.Generate(),
            AccessConnectorId = accessConnector.Id,
            TargetSystemId = target.Id,
            OrganizationId = organization.Id,
            CreationDate = now,
        });

        var otherOrganization = await organizationRepository.CreateTestOrganizationAsync();
        var otherApiKey = await apiKeyRepository.CreateAsync(BuildAccessConnectorApiKey("other"));
        var otherAccessConnector = await pamAccessConnectorRepository.CreateAsync(new PamAccessConnector
        {
            OrganizationId = otherOrganization.Id,
            Name = "other-access-connector",
            ApiKeyId = otherApiKey.Id,
            Status = PamAccessConnectorStatus.Enabled,
        });

        await organizationRepository.DeleteAsync(organization);

        Assert.Null(await organizationRepository.GetByIdAsync(organization.Id));
        Assert.Null(await pamAccessConnectorRepository.GetByIdAsync(accessConnector.Id));
        Assert.Null(await apiKeyRepository.GetByIdAsync(apiKey.Id));

        Assert.NotNull(await pamAccessConnectorRepository.GetByIdAsync(otherAccessConnector.Id));
        Assert.NotNull(await apiKeyRepository.GetByIdAsync(otherApiKey.Id));
    }

    private static ApiKey BuildAccessConnectorApiKey(string identifier = "accessConnector") => new()
    {
        ServiceAccountId = null,
        Name = $"{identifier}-{Guid.NewGuid()}",
        Scope = """["api.pam.rotation"]""",
        EncryptedPayload = "encrypted-payload",
        Key = "encrypted-key",
    };
}

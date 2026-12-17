using Bit.Core.Repositories;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.SecretsManager.Repositories;
using Bit.Core.Utilities;
using Bit.Core.Vault.Entities;
using Bit.Core.Vault.Enums;
using Bit.Core.Vault.Repositories;
using Bit.Infrastructure.IntegrationTest.AdminConsole;
using Bit.Infrastructure.IntegrationTest.Comparers;
using Bit.Pam.Entities;
using Bit.Pam.Enums;
using Bit.Pam.Repositories;
using Xunit;

namespace Bit.Infrastructure.IntegrationTest.Pam.Repositories;

[Collection(PamRepositoryTestCollection.Name)]
public class PamRotationConfigRepositoryTests
{
    [DatabaseTheory, DatabaseData]
    public async Task CreateAsync_ThenRead_RoundTripsFields(
        IOrganizationRepository organizationRepository,
        IPamTargetSystemRepository pamTargetSystemRepository,
        ICipherRepository cipherRepository,
        IPamRotationConfigRepository pamRotationConfigRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var target = await CreateAutomaticTargetAsync(pamTargetSystemRepository, organization.Id, now);
        var cipher = await CreateCipherAsync(cipherRepository, organization.Id);

        var config = await pamRotationConfigRepository.CreateAsync(new PamRotationConfig
        {
            OrganizationId = organization.Id,
            CipherId = cipher.Id,
            TargetSystemId = target.Id,
            SealedData = "sealed-rotation-config-blob",
            WrappedKey = "2.iv|ct|mac",
            ScheduleCron = "0 0/15 * * * ?",
            RotateOnAccessEnd = true,
            NextRotationDate = now.AddMinutes(15),
            Enabled = true,
            CreationDate = now,
            RevisionDate = now,
        });

        var persisted = await pamRotationConfigRepository.GetByIdAsync(config.Id);
        Assert.NotNull(persisted);
        Assert.Equal(organization.Id, persisted!.OrganizationId);
        Assert.Equal(cipher.Id, persisted.CipherId);
        Assert.Equal(target.Id, persisted.TargetSystemId);
        Assert.Equal("sealed-rotation-config-blob", persisted.SealedData);
        Assert.Equal("2.iv|ct|mac", persisted.WrappedKey);
        Assert.Equal("0 0/15 * * * ?", persisted.ScheduleCron);
        Assert.True(persisted.RotateOnAccessEnd);
        Assert.Equal(now.AddMinutes(15), persisted.NextRotationDate.Value, LaxDateTimeComparer.Default);
        Assert.True(persisted.Enabled);
        Assert.Null(persisted.LastRotationDate);

        var byCipher = await pamRotationConfigRepository.GetByCipherIdAsync(cipher.Id);
        Assert.NotNull(byCipher);
        Assert.Equal(config.Id, byCipher!.Id);
    }

    [DatabaseTheory, DatabaseData]
    public async Task GetByCipherIdAsync_NoConfig_ReturnsNull(IPamRotationConfigRepository pamRotationConfigRepository)
    {
        Assert.Null(await pamRotationConfigRepository.GetByCipherIdAsync(Guid.NewGuid()));
    }

    // The repository lets the unique index violation throw, so callers check GetByCipherIdAsync first.
    [DatabaseTheory, DatabaseData]
    public async Task CreateAsync_SecondConfigForSameCipher_Throws(
        IOrganizationRepository organizationRepository,
        IPamTargetSystemRepository pamTargetSystemRepository,
        ICipherRepository cipherRepository,
        IPamRotationConfigRepository pamRotationConfigRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var target = await CreateAutomaticTargetAsync(pamTargetSystemRepository, organization.Id, now);
        var cipher = await CreateCipherAsync(cipherRepository, organization.Id);

        await pamRotationConfigRepository.CreateAsync(BuildConfig(organization.Id, cipher.Id, target.Id, now));

        // Exception type is provider-specific; assert the invariant instead.
        await Assert.ThrowsAnyAsync<Exception>(() =>
            pamRotationConfigRepository.CreateAsync(BuildConfig(organization.Id, cipher.Id, target.Id, now)));
        Assert.NotNull(await pamRotationConfigRepository.GetByCipherIdAsync(cipher.Id));
    }

    [DatabaseTheory, DatabaseData]
    public async Task DeleteAsync_AnyConfig_ThrowsNotSupported(
        IOrganizationRepository organizationRepository,
        IPamTargetSystemRepository pamTargetSystemRepository,
        ICipherRepository cipherRepository,
        IPamRotationConfigRepository pamRotationConfigRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var target = await CreateAutomaticTargetAsync(pamTargetSystemRepository, organization.Id, now);
        var cipher = await CreateCipherAsync(cipherRepository, organization.Id);
        var config = await pamRotationConfigRepository.CreateAsync(BuildConfig(organization.Id, cipher.Id, target.Id, now));

        await Assert.ThrowsAsync<NotSupportedException>(() => pamRotationConfigRepository.DeleteAsync(config));
        Assert.NotNull(await pamRotationConfigRepository.GetByIdAsync(config.Id));
    }

    [DatabaseTheory, DatabaseData]
    public async Task GetManyDueAsync_ReturnsOnlyEnabledAutomaticActiveDueConfigs(
        IOrganizationRepository organizationRepository,
        IPamTargetSystemRepository pamTargetSystemRepository,
        ICipherRepository cipherRepository,
        IPamRotationConfigRepository pamRotationConfigRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var activeTarget = await CreateAutomaticTargetAsync(pamTargetSystemRepository, organization.Id, now);
        var disabledTarget = await CreateAutomaticTargetAsync(pamTargetSystemRepository, organization.Id, now,
            status: PamTargetSystemStatus.Disabled);
        var pendingSealTarget = await CreateAutomaticTargetAsync(pamTargetSystemRepository, organization.Id, now,
            status: PamTargetSystemStatus.PendingSeal);
        var manualTarget = await pamTargetSystemRepository.CreateAsync(new PamTargetSystem
        {
            OrganizationId = organization.Id,
            Name = "manual",
            Method = PamTargetSystemMethod.Manual,
            Status = PamTargetSystemStatus.Active,
            CreationDate = now,
            RevisionDate = now,
        });

        var due = await pamRotationConfigRepository.CreateAsync(
            BuildConfig(organization.Id, (await CreateCipherAsync(cipherRepository, organization.Id)).Id, activeTarget.Id, now,
                nextRotationDate: now.AddMinutes(-1)));
        await pamRotationConfigRepository.CreateAsync(
            BuildConfig(organization.Id, (await CreateCipherAsync(cipherRepository, organization.Id)).Id, activeTarget.Id, now,
                enabled: false, nextRotationDate: now.AddMinutes(-1)));
        await pamRotationConfigRepository.CreateAsync(
            BuildConfig(organization.Id, (await CreateCipherAsync(cipherRepository, organization.Id)).Id, disabledTarget.Id, now,
                nextRotationDate: now.AddMinutes(-1)));
        await pamRotationConfigRepository.CreateAsync(
            BuildConfig(organization.Id, (await CreateCipherAsync(cipherRepository, organization.Id)).Id, pendingSealTarget.Id, now,
                nextRotationDate: now.AddMinutes(-1)));
        await pamRotationConfigRepository.CreateAsync(
            BuildConfig(organization.Id, (await CreateCipherAsync(cipherRepository, organization.Id)).Id, manualTarget.Id, now,
                nextRotationDate: now.AddMinutes(-1)));
        await pamRotationConfigRepository.CreateAsync(
            BuildConfig(organization.Id, (await CreateCipherAsync(cipherRepository, organization.Id)).Id, activeTarget.Id, now,
                nextRotationDate: now.AddHours(1)));
        await pamRotationConfigRepository.CreateAsync(
            BuildConfig(organization.Id, (await CreateCipherAsync(cipherRepository, organization.Id)).Id, activeTarget.Id, now,
                nextRotationDate: null));

        // The sweep is global, so scope the assertion to this test's own rows.
        var dueConfigs = await pamRotationConfigRepository.GetManyDueAsync(now);

        var row = Assert.Single(dueConfigs, c => c.OrganizationId == organization.Id);
        Assert.Equal(due.Id, row.Id);
    }

    [DatabaseTheory, DatabaseData]
    public async Task AnyByTargetSystemAsync_ReflectsConfigsOnTarget(
        IOrganizationRepository organizationRepository,
        IPamTargetSystemRepository pamTargetSystemRepository,
        ICipherRepository cipherRepository,
        IPamRotationConfigRepository pamRotationConfigRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var target = await CreateAutomaticTargetAsync(pamTargetSystemRepository, organization.Id, now);
        var otherTarget = await CreateAutomaticTargetAsync(pamTargetSystemRepository, organization.Id, now);

        Assert.False(await pamRotationConfigRepository.AnyByTargetSystemAsync(target.Id));

        var cipher = await CreateCipherAsync(cipherRepository, organization.Id);
        await pamRotationConfigRepository.CreateAsync(BuildConfig(organization.Id, cipher.Id, target.Id, now));

        // Any config counts, whatever its sealed data.
        Assert.True(await pamRotationConfigRepository.AnyByTargetSystemAsync(target.Id));
        Assert.False(await pamRotationConfigRepository.AnyByTargetSystemAsync(otherTarget.Id));
    }

    [DatabaseTheory, DatabaseData]
    public async Task DeleteWithJobsAsync_CascadesJobsAndAttempts(
        IOrganizationRepository organizationRepository,
        IPamTargetSystemRepository pamTargetSystemRepository,
        IApiKeyRepository apiKeyRepository,
        IPamAccessConnectorRepository pamAccessConnectorRepository,
        ICipherRepository cipherRepository,
        IPamRotationConfigRepository pamRotationConfigRepository,
        IPamRotationJobRepository pamRotationJobRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var target = await CreateAutomaticTargetAsync(pamTargetSystemRepository, organization.Id, now);
        var accessConnector = await CreateEnrolledAccessConnectorAsync(
            apiKeyRepository, pamAccessConnectorRepository, organization.Id);
        await AssignAsync(pamAccessConnectorRepository, accessConnector.Id, target.Id, organization.Id, now);
        var cipher = await CreateCipherAsync(cipherRepository, organization.Id);
        var config = await pamRotationConfigRepository.CreateAsync(BuildConfig(organization.Id, cipher.Id, target.Id, now));
        var job = BuildPendingJob(config.Id, now);
        Assert.Equal(PamRotationJobCreateOutcome.Created, await pamRotationJobRepository.CreateGuardedAsync(job));
        var claim = await pamRotationJobRepository.ClaimAsync(
            job.Id, accessConnector.Id, now, TimeSpan.FromMinutes(15));
        Assert.Equal(PamRotationClaimOutcome.Claimed, claim.Outcome);

        // Delete is refused while an access connector holds the claim.
        Assert.False(await pamRotationConfigRepository.DeleteWithJobsAsync(config.Id));
        Assert.NotNull(await pamRotationConfigRepository.GetByIdAsync(config.Id));
        Assert.NotNull(await pamRotationJobRepository.GetByIdAsync(job.Id));

        // A terminal job status lets the config and its job/attempt history cascade away.
        var failure = await pamRotationJobRepository.MarkAttemptErroredAsync(claim.AttemptId!.Value, accessConnector.Id,
            "boom", PamRotationSyncState.TargetUnchanged, now, maxAttempts: 1, retryBaseDelay: TimeSpan.FromMinutes(1));
        Assert.Equal(PamRotationJobStatus.Failed, failure.JobStatus);

        Assert.True(await pamRotationConfigRepository.DeleteWithJobsAsync(config.Id));

        Assert.Null(await pamRotationConfigRepository.GetByIdAsync(config.Id));
        Assert.Null(await pamRotationJobRepository.GetByIdAsync(job.Id));
        Assert.Null(await pamRotationJobRepository.GetAttemptByIdAsync(claim.AttemptId!.Value));
    }

    [DatabaseTheory, DatabaseData]
    public async Task OrganizationDeleteAsync_WithClaimedJob_CascadesConfigJobAndAttempt(
        IOrganizationRepository organizationRepository,
        IPamTargetSystemRepository pamTargetSystemRepository,
        IApiKeyRepository apiKeyRepository,
        IPamAccessConnectorRepository pamAccessConnectorRepository,
        ICipherRepository cipherRepository,
        IPamRotationConfigRepository pamRotationConfigRepository,
        IPamRotationJobRepository pamRotationJobRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var target = await CreateAutomaticTargetAsync(pamTargetSystemRepository, organization.Id, now);
        var accessConnector = await CreateEnrolledAccessConnectorAsync(
            apiKeyRepository, pamAccessConnectorRepository, organization.Id);
        await AssignAsync(pamAccessConnectorRepository, accessConnector.Id, target.Id, organization.Id, now);
        var cipher = await CreateCipherAsync(cipherRepository, organization.Id);
        var config = await pamRotationConfigRepository.CreateAsync(BuildConfig(organization.Id, cipher.Id, target.Id, now));
        var job = BuildPendingJob(config.Id, now);
        Assert.Equal(PamRotationJobCreateOutcome.Created, await pamRotationJobRepository.CreateGuardedAsync(job));
        var claim = await pamRotationJobRepository.ClaimAsync(
            job.Id, accessConnector.Id, now, TimeSpan.FromMinutes(15));
        Assert.Equal(PamRotationClaimOutcome.Claimed, claim.Outcome);

        await organizationRepository.DeleteAsync(organization);

        Assert.Null(await organizationRepository.GetByIdAsync(organization.Id));
        Assert.Null(await pamRotationConfigRepository.GetByIdAsync(config.Id));
        Assert.Null(await pamRotationJobRepository.GetByIdAsync(job.Id));
        Assert.Null(await pamRotationJobRepository.GetAttemptByIdAsync(claim.AttemptId!.Value));
    }

    // HasActiveJob is computed, so it clears once the job resolves or the sweep records its timeout.
    [DatabaseTheory, DatabaseData]
    public async Task GetDetailsByIdAsync_ProjectsTargetFieldsAndHasActiveJob(
        IOrganizationRepository organizationRepository,
        IPamTargetSystemRepository pamTargetSystemRepository,
        IApiKeyRepository apiKeyRepository,
        IPamAccessConnectorRepository pamAccessConnectorRepository,
        ICipherRepository cipherRepository,
        IPamRotationConfigRepository pamRotationConfigRepository,
        IPamRotationJobRepository pamRotationJobRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var target = await CreateAutomaticTargetAsync(pamTargetSystemRepository, organization.Id, now);
        var accessConnector = await CreateEnrolledAccessConnectorAsync(
            apiKeyRepository, pamAccessConnectorRepository, organization.Id);
        await AssignAsync(pamAccessConnectorRepository, accessConnector.Id, target.Id, organization.Id, now);
        var cipher = await CreateCipherAsync(cipherRepository, organization.Id);
        var config = await pamRotationConfigRepository.CreateAsync(BuildConfig(organization.Id, cipher.Id, target.Id, now));

        var beforeJob = await pamRotationConfigRepository.GetDetailsByIdAsync(config.Id);
        Assert.NotNull(beforeJob);
        Assert.Equal(target.Name, beforeJob!.TargetSystemName);
        Assert.Equal(PamTargetSystemMethod.Automatic, beforeJob.TargetSystemMethod);
        Assert.False(beforeJob.HasActiveJob);

        var job = BuildPendingJob(config.Id, now);
        await pamRotationJobRepository.CreateGuardedAsync(job);
        var withActiveJob = await pamRotationConfigRepository.GetDetailsByIdAsync(config.Id);
        Assert.True(withActiveJob!.HasActiveJob);

        var claim = await pamRotationJobRepository.ClaimAsync(
            job.Id, accessConnector.Id, now, TimeSpan.FromMinutes(15));
        await pamRotationJobRepository.AcceptCipherWriteAsync(
            claim.AttemptId!.Value, accessConnector.Id, "{\"rotated\":true}", cipher.RevisionDate, now);
        await pamRotationJobRepository.MarkAttemptRotatedAsync(
            claim.AttemptId!.Value, accessConnector.Id, PamSessionTerminationOutcome.NotRequested, now);

        var afterSuccess = await pamRotationConfigRepository.GetDetailsByIdAsync(config.Id);
        Assert.NotNull(afterSuccess);
        Assert.False(afterSuccess!.HasActiveJob);
    }

    [DatabaseTheory, DatabaseData]
    public async Task GetDetailsByIdAsync_UnknownId_ReturnsNull(IPamRotationConfigRepository pamRotationConfigRepository)
    {
        Assert.Null(await pamRotationConfigRepository.GetDetailsByIdAsync(Guid.NewGuid()));
    }

    // LastJobFailed reads the newest job only, so a running job is not yet failed and a later success clears it.
    [DatabaseTheory, DatabaseData]
    public async Task GetDetailsByIdAsync_ProjectsLastJobFailed_WhenRetryBudgetExhausted(
        IOrganizationRepository organizationRepository,
        IPamTargetSystemRepository pamTargetSystemRepository,
        IApiKeyRepository apiKeyRepository,
        IPamAccessConnectorRepository pamAccessConnectorRepository,
        ICipherRepository cipherRepository,
        IPamRotationConfigRepository pamRotationConfigRepository,
        IPamRotationJobRepository pamRotationJobRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var target = await CreateAutomaticTargetAsync(pamTargetSystemRepository, organization.Id, now);
        var accessConnector = await CreateEnrolledAccessConnectorAsync(
            apiKeyRepository, pamAccessConnectorRepository, organization.Id);
        await AssignAsync(pamAccessConnectorRepository, accessConnector.Id, target.Id, organization.Id, now);
        var cipher = await CreateCipherAsync(cipherRepository, organization.Id);
        var config = await pamRotationConfigRepository.CreateAsync(BuildConfig(organization.Id, cipher.Id, target.Id, now));

        // No history at all reads as not failed, rather than as unknown.
        var beforeJob = await pamRotationConfigRepository.GetDetailsByIdAsync(config.Id);
        Assert.False(beforeJob!.LastJobFailed);

        var job = BuildPendingJob(config.Id, now);
        await pamRotationJobRepository.CreateGuardedAsync(job);

        // A job still running is active, and not yet a failure.
        var running = await pamRotationConfigRepository.GetDetailsByIdAsync(config.Id);
        Assert.True(running!.HasActiveJob);
        Assert.False(running.LastJobFailed);

        var claim = await pamRotationJobRepository.ClaimAsync(
            job.Id, accessConnector.Id, now, TimeSpan.FromMinutes(15));
        await pamRotationJobRepository.MarkAttemptErroredAsync(
            claim.AttemptId!.Value, accessConnector.Id, "target refused the credential",
            PamRotationSyncState.TargetUnchanged, now, maxAttempts: 1, TimeSpan.FromMinutes(1));

        var afterFailure = await pamRotationConfigRepository.GetDetailsByIdAsync(config.Id);
        Assert.False(afterFailure!.HasActiveJob);
        Assert.True(afterFailure.LastJobFailed);

        // A newer job that succeeds supersedes the failure, since only the newest job counts.
        var retry = BuildPendingJob(config.Id, now.AddMinutes(5));
        await pamRotationJobRepository.CreateGuardedAsync(retry);
        var retryClaim = await pamRotationJobRepository.ClaimAsync(
            retry.Id, accessConnector.Id, now.AddMinutes(5), TimeSpan.FromMinutes(15));
        await pamRotationJobRepository.AcceptCipherWriteAsync(
            retryClaim.AttemptId!.Value, accessConnector.Id, "{\"rotated\":true}", cipher.RevisionDate,
            now.AddMinutes(5));
        await pamRotationJobRepository.MarkAttemptRotatedAsync(
            retryClaim.AttemptId!.Value, accessConnector.Id, PamSessionTerminationOutcome.NotRequested,
            now.AddMinutes(5));

        var afterRetry = await pamRotationConfigRepository.GetDetailsByIdAsync(config.Id);
        Assert.False(afterRetry!.LastJobFailed);
    }

    // A timeout is derived, so it only counts as failed once the sweep has journalled it, the same moment
    // HasActiveJob releases the config.
    [DatabaseTheory, DatabaseData]
    public async Task GetDetailsByIdAsync_ProjectsLastJobFailed_OnceTimeoutIsSwept(
        IOrganizationRepository organizationRepository,
        IPamTargetSystemRepository pamTargetSystemRepository,
        ICipherRepository cipherRepository,
        IPamRotationConfigRepository pamRotationConfigRepository,
        IPamRotationJobRepository pamRotationJobRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var now = DateTime.UtcNow;
        var target = await CreateAutomaticTargetAsync(pamTargetSystemRepository, organization.Id, now);
        var cipher = await CreateCipherAsync(cipherRepository, organization.Id);
        var config = await pamRotationConfigRepository.CreateAsync(BuildConfig(organization.Id, cipher.Id, target.Id, now));

        var job = BuildPendingJob(config.Id, now);
        await pamRotationJobRepository.CreateGuardedAsync(job);

        // Past its expiry but unswept: still held active, so not yet reported as failed.
        var pastExpiry = job.ExpirationDate.AddMinutes(1);
        var beforeSweep = await pamRotationConfigRepository.GetDetailsByIdAsync(config.Id);
        Assert.True(beforeSweep!.HasActiveJob);
        Assert.False(beforeSweep.LastJobFailed);

        await pamRotationJobRepository.TimeoutDueAsync(pastExpiry);

        var afterSweep = await pamRotationConfigRepository.GetDetailsByIdAsync(config.Id);
        Assert.False(afterSweep!.HasActiveJob);
        Assert.True(afterSweep.LastJobFailed);
    }

    private static async Task<PamTargetSystem> CreateAutomaticTargetAsync(
        IPamTargetSystemRepository pamTargetSystemRepository, Guid organizationId, DateTime now,
        PamTargetSystemStatus status = PamTargetSystemStatus.Active)
        => await pamTargetSystemRepository.CreateAsync(new PamTargetSystem
        {
            OrganizationId = organizationId,
            Name = $"target-{Guid.NewGuid()}",
            Method = PamTargetSystemMethod.Automatic,
            SealedData = status == PamTargetSystemStatus.PendingSeal ? null : "sealed-blob",
            WrappedKey = status == PamTargetSystemStatus.PendingSeal ? null : "wrapped-key",
            Status = status,
            CreationDate = now,
            RevisionDate = now,
        });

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

    private static async Task AssignAsync(
        IPamAccessConnectorRepository pamAccessConnectorRepository, Guid accessConnectorId, Guid targetSystemId,
        Guid organizationId, DateTime now)
        => await pamAccessConnectorRepository.CreateAssignmentAsync(new PamAccessConnectorTargetAssignment
        {
            Id = CombGuid.Generate(),
            AccessConnectorId = accessConnectorId,
            TargetSystemId = targetSystemId,
            OrganizationId = organizationId,
            CreationDate = now,
        });

    private static async Task<Cipher> CreateCipherAsync(ICipherRepository cipherRepository, Guid organizationId)
        => await cipherRepository.CreateAsync(new Cipher
        {
            OrganizationId = organizationId,
            Type = CipherType.Login,
            Data = "{\"originalSecret\":true}",
        });

    private static PamRotationConfig BuildConfig(Guid organizationId, Guid cipherId, Guid targetSystemId, DateTime now,
        bool enabled = true, DateTime? nextRotationDate = null) => new()
        {
            OrganizationId = organizationId,
            CipherId = cipherId,
            TargetSystemId = targetSystemId,
            SealedData = "sealed-blob",
            WrappedKey = "wrapped-key",
            RotateOnAccessEnd = false,
            NextRotationDate = nextRotationDate,
            Enabled = enabled,
            CreationDate = now,
            RevisionDate = now,
        };

    private static PamRotationJob BuildPendingJob(Guid configId, DateTime now) => new()
    {
        Id = CombGuid.Generate(),
        RotationConfigId = configId,
        Source = PamRotationSource.Scheduled,
        Action = PamRotationJobAction.None,
        CreationDate = now,
        NextClaimableDate = now,
        ExpirationDate = now.AddHours(1),
    };
}

using Bit.Core.Enums;
using Bit.Core.Repositories;
using Bit.Core.Utilities;
using Bit.Infrastructure.EntityFramework.Repositories;
using Bit.Infrastructure.IntegrationTest.AdminConsole;
using Bit.Infrastructure.IntegrationTest.Comparers;
using Bit.Pam.Entities;
using Bit.Pam.Enums;
using Bit.Pam.Repositories;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Bit.Infrastructure.IntegrationTest.Pam.Repositories;

[Collection(PamRepositoryTestCollection.Name)]
public class AccessRequestExtensionRepositoryTests
{
    /// <summary>Recorded on the automatic Deny when the parent lease has ended.</summary>
    private const string _leaseEndedComment = "The lease being extended has ended";

    [DatabaseTheory, DatabaseData]
    public async Task CreateApprovedExtensionAsync_ExtendsLeaseInPlaceAndRecordsRequest(
        Database database,
        IServiceProvider services,
        IOrganizationRepository organizationRepository,
        ICollectionRepository collectionRepository,
        IAccessRequestRepository accessRequestRepository,
        IAccessLeaseRepository accessLeaseRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var collection = await collectionRepository.CreateTestCollectionAsync(organization);
        var now = DateTime.UtcNow;
        var requesterId = Guid.NewGuid();

        var lease = await CreateActiveLeaseAsync(
            accessRequestRepository, accessLeaseRepository, organization.Id, collection.Id, requesterId, now);
        var newNotAfter = lease.NotAfter.AddHours(1);
        var decision = BuildAutoDecision(now);
        decision.ConditionKind = AccessConditionKind.IpAllowlist;
        var extension = BuildExtension(lease, newNotAfter, now);

        var outcome = await accessRequestRepository.CreateApprovedExtensionAsync(
            extension, decision, now, _leaseEndedComment);

        Assert.Equal(AccessLeaseExtendOutcome.Extended, outcome);
        Assert.Equal(AccessConditionKind.IpAllowlist,
            await ReadConditionKindAsync(database, services, extension.Id));

        var updatedLease = await accessLeaseRepository.GetByIdAsync(lease.Id);
        Assert.NotNull(updatedLease);
        // Lax, since Dapper binds DateTime as DbType.DateTime (3.33 ms) on MSSQL and EF providers store microseconds.
        Assert.Equal(newNotAfter, updatedLease!.NotAfter, LaxDateTimeComparer.Default);
        Assert.Equal(AccessLeaseAction.None, updatedLease.Action);

        Assert.Equal(1, await accessRequestRepository.CountExtensionsByLeaseIdAsync(lease.Id));

        // An approved extension produces no lease of its own, so it must not surface as a startable approval.
        Assert.Null(await accessRequestRepository.GetActiveApprovedByRequesterIdCipherIdAsync(
            requesterId, lease.CipherId, now));
    }

    [DatabaseTheory, DatabaseData]
    public async Task CreateApprovedExtensionAsync_SecondExtension_ReturnsAlreadyExtended(
        IOrganizationRepository organizationRepository,
        ICollectionRepository collectionRepository,
        IAccessRequestRepository accessRequestRepository,
        IAccessLeaseRepository accessLeaseRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var collection = await collectionRepository.CreateTestCollectionAsync(organization);
        var now = DateTime.UtcNow;
        var requesterId = Guid.NewGuid();

        var lease = await CreateActiveLeaseAsync(
            accessRequestRepository, accessLeaseRepository, organization.Id, collection.Id, requesterId, now);

        var firstNotAfter = lease.NotAfter.AddHours(1);
        Assert.Equal(AccessLeaseExtendOutcome.Extended, await accessRequestRepository.CreateApprovedExtensionAsync(
            BuildExtension(lease, firstNotAfter, now), BuildAutoDecision(now), now, _leaseEndedComment));

        var rejected = await accessRequestRepository.CreateApprovedExtensionAsync(
            BuildExtension(lease, firstNotAfter.AddHours(1), now), BuildAutoDecision(now), now, _leaseEndedComment);

        Assert.Equal(AccessLeaseExtendOutcome.AlreadyExtended, rejected);
        Assert.Equal(1, await accessRequestRepository.CountExtensionsByLeaseIdAsync(lease.Id));
        var updatedLease = await accessLeaseRepository.GetByIdAsync(lease.Id);
        Assert.Equal(firstNotAfter, updatedLease!.NotAfter, LaxDateTimeComparer.Default);
    }

    [DatabaseTheory, DatabaseData]
    public async Task CreateApprovedExtensionAsync_LeaseNotActive_RecordsDeniedExtensionAndLeavesLeaseAlone(
        IOrganizationRepository organizationRepository,
        ICollectionRepository collectionRepository,
        IAccessRequestRepository accessRequestRepository,
        IAccessLeaseRepository accessLeaseRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var collection = await collectionRepository.CreateTestCollectionAsync(organization);
        var now = DateTime.UtcNow;
        var requesterId = Guid.NewGuid();

        var lease = await CreateActiveLeaseAsync(
            accessRequestRepository, accessLeaseRepository, organization.Id, collection.Id, requesterId, now);
        await accessLeaseRepository.RevokeAsync(lease, AccessLeaseAction.Revoked, BuildHumanDecision(lease.AccessRequestId, now), now);

        var newNotAfter = lease.NotAfter.AddHours(1);
        var extension = BuildExtension(lease, newNotAfter, now);
        var outcome = await accessRequestRepository.CreateApprovedExtensionAsync(
            extension, BuildAutoDecision(now), now, _leaseEndedComment);

        Assert.Equal(AccessLeaseExtendOutcome.LeaseNotActive, outcome);

        var denied = await accessRequestRepository.GetDetailsByIdAsync(extension.Id, now);
        Assert.NotNull(denied);
        Assert.Equal(AccessRequestStatus.Denied, denied!.Status);
        Assert.Equal(lease.Id, denied.ExtensionOfLeaseId);
        Assert.Equal(newNotAfter, denied.NotAfter, LaxDateTimeComparer.Default);
        Assert.NotNull(denied.ActionDate);
        var decision = Assert.Single(denied.Decisions);
        Assert.Equal(AccessDeciderKind.Automatic, decision.DeciderKind);
        Assert.Equal(AccessDecisionVerdict.Deny, decision.Verdict);
        Assert.Equal(_leaseEndedComment, decision.Comment);
        Assert.Null(decision.ApproverId);

        var untouched = await accessLeaseRepository.GetByIdAsync(lease.Id);
        Assert.NotNull(untouched);
        Assert.Equal(lease.NotAfter, untouched!.NotAfter, LaxDateTimeComparer.Default);
    }

    [DatabaseTheory, DatabaseData]
    public async Task CountExtensionsByLeaseIdAsync_CountsOnlyThatLease(
        IOrganizationRepository organizationRepository,
        ICollectionRepository collectionRepository,
        IAccessRequestRepository accessRequestRepository,
        IAccessLeaseRepository accessLeaseRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var collection = await collectionRepository.CreateTestCollectionAsync(organization);
        var now = DateTime.UtcNow;

        var leaseA = await CreateActiveLeaseAsync(
            accessRequestRepository, accessLeaseRepository, organization.Id, collection.Id, Guid.NewGuid(), now);
        var leaseB = await CreateActiveLeaseAsync(
            accessRequestRepository, accessLeaseRepository, organization.Id, collection.Id, Guid.NewGuid(), now);

        await accessRequestRepository.CreateApprovedExtensionAsync(
            BuildExtension(leaseA, leaseA.NotAfter.AddHours(1), now), BuildAutoDecision(now), now, _leaseEndedComment);

        Assert.Equal(1, await accessRequestRepository.CountExtensionsByLeaseIdAsync(leaseA.Id));
        Assert.Equal(0, await accessRequestRepository.CountExtensionsByLeaseIdAsync(leaseB.Id));
    }

    /// <summary>Reads the decision's condition kind out of band; no repository read returns it.</summary>
    private static async Task<AccessConditionKind?> ReadConditionKindAsync(
        Database database, IServiceProvider services, Guid accessRequestId)
    {
        if (database.Type == SupportedDatabaseProviders.SqlServer && !database.UseEf)
        {
            await using var connection = new SqlConnection(database.ConnectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText =
                "SELECT [ConditionKind] FROM [dbo].[AccessDecision] WHERE [AccessRequestId] = @AccessRequestId";
            command.Parameters.AddWithValue("@AccessRequestId", accessRequestId);
            var value = await command.ExecuteScalarAsync();
            return value is null or DBNull ? null : (AccessConditionKind)Convert.ToByte(value);
        }

        using var scope = services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DatabaseContext>();
        return await dbContext.AccessDecisions
            .AsNoTracking()
            .Where(d => d.AccessRequestId == accessRequestId)
            .Select(d => d.ConditionKind)
            .SingleAsync();
    }

    private static async Task<AccessLease> CreateActiveLeaseAsync(
        IAccessRequestRepository accessRequestRepository, IAccessLeaseRepository accessLeaseRepository,
        Guid organizationId, Guid collectionId, Guid requesterId, DateTime now)
    {
        var approved = await accessRequestRepository.CreateAsync(new AccessRequest
        {
            OrganizationId = organizationId,
            CollectionId = collectionId,
            CipherId = Guid.NewGuid(),
            RequesterId = requesterId,
            NotBefore = now.AddMinutes(-5),
            NotAfter = now.AddHours(1),
            Reason = "audit",
            Action = AccessRequestAction.Approved,
            CreationDate = now,
            ActionDate = now,
        });

        var lease = new AccessLease
        {
            Id = CombGuid.Generate(),
            AccessRequestId = approved.Id,
            OrganizationId = approved.OrganizationId,
            CollectionId = approved.CollectionId,
            CipherId = approved.CipherId,
            RequesterId = approved.RequesterId,
            Action = AccessLeaseAction.None,
            NotBefore = approved.NotBefore,
            NotAfter = approved.NotAfter,
            CreationDate = now,
        };
        Assert.Equal(AccessLeaseMintOutcome.Minted,
            await accessLeaseRepository.CreateFromApprovedRequestAsync(lease, now, false));
        return lease;
    }

    [DatabaseTheory, DatabaseData]
    public async Task CreateFromApprovedRequestAsync_ExtensionRequest_PreconditionFailedAndMintsNothing(
        IOrganizationRepository organizationRepository,
        ICollectionRepository collectionRepository,
        IAccessRequestRepository accessRequestRepository,
        IAccessLeaseRepository accessLeaseRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var collection = await collectionRepository.CreateTestCollectionAsync(organization);
        var now = DateTime.UtcNow;
        var requesterId = Guid.NewGuid();

        var lease = await CreateActiveLeaseAsync(
            accessRequestRepository, accessLeaseRepository, organization.Id, collection.Id, requesterId, now);
        var newNotAfter = lease.NotAfter.AddHours(1);
        var extension = BuildExtension(lease, newNotAfter, now);
        Assert.Equal(AccessLeaseExtendOutcome.Extended,
            await accessRequestRepository.CreateApprovedExtensionAsync(extension, BuildAutoDecision(now), now, _leaseEndedComment));

        // Every other precondition holds here; only ExtensionOfLeaseId refuses the mint.
        var duringExtension = lease.NotAfter.AddMinutes(1);

        Assert.Equal(AccessLeaseMintOutcome.PreconditionFailed,
            await accessLeaseRepository.CreateFromApprovedRequestAsync(
                BuildLeaseFor(extension, duringExtension), duringExtension, false));

        Assert.Null(await accessLeaseRepository.GetByAccessRequestIdAsync(extension.Id));
        var parent = await accessLeaseRepository.GetByIdAsync(lease.Id);
        Assert.NotNull(parent);
        Assert.Equal(AccessLeaseAction.None, parent!.Action);
    }

    [DatabaseTheory, DatabaseData]
    public async Task CreateFromApprovedRequestAsync_ExtensionRequest_ParentRevoked_StillMintsNothing(
        IOrganizationRepository organizationRepository,
        ICollectionRepository collectionRepository,
        IAccessRequestRepository accessRequestRepository,
        IAccessLeaseRepository accessLeaseRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var collection = await collectionRepository.CreateTestCollectionAsync(organization);
        var now = DateTime.UtcNow;
        var requesterId = Guid.NewGuid();

        var lease = await CreateActiveLeaseAsync(
            accessRequestRepository, accessLeaseRepository, organization.Id, collection.Id, requesterId, now);
        var extension = BuildExtension(lease, lease.NotAfter.AddHours(1), now);
        Assert.Equal(AccessLeaseExtendOutcome.Extended,
            await accessRequestRepository.CreateApprovedExtensionAsync(extension, BuildAutoDecision(now), now, _leaseEndedComment));

        // Revoking the parent clears the singleton guard, so only the extension predicate can refuse.
        var duringExtension = lease.NotAfter.AddMinutes(1);
        await accessLeaseRepository.RevokeAsync(
            lease, AccessLeaseAction.Revoked, BuildHumanDecision(lease.AccessRequestId, duringExtension),
            duringExtension);

        Assert.Equal(AccessLeaseMintOutcome.PreconditionFailed,
            await accessLeaseRepository.CreateFromApprovedRequestAsync(
                BuildLeaseFor(extension, duringExtension), duringExtension, true));

        Assert.Null(await accessLeaseRepository.GetByAccessRequestIdAsync(extension.Id));
    }

    private static AccessLease BuildLeaseFor(AccessRequest request, DateTime now)
        => new()
        {
            Id = CombGuid.Generate(),
            AccessRequestId = request.Id,
            OrganizationId = request.OrganizationId,
            CollectionId = request.CollectionId,
            CipherId = request.CipherId,
            RequesterId = request.RequesterId,
            Action = AccessLeaseAction.None,
            NotBefore = request.NotBefore,
            NotAfter = request.NotAfter,
            CreationDate = now,
        };

    private static AccessRequest BuildExtension(AccessLease lease, DateTime newNotAfter, DateTime now)
    {
        var extension = new AccessRequest
        {
            ExtensionOfLeaseId = lease.Id,
            OrganizationId = lease.OrganizationId,
            CollectionId = lease.CollectionId,
            CipherId = lease.CipherId,
            RequesterId = lease.RequesterId,
            NotBefore = lease.NotAfter,
            NotAfter = newNotAfter,
            Reason = "need more time",
            Action = AccessRequestAction.Approved,
            CreationDate = now,
            ActionDate = now,
        };
        extension.SetNewId();
        return extension;
    }

    private static AccessDecision BuildAutoDecision(DateTime now)
    {
        var decision = new AccessDecision
        {
            DeciderKind = AccessDeciderKind.Automatic,
            Verdict = AccessDecisionVerdict.Approve,
            CreationDate = now,
        };
        decision.SetNewId();
        return decision;
    }

    private static AccessDecision BuildHumanDecision(Guid accessRequestId, DateTime now)
    {
        var decision = new AccessDecision
        {
            AccessRequestId = accessRequestId,
            DeciderKind = AccessDeciderKind.Human,
            ApproverId = Guid.NewGuid(),
            Verdict = AccessDecisionVerdict.Deny,
            CreationDate = now,
        };
        decision.SetNewId();
        return decision;
    }
}

using Bit.Infrastructure.EntityFramework.Pam.Models;
using Bit.Pam.Enums;
using Bit.Seeder.Queries;
using Microsoft.EntityFrameworkCore;

namespace Bit.SeederApi.IntegrationTest.Fixtures.Reads;

/// <summary>
/// Reads the rows the SeederApi host stored for PAM target systems, access connectors, rotation, access rules and access requests.
/// </summary>
internal sealed class PamReads(SeededDataSource dataSource)
{

    internal Task<bool> AccessRuleExistsAsync(Guid accessRuleId, Guid organizationId) =>
        dataSource.QueryAsync(db => db.AccessRules.AnyAsync(r =>
            r.Id == accessRuleId && r.OrganizationId == organizationId));

    internal Task<bool> CollectionIsGovernedByAccessRuleAsync(Guid collectionId, Guid accessRuleId) =>
        dataSource.QueryAsync(db => db.Collections.AnyAsync(c =>
            c.Id == collectionId && c.AccessRuleId == accessRuleId));

    /// <summary>
    /// The status the server derives now for the access request and the lease it produced, if any.
    /// </summary>
    internal Task<(AccessRequestStatus Status, AccessLeaseStatus? LeaseStatus)> GetAccessRequestStatusAsync(
        Guid accessRequestId) =>
        dataSource.QueryAsync(async db =>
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
        dataSource.QueryAsync(db => db.AccessDecisions.Where(d => d.AccessRequestId == accessRequestId).ToListAsync());

    internal Task<PamTargetSystem> GetPamTargetSystemAsync(Guid targetSystemId) =>
        dataSource.QueryAsync(db => db.PamTargetSystems.SingleAsync(t => t.Id == targetSystemId));

    internal Task<PamAccessConnector> GetPamAccessConnectorAsync(Guid accessConnectorId) =>
        dataSource.QueryAsync(db => db.PamAccessConnectors.SingleAsync(c => c.Id == accessConnectorId));

    internal Task<bool> PamAssignmentExistsAsync(Guid assignmentId, Guid accessConnectorId, Guid targetSystemId) =>
        dataSource.QueryAsync(db => db.PamAccessConnectorTargetAssignments.AnyAsync(a =>
            a.Id == assignmentId && a.AccessConnectorId == accessConnectorId && a.TargetSystemId == targetSystemId));

    internal Task<PamRotationConfig> GetPamRotationConfigAsync(Guid rotationConfigId) =>
        dataSource.QueryAsync(db => db.PamRotationConfigs.SingleAsync(c => c.Id == rotationConfigId));

    internal Task<PamRotationJob> GetPamRotationJobAsync(Guid jobId) =>
        dataSource.QueryAsync(db => db.PamRotationJobs.SingleAsync(j => j.Id == jobId));

    internal Task<PamRotationJobStateQuery.Response> GetPamRotationJobStateAsync(Guid jobId) =>
        dataSource.PostQueryAsync<PamRotationJobStateQuery.Response>(nameof(PamRotationJobStateQuery),
            new PamRotationJobStateQuery.Request { JobId = jobId });

    internal Task<PamAccessConnectorStateQuery.Response> GetPamAccessConnectorStateAsync(Guid accessConnectorId) =>
        dataSource.PostQueryAsync<PamAccessConnectorStateQuery.Response>(nameof(PamAccessConnectorStateQuery),
            new PamAccessConnectorStateQuery.Request { AccessConnectorId = accessConnectorId });
}

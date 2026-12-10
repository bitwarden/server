using Bit.Core.AdminConsole.Repositories;
using Bit.Infrastructure.EntityFramework.AdminConsole.Models;
using Bit.Infrastructure.EntityFramework.Models;
using Bit.Seeder.Queries;
using Microsoft.EntityFrameworkCore;
using Policy = Bit.Infrastructure.EntityFramework.AdminConsole.Models.Policy;

namespace Bit.SeederApi.IntegrationTest.Fixtures.Reads;

/// <summary>
/// Reads the rows the SeederApi host stored for organizations and their members, policies, collections, groups, ciphers and events.
/// </summary>
internal sealed class OrganizationReads(SeededDataSource dataSource)
{
    internal Task<Organization> GetOrganizationAsync(Guid organizationId) =>
        dataSource.QueryAsync(db => db.Organizations.SingleAsync(o => o.Id == organizationId));

    internal Task<List<Organization>> GetOrganizationsAsync(Guid organizationId, Guid otherOrganizationId) =>
        dataSource.QueryAsync(db => db.Organizations
            .Where(o => o.Id == organizationId || o.Id == otherOrganizationId)
            .ToListAsync());

    internal Task<bool> OrganizationExistsAsync(Guid organizationId) =>
        dataSource.QueryAsync(db => db.Organizations.AnyAsync(o => o.Id == organizationId));

    internal Task<bool> OrganizationExistsWithNameEndingWithAsync(string name) =>
        dataSource.QueryAsync(db => db.Organizations.AnyAsync(o => o.Name.EndsWith(name)));

    internal Task<bool> OrganizationExistsWithNameContainingAsync(string value) =>
        dataSource.QueryAsync(db => db.Organizations.AnyAsync(o => o.Name.Contains(value)));

    /// <summary>
    /// Reads the organization's invite link through <see cref="IOrganizationInviteLinkRepository"/>, as the server
    /// does when the link is opened, so <c>Code</c> comes back unprotected.
    /// </summary>
    internal Task<Core.AdminConsole.Entities.OrganizationInviteLink?> GetOrganizationInviteLinkAsync(
        Guid organizationId) =>
        dataSource.WithServicesAsync(services => services
            .GetRequiredService<IOrganizationInviteLinkRepository>()
            .GetByOrganizationIdAsync(organizationId));

    internal Task<bool> OrganizationInviteLinkExistsAsync(Guid organizationId) =>
        dataSource.QueryAsync(db => db.OrganizationInviteLinks.AnyAsync(l => l.OrganizationId == organizationId));

    internal Task<bool> PlanMigrationCohortExistsAsync(string cohortName) =>
        dataSource.QueryAsync(db => db.OrganizationPlanMigrationCohorts.AnyAsync(c => c.Name == cohortName));

    internal Task<OrganizationUser> GetOrganizationUserAsync(Guid organizationUserId) =>
        dataSource.QueryAsync(db => db.OrganizationUsers.SingleAsync(ou => ou.Id == organizationUserId));

    internal Task<List<Policy>> GetPoliciesAsync(Guid organizationId) =>
        dataSource.QueryAsync(db => db.Policies
            .Where(p => p.OrganizationId == organizationId).ToListAsync());

    internal Task<bool> CollectionExistsAsync(Guid collectionId, Guid organizationId) =>
        dataSource.QueryAsync(db => db.Collections.AnyAsync(c =>
            c.Id == collectionId && c.OrganizationId == organizationId));

    internal Task<bool> GroupExistsAsync(Guid groupId, Guid organizationId) =>
        dataSource.QueryAsync(db => db.Groups.AnyAsync(g =>
            g.Id == groupId && g.OrganizationId == organizationId));

    internal Task<bool> OrganizationCipherExistsAsync(Guid cipherId, Guid organizationId) =>
        dataSource.QueryAsync(db => db.Ciphers.AnyAsync(c =>
            c.Id == cipherId && c.OrganizationId == organizationId));

    internal Task<int> CountEventsAsync(Guid organizationId, Guid? actingUserId) =>
        dataSource.QueryAsync(db => db.Events.CountAsync(e =>
            e.OrganizationId == organizationId && e.ActingUserId == actingUserId));

    internal Task<OrganizationCipherQuery.Response> GetOrganizationCipherStateAsync(Guid cipherId) =>
        dataSource.PostQueryAsync<OrganizationCipherQuery.Response>(nameof(OrganizationCipherQuery),
            new OrganizationCipherQuery.Request { CipherId = cipherId });
}

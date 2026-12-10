using Bit.Core.AdminConsole.Enums.Provider;
using Bit.Infrastructure.EntityFramework.Billing.Models;
using Bit.Infrastructure.EntityFramework.Providers.Models;
using Microsoft.EntityFrameworkCore;

namespace Bit.SeederApi.IntegrationTest.Fixtures.Reads;

/// <summary>
/// Reads the rows the SeederApi host stored for providers and their users, organizations and plans.
/// </summary>
internal sealed class ProviderReads(SeededDataSource dataSource)
{
    internal Task<Provider> GetProviderAsync(Guid providerId) =>
        dataSource.QueryAsync(db => db.Providers.SingleAsync(p => p.Id == providerId));

    internal Task<bool> ProviderExistsAsync(Guid providerId) =>
        dataSource.QueryAsync(db => db.Providers.AnyAsync(p => p.Id == providerId));

    internal Task<bool> ProviderExistsWithNameEndingWithAsync(string providerName) =>
        dataSource.QueryAsync(db => db.Providers.AnyAsync(p => p.Name!.EndsWith(providerName)));

    internal Task<ProviderUser> GetProviderAdminAsync(Guid providerId) =>
        dataSource.QueryAsync(db => db.ProviderUsers.SingleAsync(pu =>
            pu.ProviderId == providerId && pu.Type == ProviderUserType.ProviderAdmin));

    internal Task<ProviderUser> GetProviderUserAsync(Guid providerUserId) =>
        dataSource.QueryAsync(db => db.ProviderUsers.SingleAsync(pu => pu.Id == providerUserId));

    internal Task<bool> ProviderUserExistsAsync(Guid providerUserId) =>
        dataSource.QueryAsync(db => db.ProviderUsers.AnyAsync(pu => pu.Id == providerUserId));

    internal Task<bool> ProviderHasUsersAsync(Guid providerId) =>
        dataSource.QueryAsync(db => db.ProviderUsers.AnyAsync(pu => pu.ProviderId == providerId));

    internal Task<bool> UserIsProviderUserAsync(Guid userId) =>
        dataSource.QueryAsync(db => db.ProviderUsers.AnyAsync(pu => pu.UserId == userId));

    internal Task<ProviderOrganization> GetProviderOrganizationAsync(Guid providerId) =>
        dataSource.QueryAsync(db => db.ProviderOrganizations.SingleAsync(po => po.ProviderId == providerId));

    internal Task<bool> ProviderHasOrganizationsAsync(Guid providerId) =>
        dataSource.QueryAsync(db => db.ProviderOrganizations.AnyAsync(po => po.ProviderId == providerId));

    internal Task<bool> ProviderOrganizationExistsAsync(Guid providerId, Guid organizationId) =>
        dataSource.QueryAsync(db => db.ProviderOrganizations.AnyAsync(po =>
            po.ProviderId == providerId && po.OrganizationId == organizationId));

    internal Task<bool> OrganizationHasProviderAsync(Guid organizationId) =>
        dataSource.QueryAsync(db => db.ProviderOrganizations.AnyAsync(po => po.OrganizationId == organizationId));

    internal Task<bool> EitherOrganizationHasProviderAsync(Guid organizationId, Guid otherOrganizationId) =>
        dataSource.QueryAsync(db => db.ProviderOrganizations.AnyAsync(po =>
            po.OrganizationId == organizationId || po.OrganizationId == otherOrganizationId));

    internal Task<int> CountProviderOrganizationsAsync(Guid organizationId) =>
        dataSource.QueryAsync(db => db.ProviderOrganizations.CountAsync(po => po.OrganizationId == organizationId));

    internal Task<List<ProviderPlan>> GetProviderPlansAsync(Guid providerId) =>
        dataSource.QueryAsync(db => db.ProviderPlans.Where(pp => pp.ProviderId == providerId).ToListAsync());

    internal Task<ProviderPlan> GetProviderPlanAsync(Guid providerId) =>
        dataSource.QueryAsync(db => db.ProviderPlans.SingleAsync(pp => pp.ProviderId == providerId));

    internal Task<bool> ProviderHasPlansAsync(Guid providerId) =>
        dataSource.QueryAsync(db => db.ProviderPlans.AnyAsync(pp => pp.ProviderId == providerId));
}

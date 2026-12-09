using Bit.Core.AdminConsole.AbilitiesCache;
using Bit.Core.AdminConsole.OrganizationFeatures.Organizations.Interfaces;
using Bit.Core.Repositories;
using Bit.Core.Tools.SendFeatures.Services.Interfaces;

namespace Bit.Core.AdminConsole.OrganizationFeatures.Organizations;

public class OrganizationDisableCommand : IOrganizationDisableCommand
{
    private readonly IOrganizationRepository _organizationRepository;
    private readonly IOrganizationAbilityCacheService _organizationAbilityCacheService;
    private readonly IItemSendAccessReconciler _itemSendAccessReconciler;

    public OrganizationDisableCommand(
        IOrganizationRepository organizationRepository,
        IOrganizationAbilityCacheService organizationAbilityCacheService,
        IItemSendAccessReconciler itemSendAccessReconciler)
    {
        _organizationRepository = organizationRepository;
        _organizationAbilityCacheService = organizationAbilityCacheService;
        _itemSendAccessReconciler = itemSendAccessReconciler;
    }

    public async Task DisableAsync(Guid organizationId, DateTime? expirationDate)
    {
        var organization = await _organizationRepository.GetByIdAsync(organizationId);
        if (organization is { Enabled: true })
        {
            var userIds = await _itemSendAccessReconciler.GetUserIdsInOrganizationAsync(organizationId);
            organization.Enabled = false;
            organization.ExpirationDate = expirationDate;
            organization.RevisionDate = DateTime.UtcNow;

            await _organizationRepository.ReplaceAsync(organization);
            await _organizationAbilityCacheService.UpsertOrganizationAbilityAsync(organization);
            await _itemSendAccessReconciler.ReconcileForUsersAsync(userIds);
        }
    }
}

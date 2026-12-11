using Bit.Core.Auth.Repositories;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Repositories;
using Bitwarden.Server.Sdk.Features;
using Microsoft.Extensions.Logging;

namespace Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.GetOrganizationUserForUser;

public class GetOrganizationUserForUserQuery(
    IOrganizationUserRepository organizationUserRepository,
    IUserRepository userRepository,
    ISsoUserRepository ssoUserRepository,
    IFeatureService featureService,
    ILogger<GetOrganizationUserForUserQuery> logger) : IGetOrganizationUserForUserQuery
{
    public async Task<OrganizationUser?> GetAsync(Guid organizationId, User user)
    {
        return await GetLinkedOrganizationUserAsync(organizationId, user.Id)
            ?? await GetInvitedOrganizationUserByEmailAsync(organizationId, user);
    }

    public async Task<OrganizationUser?> GetAsync(Guid organizationId, Guid userId)
    {
        var orgUser = await GetLinkedOrganizationUserAsync(organizationId, userId);
        if (orgUser is not null)
        {
            return orgUser;
        }

        var user = await userRepository.GetByIdAsync(userId);
        return user is null ? null : await GetInvitedOrganizationUserByEmailAsync(organizationId, user);
    }

    private async Task<OrganizationUser?> GetLinkedOrganizationUserAsync(Guid organizationId, Guid userId)
    {
        var orgUser = await organizationUserRepository.GetByOrganizationAsync(organizationId, userId);
        if (orgUser is { Status: OrganizationUserStatusType.Invited } &&
            featureService.IsEnabled(FeatureFlagKeys.SsoJitProvisionValidOrgUser))
        {
            logger.LogWarning(
                "Found Invited organization user {OrganizationUserId} in organization {OrganizationId} linked by UserId.",
                orgUser.Id, organizationId);
        }

        return orgUser;
    }

    private async Task<OrganizationUser?> GetInvitedOrganizationUserByEmailAsync(Guid organizationId, User user)
    {
        var orgUser = await organizationUserRepository.GetByOrganizationEmailAsync(organizationId,
            user.Email.ToLowerInvariant());
        if (orgUser is not { Status: OrganizationUserStatusType.Invited })
        {
            return null;
        }

        var ssoUser = await ssoUserRepository.GetByUserIdOrganizationIdAsync(organizationId, user.Id);
        return ssoUser is null ? null : orgUser;
    }
}

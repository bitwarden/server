using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.Auth.Repositories;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Repositories;
using Bit.Core.SecretsManager.Repositories;
using Bit.Core.Vault.Entities;
using Bit.Core.Vault.Repositories;
using Bit.Seeder.Factories;

namespace Bit.Seeder.Extensions;

internal static class SeederRepositoryGuardExtensions
{
    public static async Task<Organization> GetOrganizationOrThrowAsync(
        this IOrganizationRepository organizationRepository, Guid organizationId)
    {
        var organization = await organizationRepository.GetByIdAsync(organizationId);
        if (organization == null)
        {
            throw new InvalidOperationException($"Organization {organizationId} not found.");
        }

        return organization;
    }

    public static async Task<User> GetUserOrThrowAsync(
        this IUserRepository userRepository, Guid userId)
    {
        var user = await userRepository.GetByIdAsync(userId);
        if (user == null)
        {
            throw new InvalidOperationException($"User {userId} not found.");
        }

        return user;
    }

    public static async Task<Cipher> GetCipherOrThrowAsync(
        this ICipherRepository cipherRepository, Guid cipherId)
    {
        var cipher = await cipherRepository.GetByIdAsync(cipherId);
        if (cipher == null)
        {
            throw new InvalidOperationException($"Cipher {cipherId} not found.");
        }

        return cipher;
    }

    public static async Task<Organization> GetSecretsManagerOrganizationOrThrowAsync(
        this IOrganizationRepository organizationRepository, Guid organizationId)
    {
        var organization = await organizationRepository.GetOrganizationOrThrowAsync(organizationId);
        if (!organization.UseSecretsManager)
        {
            throw new InvalidOperationException(
                $"Organization {organizationId} does not have Secrets Manager enabled.");
        }

        return organization;
    }

    public static async Task<Organization> GetOrganizationForSsoSeedOrThrowAsync(
        this IOrganizationRepository organizationRepository,
        ISsoConfigRepository ssoConfigRepository,
        Guid organizationId)
    {
        var organization = await organizationRepository.GetOrganizationOrThrowAsync(organizationId);

        if (await ssoConfigRepository.GetByOrganizationIdAsync(organizationId) is not null)
        {
            throw new InvalidOperationException($"Organization {organizationId} already has an SSO configuration.");
        }

        return organization;
    }

    public static async Task<Organization> GetOrganizationForInviteLinkSeedOrThrowAsync(
        this IOrganizationRepository organizationRepository,
        IOrganizationInviteLinkRepository organizationInviteLinkRepository,
        Guid organizationId)
    {
        var organization = await organizationRepository.GetOrganizationOrThrowAsync(organizationId);

        if (!organization.UseInviteLinks)
        {
            throw new InvalidOperationException(
                $"Organization {organizationId} cannot use invite links; seed it on a plan that has them (Enterprise) or set Overrides.UseInviteLinks.");
        }

        if (string.IsNullOrEmpty(organization.PrivateKey))
        {
            throw new InvalidOperationException(
                $"Organization {organizationId} has no private key; cannot bind an invite to it.");
        }

        if (await organizationInviteLinkRepository.GetByOrganizationIdAsync(organizationId) is not null)
        {
            throw new InvalidOperationException($"Organization {organizationId} already has an invite link.");
        }

        return organization;
    }

    public static Task ThrowIfProjectsNotInOrganizationAsync(
        this IProjectRepository projectRepository, IEnumerable<Guid>? projectIds, Guid organizationId)
        => ThrowIfAnyNotOwnedAsync(
            projectIds,
            ids => projectRepository.ProjectsAreInOrganization(ids, organizationId),
            $"One or more projects are not in organization {organizationId}.");

    public static Task ThrowIfServiceAccountsNotInOrganizationAsync(
        this IServiceAccountRepository serviceAccountRepository, IEnumerable<Guid>? serviceAccountIds, Guid organizationId)
        => ThrowIfAnyNotOwnedAsync(
            serviceAccountIds,
            ids => serviceAccountRepository.ServiceAccountsAreInOrganizationAsync(ids, organizationId),
            $"One or more service accounts are not in organization {organizationId}.");

    public static Task ThrowIfGroupsNotInOrganizationAsync(
        this IGroupRepository groupRepository, IEnumerable<Guid>? groupIds, Guid organizationId)
        => ThrowIfAnyNotOwnedAsync(
            groupIds,
            async ids => AllResolvedToOwner(
                ids,
                (await groupRepository.GetManyByManyIds(ids)).Select(g => (g.Id, g.OrganizationId)),
                organizationId),
            $"One or more groups are not in organization {organizationId}.");

    public static Task ThrowIfOrganizationUsersNotInOrganizationAsync(
        this IOrganizationUserRepository organizationUserRepository, IEnumerable<Guid>? organizationUserIds, Guid organizationId)
        => ThrowIfAnyNotOwnedAsync(
            organizationUserIds,
            async ids => AllResolvedToOwner(
                ids,
                (await organizationUserRepository.GetManyAsync(ids)).Select(u => (u.Id, u.OrganizationId)),
                organizationId),
            $"One or more organization users are not in organization {organizationId}.");

    public static Task ThrowIfCollectionsNotInOrganizationAsync(
        this ICollectionRepository collectionRepository, IEnumerable<Guid>? collectionIds, Guid organizationId)
        => ThrowIfAnyNotOwnedAsync(
            collectionIds,
            async ids => AllResolvedToOwner(
                ids,
                (await collectionRepository.GetManyByManyIdsAsync(ids)).Select(c => (c.Id, c.OrganizationId)),
                organizationId),
            CollectionsNotInOrganizationMessage(organizationId));

    public static async Task<List<Guid>> GetDistinctCollectionIdsOrThrowAsync(
        this IOrganizationRepository organizationRepository,
        ICollectionRepository collectionRepository,
        Guid organizationId,
        IEnumerable<Guid> collectionIds)
        => (await organizationRepository.GetDistinctCollectionsOrThrowAsync(
                collectionRepository, organizationId, collectionIds))
            .Select(c => c.Id)
            .ToList();

    internal static async Task<Sdk.VaultCryptoClient> CreateVaultCryptoClientOrThrowAsync(
        this IOrganizationRepository organizationRepository, Guid organizationId, string organizationKey)
    {
        var organization = await organizationRepository.GetByIdAsync(organizationId)
            ?? throw new InvalidOperationException($"Organization {organizationId} not found.");
        return await VaultCryptoClientFactory.CreateForOrganizationAsync(organization, organizationKey);
    }

    public static async Task<List<Collection>> GetDistinctCollectionsOrThrowAsync(
        this IOrganizationRepository organizationRepository,
        ICollectionRepository collectionRepository,
        Guid organizationId,
        IEnumerable<Guid> collectionIds)
    {
        if (await organizationRepository.GetByIdAsync(organizationId) == null)
        {
            throw new InvalidOperationException($"Organization {organizationId} not found.");
        }

        var distinctIds = collectionIds.Distinct().ToList();
        if (distinctIds.Count == 0)
        {
            return [];
        }

        var collections = await collectionRepository.GetManyByManyIdsAsync(distinctIds);
        if (!AllResolvedToOwner(distinctIds, collections.Select(c => (c.Id, c.OrganizationId)), organizationId))
        {
            throw new InvalidOperationException(CollectionsNotInOrganizationMessage(organizationId));
        }

        var collectionsById = collections.DistinctBy(c => c.Id).ToDictionary(c => c.Id);
        return distinctIds.Select(id => collectionsById[id]).ToList();
    }

    public static void ThrowIfCollectionsGovernedByAccessRule(this IEnumerable<Collection> collections)
    {
        var governedIds = collections
            .Where(c => c.AccessRuleId != null)
            .Select(c => c.Id)
            .Distinct()
            .ToList();
        if (governedIds.Count > 0)
        {
            throw new InvalidOperationException(
                $"Collections already governed by an access rule: {string.Join(", ", governedIds)}.");
        }
    }

    public static Task ThrowIfUserNotConfirmedOrRevokedMemberOfOrganizationAsync(
        this IOrganizationUserRepository organizationUserRepository, Guid userId, Guid organizationId)
        => ThrowIfAnyNotOwnedAsync(
            [userId],
            async ids => AllResolvedToOwner(
                ids,
                (await organizationUserRepository.GetManyByManyUsersAsync(ids))
                    .Where(ou => ou.UserId.HasValue &&
                        ou.Status is OrganizationUserStatusType.Confirmed or OrganizationUserStatusType.Revoked)
                    .Select(ou => (ou.UserId!.Value, ou.OrganizationId)),
                organizationId),
            $"User {userId} is not a confirmed or revoked member of organization {organizationId}.");

    public static Task ThrowIfFolderNotOwnedByUserAsync(
        this IFolderRepository folderRepository, Guid? folderId, Guid userId)
        => folderRepository.ThrowIfFoldersNotOwnedByUserAsync(folderId is { } id ? [id] : [], userId);

    public static Task ThrowIfFoldersNotOwnedByUserAsync(
        this IFolderRepository folderRepository, IEnumerable<Guid>? folderIds, Guid userId)
        => ThrowIfAnyNotOwnedAsync(
            folderIds,
            async ids => AllResolvedToOwner(
                ids,
                (await folderRepository.GetManyByUserIdAsync(userId)).Select(f => (f.Id, f.UserId)),
                userId),
            $"One or more folders are not owned by user {userId}.");

    public static async Task ThrowIfOrganizationsLinkedToProviderAsync(
        this IProviderOrganizationRepository providerOrganizationRepository, IEnumerable<Guid>? organizationIds)
    {
        var distinctIds = organizationIds?.Distinct().ToList();
        if (distinctIds is not { Count: > 0 } ||
            await providerOrganizationRepository.GetCountByOrganizationIdsAsync(distinctIds) == 0)
        {
            return;
        }

        foreach (var organizationId in distinctIds)
        {
            if (await providerOrganizationRepository.GetByOrganizationId(organizationId) != null)
            {
                throw new InvalidOperationException($"Organization {organizationId} already belongs to a provider.");
            }
        }
    }

    private static async Task ThrowIfAnyNotOwnedAsync(
        IEnumerable<Guid>? ids, Func<List<Guid>, Task<bool>> allOwnedAsync, string message)
    {
        var distinctIds = ids?.Distinct().ToList();
        if (distinctIds is not { Count: > 0 })
        {
            return;
        }

        if (!await allOwnedAsync(distinctIds))
        {
            throw new InvalidOperationException(message);
        }
    }

    private static bool AllResolvedToOwner(
        IReadOnlyCollection<Guid> requestedIds,
        IEnumerable<(Guid Id, Guid OwnerId)> resolved,
        Guid ownerId)
    {
        var matched = resolved
            .Where(r => r.OwnerId == ownerId)
            .Select(r => r.Id)
            .ToHashSet();

        return requestedIds.All(matched.Contains);
    }

    private static string CollectionsNotInOrganizationMessage(Guid organizationId) =>
        $"One or more collections are not in organization {organizationId}.";
}

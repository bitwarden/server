using System.ComponentModel.DataAnnotations;
using Bit.Core.Enums;
using Bit.Core.Models.Data;
using Bit.Core.Repositories;
using Bit.Seeder.Extensions;
using Bit.Seeder.Factories;
using Bit.Seeder.Sdk;
using Bit.Seeder.Services;

namespace Bit.Seeder.Scenes;

public struct OrganizationUserSceneResult
{
    public Guid OrganizationUserId { get; init; }
}

/// <summary>
/// Links an existing user to an existing organization as an OrganizationUser with the requested
/// role and status. For Confirmed/Revoked statuses the organization's symmetric key is encrypted
/// to the user's public key; Invited/Accepted/Staged statuses carry no key. Invited and Staged
/// members are recorded by email, with no <c>UserId</c> or <c>Key</c>, so the invite link accept
/// flow finds them by email.
/// </summary>
public class OrganizationUserScene(
    IUserRepository userRepository,
    IOrganizationRepository organizationRepository,
    IOrganizationUserRepository organizationUserRepository,
    IManglerService manglerService) : IScene<OrganizationUserScene.Request, OrganizationUserSceneResult>
{
    public class Request
    {
        [Required]
        public required Guid UserId { get; set; }
        [Required]
        public required Guid OrganizationId { get; set; }
        [Required]
        public required string OrganizationKeyB64 { get; set; }
        [Required]
        public required OrganizationUserType OrganizationUserType { get; set; }
        [Required]
        public required OrganizationUserStatusType OrganizationUserStatusType { get; set; }
        public Permissions? Permissions { get; set; }
        public bool AccessSecretsManager { get; set; }

        /// <summary>
        /// Overrides the member's PAM license. Unset follows the organization's <c>UsePam</c>.
        /// </summary>
        public bool? AccessPam { get; set; }

        /// <summary>
        /// The member's decrypted user symmetric key (B64), e.g. <c>DecryptedKeyB64</c> from
        /// <c>SingleUserScene</c>. When provided, the member is enrolled in admin account recovery:
        /// <c>ResetPasswordKey</c> is set to this key encrypted to the organization's public key.
        /// Not valid for Invited or Staged members.
        /// </summary>
        public string? UserKeyB64 { get; set; }
    }

    public async Task<SceneResult<OrganizationUserSceneResult>> SeedAsync(Request request)
    {
        var user = await userRepository.GetByIdAsync(request.UserId);
        if (user == null)
        {
            throw new InvalidOperationException($"User with ID {request.UserId} not found.");
        }

        var requiresKey = request.OrganizationUserStatusType is OrganizationUserStatusType.Confirmed
            or OrganizationUserStatusType.Revoked;

        if (requiresKey && string.IsNullOrEmpty(user.PublicKey))
        {
            throw new InvalidOperationException(
                $"User {request.UserId} has no public key; cannot encrypt the organization key for the member.");
        }

        var organization = await organizationRepository.GetByIdAsync(request.OrganizationId);
        if (organization == null)
        {
            throw new InvalidOperationException($"Organization {request.OrganizationId} not found.");
        }

        var enrollInAccountRecovery = !string.IsNullOrEmpty(request.UserKeyB64);
        if (enrollInAccountRecovery)
        {
            if (request.OrganizationUserStatusType is OrganizationUserStatusType.Invited
                or OrganizationUserStatusType.Staged)
            {
                throw new InvalidOperationException(
                    "Invited and Staged members cannot be enrolled in account recovery.");
            }

            if (string.IsNullOrEmpty(organization.PublicKey))
            {
                throw new InvalidOperationException(
                    $"Organization {request.OrganizationId} has no public key; cannot enroll the member in account recovery.");
            }
        }

        using var client = new SeederClient();
        using var keySharing = client.KeySharing();

        // The user keys load first. Loading organization keys gives the client a generated user ID.
        string? accountRecoveryKey = null;
        if (enrollInAccountRecovery)
        {
            await client.LoadUserKeysAsync(user, request.UserKeyB64!);
            accountRecoveryKey = keySharing.ShareUserKeyForAccountRecovery(organization.PublicKey!);
        }

        string? encryptedOrgKey = null;
        if (requiresKey)
        {
            await client.LoadOrganizationKeysAsync(organization, request.OrganizationKeyB64);
            encryptedOrgKey = keySharing.ShareOrganizationKeyWithMember(organization.Id.ToString(), user.PublicKey!);
        }

        var organizationUser = organization.CreateOrganizationUserWithKey(
            user,
            request.OrganizationUserType,
            request.OrganizationUserStatusType,
            encryptedOrgKey);

        if (request.OrganizationUserType == OrganizationUserType.Custom)
        {
            organizationUser.SetPermissions(request.Permissions ?? new Permissions());
        }

        organizationUser.AccessSecretsManager = request.AccessSecretsManager;
        if (request.AccessPam is { } accessPam)
        {
            organizationUser.AccessPam = accessPam;
        }

        organizationUser.ResetPasswordKey = accountRecoveryKey;

        await organizationUserRepository.CreateAsync(organizationUser);

        return new SceneResult<OrganizationUserSceneResult>(
            result: new OrganizationUserSceneResult
            {
                OrganizationUserId = organizationUser.Id
            },
            mangleMap: manglerService.GetMangleMap());
    }
}

using System.ComponentModel.DataAnnotations;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.Repositories;
using Bit.Core.Settings;
using Bit.Seeder.Extensions;
using Bit.Seeder.Factories;
using Bit.Seeder.Sdk;
using Bit.Seeder.Services;

namespace Bit.Seeder.Scenes;

public struct OrganizationInviteLinkSceneResult
{
    public Guid InviteLinkId { get; init; }
    public string Code { get; init; }
    public string InviteUrlFragment { get; init; }
    public string InviteUrl { get; init; }
}

/// <summary>
/// Creates an invite link for an existing organization and returns the full, working invite URL. The sealed invite
/// and its secret are made with the same SDK code the clients use, so a new user whose email is in an allowed domain
/// can open the URL and join. The secret only ever exists in the returned URL; the server stores the sealed invite.
/// </summary>
public class OrganizationInviteLinkScene(
    IOrganizationRepository organizationRepository,
    IOrganizationInviteLinkRepository organizationInviteLinkRepository,
    IGlobalSettings globalSettings,
    IManglerService manglerService) : IScene<OrganizationInviteLinkScene.Request, OrganizationInviteLinkSceneResult>
{
    public class Request
    {
        [Required]
        public required Guid OrganizationId { get; set; }
        [Required]
        public required string OrganizationKeyB64 { get; set; }
        [Required]
        public required List<string> AllowedDomains { get; set; }
        public bool SupportsConfirmation { get; set; }
    }

    public async Task<SceneResult<OrganizationInviteLinkSceneResult>> SeedAsync(Request request)
    {
        var organization = await organizationRepository.GetOrganizationForInviteLinkSeedOrThrowAsync(
            organizationInviteLinkRepository, request.OrganizationId);

        var allowedDomains = OrganizationInviteLinkSeeder.SanitizeDomains(request.AllowedDomains);
        if (allowedDomains.Count == 0)
        {
            throw new InvalidOperationException("At least one allowed domain is required.");
        }

        using var client = new SeederClient();
        await client.LoadOrganizationKeysAsync(organization, request.OrganizationKeyB64);
        using var organizationInvite = client.OrganizationInvite();
        var invite = organizationInvite.MakeInvite(organization.Id.ToString(), request.SupportsConfirmation);

        var inviteLink = OrganizationInviteLinkSeeder.Create(
            organization.Id, allowedDomains, invite.Invite, request.SupportsConfirmation);
        await organizationInviteLinkRepository.CreateAsync(inviteLink);

        var fragment = $"#/join/{organization.Id}/{inviteLink.Code}?key={invite.InviteSecret}";

        return new SceneResult<OrganizationInviteLinkSceneResult>(
            result: new OrganizationInviteLinkSceneResult
            {
                InviteLinkId = inviteLink.Id,
                Code = inviteLink.Code,
                InviteUrlFragment = fragment,
                InviteUrl = $"{globalSettings.BaseServiceUri.Vault?.TrimEnd('/')}/{fragment}"
            },
            mangleMap: manglerService.GetMangleMap());
    }
}

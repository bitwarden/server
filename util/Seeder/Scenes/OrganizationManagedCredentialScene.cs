using System.ComponentModel.DataAnnotations;
using Bit.Core.Repositories;
using Bit.Core.Vault.Repositories;
using Bit.Pam.Repositories;
using Bit.Seeder.Extensions;
using Bit.Seeder.Factories;
using Bit.Seeder.Services;

namespace Bit.Seeder.Scenes;

/// <summary>
/// Seeds a PAM managed credential: an organization cipher put under rotation on a target system, enabled, with no
/// schedule and never rotated. Its sealed data is a placeholder, so the web vault lists it but cannot read its account.
/// </summary>
public class OrganizationManagedCredentialScene(
    IOrganizationRepository organizationRepository,
    ICipherRepository cipherRepository,
    IPamRotationConfigRepository rotationConfigRepository,
    IManglerService manglerService)
    : IScene<OrganizationManagedCredentialScene.Request, OrganizationManagedCredentialScene.Result>
{
    public class Request
    {
        [Required]
        public required Guid OrganizationId { get; set; }
        [Required]
        public required Guid CipherId { get; set; }
        [Required]
        public required Guid TargetSystemId { get; set; }
    }

    public class Result
    {
        public required Guid RotationConfigId { get; init; }
    }

    public async Task<SceneResult<Result>> SeedAsync(Request request)
    {
        await organizationRepository.GetOrganizationOrThrowAsync(request.OrganizationId);
        await cipherRepository.GetCipherOrThrowAsync(request.CipherId);

        var config = CredentialRotationSeeder.CreateRotationConfig(
            request.OrganizationId, request.CipherId, request.TargetSystemId, DateTime.UtcNow);
        await rotationConfigRepository.CreateAsync(config);

        return new SceneResult<Result>(
            result: new Result { RotationConfigId = config.Id },
            mangleMap: manglerService.GetMangleMap());
    }
}

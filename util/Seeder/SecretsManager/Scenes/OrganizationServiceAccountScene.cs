using System.ComponentModel.DataAnnotations;
using Bit.Core.Repositories;
using Bit.Core.SecretsManager.Repositories;
using Bit.Seeder.Extensions;
using Bit.Seeder.SecretsManager.Factories;
using Bit.Seeder.Services;

namespace Bit.Seeder.SecretsManager.Scenes;

/// <summary>
/// Creates a Secrets Manager service account (name encrypted with the organization's symmetric key)
/// for an existing Secrets Manager-enabled organization.
/// </summary>
public class OrganizationServiceAccountScene(
    IOrganizationRepository organizationRepository,
    IServiceAccountRepository serviceAccountRepository,
    IManglerService manglerService) : IScene<OrganizationServiceAccountScene.Request, OrganizationServiceAccountScene.Result>
{
    public class Request
    {
        [Required]
        public required Guid OrganizationId { get; set; }
        [Required]
        public required string OrganizationKeyB64 { get; set; }
        [Required]
        public required string Name { get; set; }
    }

    public class Result
    {
        public required Guid ServiceAccountId { get; init; }
    }

    public async Task<SceneResult<Result>> SeedAsync(Request request)
    {
        var organization = await organizationRepository.GetSecretsManagerOrganizationOrThrowAsync(request.OrganizationId);

        using var secretsManagerCryptoClient = await SecretsManagerCryptoClientFactory.CreateAsync(
            organization, request.OrganizationKeyB64);

        var serviceAccount = ServiceAccountSeeder.Create(organization.Id, secretsManagerCryptoClient, request.Name);

        var created = await serviceAccountRepository.CreateAsync(serviceAccount);

        return new SceneResult<Result>(
            result: new Result
            {
                ServiceAccountId = created.Id
            },
            mangleMap: manglerService.GetMangleMap());
    }
}

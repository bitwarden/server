using System.ComponentModel.DataAnnotations;
using Bit.Core.Repositories;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.SecretsManager.Repositories;
using Bit.Seeder.Extensions;
using Bit.Seeder.SecretsManager.Factories;
using Bit.Seeder.Services;

namespace Bit.Seeder.SecretsManager.Scenes;

/// <summary>
/// Creates a Secrets Manager secret (key/value/note encrypted with the organization's symmetric key)
/// for an existing Secrets Manager-enabled organization, optionally associating it with one project.
/// </summary>
public class OrganizationSecretScene(
    IOrganizationRepository organizationRepository,
    ISecretRepository secretRepository,
    IProjectRepository projectRepository,
    IManglerService manglerService) : IScene<OrganizationSecretScene.Request, OrganizationSecretScene.Result>
{
    public class Request
    {
        [Required]
        public required Guid OrganizationId { get; set; }
        [Required]
        public required string OrganizationKeyB64 { get; set; }
        [Required]
        public required string Key { get; set; }
        public string? Value { get; set; }
        public string? Note { get; set; }
        public IEnumerable<Guid>? ProjectIds { get; set; }
    }

    public class Result
    {
        public required Guid SecretId { get; init; }
    }

    public async Task<SceneResult<Result>> SeedAsync(Request request)
    {
        var organization = await organizationRepository.GetSecretsManagerOrganizationOrThrowAsync(request.OrganizationId);

        var projectIds = request.ProjectIds?.ToList();
        if (projectIds is { Count: > 1 })
        {
            throw new InvalidOperationException("Only one project assignment is supported.");
        }

        await projectRepository.ThrowIfProjectsNotInOrganizationAsync(projectIds, organization.Id);

        using var secretsManagerCryptoClient = await SecretsManagerCryptoClientFactory.CreateAsync(
            organization, request.OrganizationKeyB64);

        var secret = SecretSeeder.Create(
            organization.Id,
            secretsManagerCryptoClient,
            request.Key,
            request.Value,
            request.Note,
            projectIds);

        // Seeded secrets start with the same initial version the API writes, so seeded data is
        // not a shape that only pre-versioning secrets have. No editor is attributed because the
        // seeder acts as nobody.
        var created = await secretRepository.CreateAsync(secret, null, new SecretVersion
        {
            Value = secret.Value ?? string.Empty,
            VersionDate = secret.RevisionDate
        });

        return new SceneResult<Result>(
            result: new Result
            {
                SecretId = created.Id
            },
            mangleMap: manglerService.GetMangleMap());
    }
}

using System.ComponentModel.DataAnnotations;
using Bit.Core.Repositories;
using Bit.Pam.Enums;
using Bit.Pam.Repositories;
using Bit.Seeder.Extensions;
using Bit.Seeder.Factories;
using Bit.Seeder.Services;

namespace Bit.Seeder.Scenes;

/// <summary>
/// Seeds an active manual PAM target system, rotated by a person out of band. Its sealed data is a placeholder, so
/// the web vault lists it but cannot read its password policy.
/// </summary>
public class OrganizationManualTargetSystemScene(
    IOrganizationRepository organizationRepository,
    IPamTargetSystemRepository targetSystemRepository,
    IManglerService manglerService)
    : IScene<OrganizationManualTargetSystemScene.Request, OrganizationManualTargetSystemScene.Result>
{
    public class Request
    {
        [Required]
        public required Guid OrganizationId { get; set; }
        [Required]
        public required string Name { get; set; }
    }

    public class Result
    {
        public required Guid TargetSystemId { get; init; }
    }

    public async Task<SceneResult<Result>> SeedAsync(Request request)
    {
        await organizationRepository.GetOrganizationOrThrowAsync(request.OrganizationId);

        var target = CredentialRotationSeeder.CreateTargetSystem(
            request.OrganizationId, request.Name, PamTargetSystemMethod.Manual, DateTime.UtcNow);
        await targetSystemRepository.CreateAsync(target);

        return new SceneResult<Result>(
            result: new Result { TargetSystemId = target.Id },
            mangleMap: manglerService.GetMangleMap());
    }
}

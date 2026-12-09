using System.ComponentModel.DataAnnotations;
using Bit.Core.Repositories;
using Bit.Core.Utilities;
using Bit.Seeder.Extensions;
using Bit.Seeder.Factories;
using Bit.Seeder.Services;

namespace Bit.Seeder.Scenes;

public struct OrganizationDomainSceneResult
{
    public Guid OrganizationDomainId { get; init; }
    public string DomainName { get; init; }
}

public class OrganizationDomainScene(
    IOrganizationRepository organizationRepository,
    IOrganizationDomainRepository organizationDomainRepository,
    IManglerService manglerService) : IScene<OrganizationDomainScene.Request, OrganizationDomainSceneResult>
{
    public class Request
    {
        [Required]
        public required Guid OrganizationId { get; set; }
        [Required]
        [DomainNameValidator]
        [MaxLength(255)]
        public required string DomainName { get; set; }
    }

    public async Task<SceneResult<OrganizationDomainSceneResult>> SeedAsync(Request request)
    {
        if (!new DomainNameValidatorAttribute().IsValid(request.DomainName) || request.DomainName.Length > 255)
        {
            throw new ArgumentException($"'{request.DomainName}' is not a valid domain name.");
        }

        var organization = await organizationRepository.GetOrganizationOrThrowAsync(request.OrganizationId);
        if (!organization.UseOrganizationDomains)
        {
            throw new InvalidOperationException(
                $"Organization {request.OrganizationId} does not have UseOrganizationDomains enabled; its members cannot be claimed.");
        }

        var domainName = request.DomainName.ToLowerInvariant();

        var claimedDomains = await organizationDomainRepository.GetClaimedDomainsByDomainNameAsync(domainName);
        if (claimedDomains.Count > 0)
        {
            throw new InvalidOperationException($"Domain {domainName} is already verified by an organization.");
        }

        if (await organizationDomainRepository.GetDomainByOrgIdAndDomainNameAsync(request.OrganizationId, domainName) is not null)
        {
            throw new InvalidOperationException(
                $"Organization {request.OrganizationId} already has the domain {domainName}.");
        }

        var domain = OrganizationDomainSeeder.Create(request.OrganizationId, domainName);
        await organizationDomainRepository.CreateAsync(domain);

        return new SceneResult<OrganizationDomainSceneResult>(
            result: new OrganizationDomainSceneResult
            {
                OrganizationDomainId = domain.Id,
                DomainName = domain.DomainName
            },
            mangleMap: manglerService.GetMangleMap());
    }
}

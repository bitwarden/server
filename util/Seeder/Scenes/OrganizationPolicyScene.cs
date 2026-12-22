using System.ComponentModel.DataAnnotations;
using Bit.Core.AdminConsole.Enums;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.AdminConsole.Utilities;
using Bit.Core.Repositories;
using Bit.Seeder.Extensions;
using Bit.Seeder.Factories;
using Bit.Seeder.Services;

namespace Bit.Seeder.Scenes;

/// <summary>
/// Turns one policy of an existing organization on or off, replacing the policy's row if there is one.
/// Writes the row only: apart from the Single Organization dependency, it does not apply the server's policy
/// rules or side effects.
/// </summary>
public class OrganizationPolicyScene(
    IOrganizationRepository organizationRepository,
    IPolicyRepository policyRepository,
    IManglerService manglerService) : IScene<OrganizationPolicyScene.Request>
{
    public class Request
    {
        [Required]
        public required Guid OrganizationId { get; set; }
        [Required]
        public required PolicyType Type { get; set; }
        [Required]
        public required bool Enabled { get; set; }
        /// <summary>
        /// The policy's settings, with camelCase keys. Unset resets them to the default.
        /// </summary>
        public Dictionary<string, object>? Data { get; set; }
    }

    public async Task<SceneResult> SeedAsync(Request request)
    {
        var organization = await organizationRepository.GetOrganizationOrThrowAsync(request.OrganizationId);
        if (!organization.UsePolicies)
        {
            throw new InvalidOperationException(
                $"Organization {request.OrganizationId} cannot use policies; seed it on a plan that has them (Enterprise) or set Overrides.UsePolicies.");
        }

        var policies = await policyRepository.GetManyByOrganizationIdAsync(organization.Id);
        PolicyRules.EnsureCanSet(request.Type, request.Enabled, policies.ToList());

        var data = PolicyDataValidator.ValidateAndSerialize(request.Data, request.Type);

        var existing = policies.SingleOrDefault(p => p.Type == request.Type);
        if (existing is null)
        {
            await policyRepository.CreateAsync(
                PolicySeeder.Create(organization.Id, request.Type, request.Enabled, data));
        }
        else
        {
            existing.Enabled = request.Enabled;
            existing.Data = data ?? PolicySeeder.DefaultData(request.Type);
            await policyRepository.ReplaceAsync(existing);
        }

        return new SceneResult(mangleMap: manglerService.GetMangleMap());
    }
}

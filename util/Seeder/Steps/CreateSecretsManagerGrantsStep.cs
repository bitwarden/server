using Bit.Seeder.Data.Enums;
using Bit.Seeder.Factories;
using Bit.Seeder.Models;
using Bit.Seeder.Pipeline;

namespace Bit.Seeder.Steps;

/// <summary>
/// Creates the access policies a preset grants to roster members and groups.
/// </summary>
internal sealed class CreateSecretsManagerGrantsStep(List<SeedSecretsManagerGrant> grants) : IStep
{
    public void Execute(SeederContext context)
    {
        var registry = context.Registry;
        var organizationUserIds = registry.UserDigests.ToDictionary(d => d.UserId, d => d.OrgUserId);

        var policies = grants
            .Select(grant => (Grantee: ResolveGrantee(grant), Grantable: ResolveGrantable(grant), grant.Read, grant.Write))
            .Distinct()
            .Select(g => AccessPolicySeeder.Create(
                g.Grantee.Type, g.Grantee.Id, g.Grantable.Type, g.Grantable.Id, g.Read, g.Write));

        context.AccessPolicies.AddRange(policies);

        (GranteeType Type, Guid Id) ResolveGrantee(SeedSecretsManagerGrant grant) => grant switch
        {
            { User: { } user } => (
                GranteeType.OrganizationUser,
                organizationUserIds[registry.UserEmailPrefixToUserId[user]]),
            { Group: { } group } => (GranteeType.Group, registry.FixtureGroupNameToId[group]),
            _ => throw new InvalidOperationException("A Secrets Manager grant names no user or group.")
        };

        (GrantableType Type, Guid Id) ResolveGrantable(SeedSecretsManagerGrant grant) => grant switch
        {
            { Project: { } project } => (GrantableType.Project, registry.ProjectNameToId[project]),
            { MachineAccount: { } machineAccount } => (
                GrantableType.ServiceAccount,
                registry.MachineAccountNameToId[machineAccount]),
            _ => throw new InvalidOperationException("A Secrets Manager grant names no project or machine account.")
        };
    }
}

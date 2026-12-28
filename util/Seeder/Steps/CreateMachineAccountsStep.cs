using Bit.Seeder.Data.Enums;
using Bit.Seeder.Factories;
using Bit.Seeder.Models;
using Bit.Seeder.Pipeline;

namespace Bit.Seeder.Steps;

internal sealed class CreateMachineAccountsStep(string fixtureName) : IStep
{
    public void Execute(SeederContext context)
    {
        var catalog = context.SeedReader.Read<SeedSecretCatalog>($"secrets.{fixtureName}");
        var organizationId = context.RequireOrgId();
        var orgKey = context.RequireOrgKey();

        foreach (var machineAccount in catalog.MachineAccounts ?? [])
        {
            var serviceAccount = ServiceAccountSeeder.Create(organizationId, orgKey, machineAccount.Name);
            context.ServiceAccounts.Add(serviceAccount);
            context.Registry.MachineAccountNameToId.Add(machineAccount.Name, serviceAccount.Id);

            foreach (var accessToken in machineAccount.AccessTokens ?? [])
            {
                var secrets = AccessTokenSecrets.Generate();
                var apiKey = AccessTokenSeeder.Create(orgKey, serviceAccount.Id, accessToken.Name, secrets);
                context.ApiKeys.Add(apiKey);
                context.Registry.AccessTokens.Add(new SeededAccessToken
                {
                    MachineAccount = machineAccount.Name,
                    Name = accessToken.Name,
                    Token = secrets.ToToken(apiKey.Id)
                });
            }

            foreach (var grant in (machineAccount.Grants ?? []).Distinct())
            {
                context.AccessPolicies.Add(AccessPolicySeeder.Create(
                    GranteeType.ServiceAccount,
                    serviceAccount.Id,
                    GrantableType.Project,
                    context.Registry.ProjectNameToId[grant.Project],
                    grant.Read,
                    grant.Write));
            }
        }
    }
}

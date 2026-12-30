using Bit.Seeder.Models;
using Bit.Seeder.Steps;

namespace Bit.Seeder.Pipeline;

internal static class RecipeBuilderSecretsManagerExtensions
{
    extension(RecipeBuilder builder)
    {
        internal RecipeBuilder UseSecrets(string fixture)
        {
            builder.AddStep(_ => CreateSecretsStep.FromFixture(fixture));
            return builder;
        }

        internal RecipeBuilder AddSecrets(int count, int projects)
        {
            if (!builder.HasGenerator)
            {
                throw new InvalidOperationException(
                    "Generated secrets require a generator. Call WithGenerator() first.");
            }

            builder.AddStep(_ => CreateSecretsStep.FromCounts(count, projects));
            return builder;
        }

        internal RecipeBuilder UseMachineAccounts(string fixture)
        {
            builder.AddStep(_ => CreateMachineAccountsStep.FromFixture(fixture));
            return builder;
        }

        internal RecipeBuilder AddMachineAccounts(int count)
        {
            builder.AddStep(_ => CreateMachineAccountsStep.FromCount(count));
            return builder;
        }

        internal RecipeBuilder AddSecretsManagerGrants(List<SeedSecretsManagerGrant> grants)
        {
            builder.AddStep(_ => new CreateSecretsManagerGrantsStep(grants));
            return builder;
        }
    }
}

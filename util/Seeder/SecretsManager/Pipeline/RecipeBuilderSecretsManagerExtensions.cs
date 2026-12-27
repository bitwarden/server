using Bit.Seeder.Pipeline;
using Bit.Seeder.SecretsManager.Steps;

namespace Bit.Seeder.SecretsManager.Pipeline;

/// <summary>
/// Registers Secrets Manager steps on a <see cref="RecipeBuilder"/>: fixture and generated projects and secrets.
/// </summary>
internal static class RecipeBuilderSecretsManagerExtensions
{
    extension(RecipeBuilder builder)
    {
        internal RecipeBuilder UseSecrets(string fixture)
        {
            builder.AddAsyncStep(_ => CreateSecretsStep.FromFixture(fixture));
            return builder;
        }

        internal RecipeBuilder AddSecrets(int count, int projects)
        {
            if (!builder.HasGenerator)
            {
                throw new InvalidOperationException(
                    "Generated secrets require a generator. Call WithGenerator() first.");
            }

            builder.AddAsyncStep(_ => CreateSecretsStep.FromCounts(count, projects));
            return builder;
        }
    }
}

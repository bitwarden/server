using Bit.Core.SecretsManager.Entities;
using Bit.Core.Utilities;
using Bit.Seeder.Models;
using Bit.Seeder.Pipeline;
using Bit.Seeder.SecretsManager.Factories;

namespace Bit.Seeder.SecretsManager.Steps;

internal sealed class CreateSecretsStep : IAsyncStep
{
    private readonly Func<SeederContext, SeedSecretCatalog> _resolveCatalog;

    private CreateSecretsStep(Func<SeederContext, SeedSecretCatalog> resolveCatalog)
    {
        _resolveCatalog = resolveCatalog;
    }

    internal static CreateSecretsStep FromFixture(string fixtureName) =>
        new(context => context.SeedReader.Read<SeedSecretCatalog>($"secrets.{fixtureName}"));

    internal static CreateSecretsStep FromCounts(int count, int projects) =>
        new(context => SecretComposer.Compose(context.RequireGenerator().Seed, count, projects));

    public async Task ExecuteAsync(SeederContext context)
    {
        var catalog = _resolveCatalog(context);
        var organizationId = context.RequireOrgId();
        using var secretsManagerCryptoClient = await SecretsManagerCryptoClientFactory.CreateAsync(
            context.RequireOrganization(), context.RequireOrgKey());
        var projectIds = new Dictionary<string, Guid>();

        foreach (var seedProject in catalog.Projects)
        {
            var project = ProjectSeeder.Create(organizationId, secretsManagerCryptoClient, seedProject.Name);
            projectIds.Add(seedProject.Name, project.Id);
            context.Projects.Add(project);
        }

        foreach (var seedSecret in catalog.Secrets)
        {
            var secret = SecretSeeder.Create(
                organizationId,
                secretsManagerCryptoClient,
                seedSecret.Key,
                seedSecret.Value,
                seedSecret.Note,
                projectIds: null);
            context.Secrets.Add(secret);

            if (seedSecret.Project is not null)
            {
                context.ProjectSecrets.Add((projectIds[seedSecret.Project], secret.Id));
            }

            // The API also saves a first version of each new secret when the SecretsVersioning flag is on.
            context.SecretVersions.Add(new SecretVersion
            {
                Id = CombGuid.Generate(),
                SecretId = secret.Id,
                Value = secret.Value ?? string.Empty,
                VersionDate = secret.RevisionDate
            });
        }
    }
}

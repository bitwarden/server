using Bit.Seeder.Data.Distributions;
using Bit.Seeder.Data.Enums;
using Bit.Seeder.Data.Generators;
using Bit.Seeder.Data.Static;
using Bit.Seeder.Models;
using Bogus;

namespace Bit.Seeder.Factories;

internal static class SecretComposer
{
    private const int _unassignedEveryNthSecret = 20;

    private const double _noteRate = 0.2;

    private const int _maxNoteLines = 3;

    private const int _noService = -1;

    private static readonly SecretKind[] _kinds = Enum.GetValues<SecretKind>();

    internal static SeedSecretCatalog Compose(int seed, int count, int projects)
    {
        var projectNames = Enumerable.Range(0, projects).Select(SecretServices.ProjectName).ToList();
        var usedKeys = new HashSet<(int? Project, string Key)>();
        var secrets = new List<SeedSecret>(count);
        var assigned = 0;

        for (var i = 0; i < count; i++)
        {
            int? project = null;
            var service = _noService;
            var slot = i;
            if (projects > 0 && i % _unassignedEveryNthSecret != _unassignedEveryNthSecret - 1)
            {
                project = assigned % projects;
                service = project.Value / SecretServices.ProjectsPerService;
                slot = assigned / projects;
                assigned++;
            }

            // Seeded by service instead of project so that a service's environments mostly share the same keys.
            var names = new Randomizer(ItemSeedMixer.Mix(ItemSeedMixer.Mix(seed, service), slot));
            var values = new Randomizer(ItemSeedMixer.Mix(seed, i));
            var (key, value) = Generate(KindAt(i, count), names, values);

            secrets.Add(new SeedSecret
            {
                Key = ReserveKey(usedKeys, project, key),
                Value = value,
                Note = values.Bool((float)_noteRate) ? ComposeNote(values) : null,
                Project = project is { } index ? projectNames[index] : null
            });
        }

        return new SeedSecretCatalog
        {
            Projects = projectNames.Select(name => new SeedProject { Name = name }).ToList(),
            Secrets = secrets
        };
    }

    // Each kind goes first once so that a small preset doesn't miss the rare ones.
    private static SecretKind KindAt(int index, int count) =>
        index < _kinds.Length
            ? _kinds[index]
            : SecretKindDistributions.Realistic.Select(index - _kinds.Length, count - _kinds.Length);

    private static (string Key, string Value) Generate(SecretKind kind, Randomizer names, Randomizer values) =>
        kind switch
        {
            SecretKind.ConnectionString => SecretTextGenerator.GenerateConnectionString(names, values),
            SecretKind.ApiToken => SecretTextGenerator.GenerateApiToken(names, values),
            SecretKind.Password => SecretTextGenerator.GeneratePassword(names, values),
            SecretKind.JsonDocument => SecretDocumentGenerator.GenerateJsonDocument(names, values),
            SecretKind.KeyMaterial => SecretDocumentGenerator.GenerateKeyMaterial(names, values),
            SecretKind.SigningKey => SecretTextGenerator.GenerateSigningKey(names, values),
            SecretKind.ConfigFile => SecretDocumentGenerator.GenerateConfigFile(names, values),
            SecretKind.TotpSeed => SecretTextGenerator.GenerateTotpSeed(names, values),
            SecretKind.ConfigValue => SecretTextGenerator.GenerateConfigValue(names, values)
        };

    private static string ReserveKey(HashSet<(int? Project, string Key)> usedKeys, int? project, string key)
    {
        var candidate = key;
        for (var number = 2; !usedKeys.Add((project, candidate)); number++)
        {
            candidate = $"{key}_{number}";
        }

        return candidate;
    }

    private static string ComposeNote(Randomizer values)
    {
        var start = values.Int(0, NoteLines.All.Length - 1);
        var lines = Enumerable.Range(start, values.Int(1, _maxNoteLines))
            .Select(line => NoteLines.All[line % NoteLines.All.Length].Replace("{team}", "platform"));

        return string.Join('\n', lines);
    }
}

using Bit.Seeder.Models;
using Bit.Seeder.Pipeline;
using Bit.Seeder.Services;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Pipeline;

public class PresetLoaderTests
{
    private const string _presetPrefix = "presets.";

    /// <summary>
    /// Leaves out provider presets, which don't use the pipeline.
    /// </summary>
    public static TheoryData<string> PipelinePresetNames() => new(
        new SeedReader().ListAvailable()
            .Where(name => name.StartsWith(_presetPrefix))
            .Select(name => name[_presetPrefix.Length..])
            .Where(name => PresetCatalogService.GetKind(name) != PresetKind.Provider));

    [Theory]
    [MemberData(nameof(PipelinePresetNames))]
    public void EmbeddedPreset_RegistersRecipe(string presetName)
    {
        var services = new ServiceCollection();

        PresetLoader.RegisterRecipe(presetName, new SeedReader(), services);

        Assert.Contains(services, d => d.IsKeyedService && Equals(d.ServiceKey, presetName));
    }
}

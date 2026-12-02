using Bit.IntegrationTestCommon.Factories;
using Xunit;

namespace Bit.SeederApi.IntegrationTest;

public class TestHostSettingsTests
{
    [Fact]
    public async Task SeederApiApplicationFactory_Default_HasTestHostSettings()
    {
        await using var factory = new SeederApiApplicationFactory();

        TestHostSettingsAssert.HasTestHostSettings(factory);
    }

    [Fact]
    public async Task InPlaySeederApiApplicationFactory_Default_HasTestHostSettings()
    {
        await using var factory = new InPlaySeederApiApplicationFactory();

        TestHostSettingsAssert.HasTestHostSettings(factory);
    }
}

using Bit.IntegrationTestCommon.Factories;

namespace Bit.Events.IntegrationTest;

public class TestHostSettingsTests
{
    [Fact]
    public async Task EventsApplicationFactory_Default_HasTestHostSettings()
    {
        await using var factory = new EventsApplicationFactory();

        TestHostSettingsAssert.HasTestHostSettings(factory);
    }
}

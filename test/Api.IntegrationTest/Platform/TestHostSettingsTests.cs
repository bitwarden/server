using Bit.Api.IntegrationTest.Factories;
using Bit.IntegrationTestCommon.Factories;
using Xunit;

namespace Bit.Api.IntegrationTest.Platform;

public class TestHostSettingsTests
{
    [Fact]
    public async Task ApiApplicationFactory_Default_HasTestHostSettings()
    {
        await using var factory = new ApiApplicationFactory();

        TestHostSettingsAssert.HasTestHostSettings(factory);
    }
}

using Bit.IntegrationTestCommon.Factories;
using Bit.Scim.IntegrationTest.Factories;
using Xunit;

namespace Bit.Scim.IntegrationTest;

public class TestHostSettingsTests
{
    [Fact]
    public async Task ScimApplicationFactory_Default_HasTestHostSettings()
    {
        await using var factory = new ScimApplicationFactory();

        TestHostSettingsAssert.HasTestHostSettings(factory);
    }
}

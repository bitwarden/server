using Bit.IntegrationTestCommon.Factories;
using Xunit;

namespace Bit.Identity.IntegrationTest;

public class TestHostSettingsTests
{
    [Fact]
    public async Task IdentityApplicationFactory_Default_HasTestHostSettings()
    {
        await using var factory = new IdentityApplicationFactory();

        TestHostSettingsAssert.HasTestHostSettings(factory);
    }
}

using Bit.IntegrationTestCommon.Factories;
using Bit.Sso.IntegrationTest.Helpers;
using Xunit;

namespace Bit.Sso.IntegrationTest;

public class TestHostSettingsTests
{
    [Fact]
    public async Task SsoApplicationFactory_Default_HasTestHostSettings()
    {
        await using var factory = new SsoApplicationFactory();

        TestHostSettingsAssert.HasTestHostSettings(factory);
    }
}

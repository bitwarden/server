using Bit.Seeder.SecretsManager.Data;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.SecretsManager.Data;

public class SecretServicesTests
{
    [Theory]
    [InlineData(1, "payments-api (staging)")]
    [InlineData(47, "build-agents (development)")]
    [InlineData(48, "payments-api-2 (production)")]
    public void ProjectName_Index_NamesServiceEnvironmentAndPass(int projectIndex, string expected) =>
        Assert.Equal(expected, SecretServices.ProjectName(projectIndex));
}

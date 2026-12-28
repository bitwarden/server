using Bit.Seeder.Data.Static;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Data;

public class SecretServicesTests
{
    [Theory]
    [InlineData(1, "payments-api (staging)")]
    [InlineData(47, "build-agents (development)")]
    [InlineData(48, "payments-api-2 (production)")]
    public void ProjectName_Index_NamesServiceEnvironmentAndPass(int projectIndex, string expected) =>
        Assert.Equal(expected, SecretServices.ProjectName(projectIndex));

    [Theory]
    [InlineData(1, "payments-api-staging")]
    [InlineData(48, "payments-api-2-production")]
    public void MachineAccountName_Index_NamesServicePassAndEnvironment(int machineAccountIndex, string expected) =>
        Assert.Equal(expected, SecretServices.MachineAccountName(machineAccountIndex));
}

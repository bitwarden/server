using Bit.SeederUtility.Commands;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Cli;

public class ProviderArgsTests
{
    [Fact]
    public void Validate_DomainNotUnderExample_Throws()
    {
        var args = new ProviderArgs { Name = "Acme MSP", Domain = "acme-msp.com" };

        var ex = Assert.Throws<ArgumentException>(args.Validate);
        Assert.Contains("must end with '.example'", ex.Message);
    }

    [Fact]
    public void ToOptions_WithoutSeatOptions_BothMinimumsAreTen()
    {
        var options = new ProviderArgs { Name = "Acme MSP", Domain = "acme-msp.example" }.ToOptions();

        Assert.Equal((10, 10), (options.TeamsSeatMinimum, options.EnterpriseSeatMinimum));
    }
}

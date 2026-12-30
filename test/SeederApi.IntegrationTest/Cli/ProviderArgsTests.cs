using Bit.SeederUtility.Commands;
using CommandDotNet;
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

    [Fact]
    public void ToOptions_WithoutClientsOnCommandLine_IsZero()
    {
        var exitCode = new AppRunner<CapturingCommand>().Run("--name", "Acme MSP", "--domain", "acme-msp.example");

        Assert.Equal(0, exitCode);
        Assert.Equal(0, CapturingCommand.Args!.ToOptions().Clients);
    }

    /// <summary>
    /// Keeps the arguments CommandDotNet parsed, without seeding.
    /// </summary>
    private class CapturingCommand
    {
        public static ProviderArgs? Args { get; private set; }

        [DefaultCommand]
        public void Execute(ProviderArgs args) => Args = args;
    }
}

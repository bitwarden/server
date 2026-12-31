using Bit.SeederUtility.Commands;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Cli;

public class ProviderArgsTests
{
    public static TheoryData<SeatOptionCase> SeatOptionsWithoutPlan() => new()
    {
        new() { Type = "business-unit", TeamsSeats = 25, Expected = "--teams-seats applies only to --type msp" }
    };

    [Theory]
    [MemberData(nameof(SeatOptionsWithoutPlan))]
    public void Validate_SeatOptionForPlanTheTypeLacks_Throws(SeatOptionCase seatOption)
    {
        var args = new ProviderArgs
        {
            Name = "Acme",
            Domain = "acme.example",
            Type = seatOption.Type,
            TeamsSeats = seatOption.TeamsSeats
        };

        var ex = Assert.Throws<ArgumentException>(args.Validate);
        Assert.Contains(seatOption.Expected, ex.Message);
    }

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

    public sealed record SeatOptionCase
    {
        public required string Type { get; init; }
        public int? TeamsSeats { get; init; }
        public required string Expected { get; init; }
    }
}

using Bit.Core.Billing.Enums;
using Bit.Seeder.Factories;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Factories;

public class PlanFeaturesTests
{
    public static TheoryData<SecretsManagerRequest> RequestsOutsideLimits() => new()
    {
        new() { PlanType = PlanType.FamiliesAnnually, Expected = "has no Secrets Manager" },
        new() { SmSeats = 11, Expected = "can't exceed the organization's 10 seats" },
        new() { Seats = 20, OccupiedSeats = 20, SmSeats = 19, Expected = "fewer than the 20 members" },
        new() { MachineAccountLimit = 49, Expected = "below the EnterpriseAnnually plan's base of 50" },
        new() { PlanType = PlanType.Free, Seats = 5, SmSeats = 5, Expected = "fixed limits of 2 Secrets Manager seats" },
        new() { PlanType = PlanType.Free, Seats = 2, MachineAccountLimit = 100, Expected = "fixed limits of 2 Secrets Manager seats" }
    };

    [Theory]
    [MemberData(nameof(RequestsOutsideLimits))]
    public void ValidateSecretsManagerSubscription_RequestOutsideLimits_Throws(SecretsManagerRequest request)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => PlanFeatures.ValidateSecretsManagerSubscription(
            "Organization 'Acme'",
            request.PlanType,
            request.Seats,
            request.OccupiedSeats,
            request.SmSeats,
            request.MachineAccountLimit));

        Assert.Contains(request.Expected, ex.Message);
    }

    [Fact]
    public void ResolveMachineAccountLimit_NoLimitGiven_IsThePlansBase() =>
        Assert.Equal(50, PlanFeatures.ResolveMachineAccountLimit(PlanType.EnterpriseAnnually, null));

    public sealed record SecretsManagerRequest
    {
        public PlanType PlanType { get; init; } = PlanType.EnterpriseAnnually;
        public int Seats { get; init; } = 10;
        public int OccupiedSeats { get; init; } = 1;
        public int? SmSeats { get; init; }
        public int? MachineAccountLimit { get; init; }
        public required string Expected { get; init; }
    }
}

using System.Text.Json.Nodes;
using Bit.Core.AdminConsole.Enums;
using Bit.Core.AdminConsole.Models.Data.Organizations.Policies;
using Bit.Core.Utilities;
using Bit.Seeder.Data.Enums;
using Bit.Seeder.Options;
using Bit.SeederUtility.Commands;
using CommandDotNet;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Cli;

public class OrganizationArgsTests
{
    [Theory]
    [InlineData("noatsign.example")]
    [InlineData("just-text")]
    public void Validate_OwnerEmailWithoutAtSign_Throws(string badEmail)
    {
        var args = BaseArgs();
        args.OwnerEmail = badEmail;
        var ex = Assert.Throws<ArgumentException>(args.Validate);
        Assert.Contains("--owner-email", ex.Message);
    }

    [Theory]
    [InlineData("ok@example.com")]
    [InlineData(null)]
    [InlineData("")]
    public void Validate_OwnerEmailValidOrEmpty_Passes(string? email)
    {
        var args = BaseArgs();
        args.OwnerEmail = email;
        args.Validate();
    }

    [Fact]
    public void ToOptions_PropagatesOwnerEmail()
    {
        var args = BaseArgs();
        args.OwnerEmail = "specific@bw.example";
        var options = args.ToOptions();
        Assert.Equal("specific@bw.example", options.OwnerEmail);
    }

    [Fact]
    public void ToOptions_NullOwnerEmail_StaysNull()
    {
        var args = BaseArgs();
        args.OwnerEmail = null;
        var options = args.ToOptions();
        Assert.Null(options.OwnerEmail);
    }

    [Fact]
    public void Validate_StripeBillingOnFreePlan_Throws()
    {
        var args = BaseArgs();
        args.PlanType = "free";
        args.StripeBilling = true;

        var ex = Assert.Throws<ArgumentException>(args.Validate);
        Assert.Contains("Free plan", ex.Message);
    }

    [Fact]
    public void Validate_StripeBillingOnPaidPlan_Passes()
    {
        var args = BaseArgs();
        args.PlanType = "teams-monthly";
        args.StripeBilling = true;

        args.Validate();
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, 7)]
    [InlineData(true, 7)]
    public void Validate_TrialFlagsWithoutStripeBilling_Throws(bool skipTrial, int? trialDays)
    {
        var args = BaseArgs();
        args.SkipTrial = skipTrial;
        args.TrialDays = trialDays;

        var ex = Assert.Throws<ArgumentException>(args.Validate);
        Assert.Contains("--stripe-billing", ex.Message);
    }

    [Fact]
    public void Validate_SkipTrialAndTrialDaysTogether_Throws()
    {
        var args = BaseArgs();
        args.StripeBilling = true;
        args.SkipTrial = true;
        args.TrialDays = 7;

        var ex = Assert.Throws<ArgumentException>(args.Validate);
        Assert.Contains("mutually exclusive", ex.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(31)]
    public void Validate_TrialDaysOutOfRange_Throws(int trialDays)
    {
        var args = BaseArgs();
        args.StripeBilling = true;
        args.TrialDays = trialDays;

        var ex = Assert.Throws<ArgumentException>(args.Validate);
        Assert.Contains("between 1 and 30", ex.Message);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(30)]
    public void Validate_TrialDaysAtRangeBoundaries_Passes(int trialDays)
    {
        var args = BaseArgs();
        args.StripeBilling = true;
        args.TrialDays = trialDays;

        args.Validate();
    }

    [Fact]
    public void ToOptions_WithoutStripeBilling_LeavesBillingNull()
    {
        // The zero-Stripe-calls default: null is what every seeding path reads as "no billing".
        Assert.Null(BaseArgs().ToOptions().StripeBilling);
    }

    [Fact]
    public void ToOptions_StripeBillingDefaults_ThirtyDayTrial()
    {
        var args = BaseArgs();
        args.StripeBilling = true;

        var billing = args.ToOptions().StripeBilling;

        Assert.NotNull(billing);
        Assert.False(billing.SkipTrial);
        Assert.Equal(30, billing.TrialDays);
    }

    [Fact]
    public void ToOptions_StripeBillingWithTrialDays_MapsTheValue()
    {
        var args = BaseArgs();
        args.StripeBilling = true;
        args.TrialDays = 14;

        var billing = args.ToOptions().StripeBilling;

        Assert.NotNull(billing);
        Assert.Equal(14, billing.TrialDays);
    }

    [Fact]
    public void ToOptions_SkipTrial_MapsTheFlag()
    {
        var args = BaseArgs();
        args.StripeBilling = true;
        args.SkipTrial = true;

        var billing = args.ToOptions().StripeBilling;

        Assert.NotNull(billing);
        Assert.True(billing.SkipTrial);
    }

    [Fact]
    public void ToOptions_StripeBillingDefaults_VisaAtTheUsAddress()
    {
        var args = BaseArgs();
        args.StripeBilling = true;

        var billing = args.ToOptions().StripeBilling;

        Assert.NotNull(billing);
        Assert.Equal(new StripeBillingProfile(), billing.Profile);
    }

    [Theory]
    [InlineData("visa", null)]
    [InlineData(null, "de")]
    public void Validate_CardOrAddressWithoutStripeBilling_Throws(string? card, string? address)
    {
        var args = BaseArgs();
        args.StripeCard = card;
        args.StripeAddress = address;

        var ex = Assert.Throws<ArgumentException>(args.Validate);
        Assert.Contains("--stripe-billing", ex.Message);
    }

    [Theory]
    [InlineData("bogus", null)]
    [InlineData(null, "bogus")]
    public void Validate_UnknownCardOrAddress_Throws(string? card, string? address)
    {
        var args = BaseArgs();
        args.StripeBilling = true;
        args.StripeCard = card;
        args.StripeAddress = address;

        var ex = Assert.Throws<ArgumentException>(args.Validate);
        Assert.Contains("'bogus'", ex.Message);
    }

    [Fact]
    public void ToOptions_CardAndAddress_MapIntoTheProfile()
    {
        var args = BaseArgs();
        args.StripeBilling = true;
        args.StripeCard = "fails-on-charge";
        args.StripeAddress = "de-vat";

        var billing = args.ToOptions().StripeBilling;

        Assert.NotNull(billing);
        Assert.Equal(
            new StripeBillingProfile { Card = StripeTestCard.FailsOnCharge, Address = StripeTestAddress.GermanyWithVatId },
            billing.Profile);
    }

    [Fact]
    public void ToOptions_UsePam_MapsToOverrides()
    {
        var args = BaseArgs();
        args.UsePam = true;

        Assert.True(args.ToOptions().Overrides?.UsePam);
    }

    [Fact]
    public void ToOptions_UsePamUnset_LeavesOverrideNull()
    {
        // Null means "leave the plan default alone" rather than explicitly turning PAM off.
        Assert.Null(BaseArgs().ToOptions().Overrides?.UsePam);
    }

    [Fact]
    public void ToOptions_Policies_MapsNamesAndData()
    {
        var args = ArgsWithPolicies("resetPassword={\"autoEnrollEnabled\": true}", "singleOrg");

        args.Validate();

        var policies = args.ToOptions().Policies;
        Assert.Equal([PolicyType.ResetPassword, PolicyType.SingleOrg], policies.Select(p => p.Type));
        Assert.All(policies, p => Assert.True(p.Enabled));
        Assert.True(CoreHelpers.LoadClassFromJsonData<ResetPasswordDataModel>(policies[0].Data).AutoEnrollEnabled);
        Assert.Null(policies[1].Data);
    }

    [Fact]
    public void ToOptions_PolicyDataWithEqualsAndCommasFromCommandLine_StaysWhole()
    {
        var exitCode = new AppRunner<CapturingCommand>().Run(
            "-n", "Org", "-d", "demo.example", "-u", "1",
            "--policy", "masterPassword={\"minLength\":14,\"note\":\"a=b,c\"}",
            "--policy", "singleOrg");

        Assert.Equal(0, exitCode);
        var policies = CapturingCommand.Args!.ToOptions().Policies;
        Assert.Equal([PolicyType.MasterPassword, PolicyType.SingleOrg], policies.Select(p => p.Type));
        var data = JsonNode.Parse(policies[0].Data!)!;
        Assert.Equal(14, (int)data["minLength"]!);
        Assert.Equal("a=b,c", (string)data["note"]!);
    }

    [Fact]
    public void ToOptions_NoPolicies_IsEmpty() => Assert.Empty(BaseArgs().ToOptions().Policies);

    [Theory]
    [InlineData("require2fa", "require2fa")]
    [InlineData("3", "'3'")]
    [InlineData("masterPassword=", "MasterPassword settings must be a JSON object")]
    [InlineData("masterPassword={oops", "MasterPassword settings must be a JSON object")]
    [InlineData("masterPassword=[1]", "MasterPassword settings must be a JSON object")]
    [InlineData("masterPassword=null", "MasterPassword settings must be a JSON object")]
    [InlineData("masterPassword={\"minLength\":5}", "MasterPassword has invalid settings")]
    [InlineData("requireSso", "RequireSso requires the SingleOrg policy")]
    public void Validate_InvalidPolicy_Throws(string policy, string expected)
    {
        var ex = Assert.Throws<ArgumentException>(ArgsWithPolicies(policy).Validate);

        Assert.Contains("--policy", ex.Message);
        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public void Validate_RepeatedPolicy_Throws()
    {
        var ex = Assert.Throws<ArgumentException>(ArgsWithPolicies("singleOrg", "SingleOrg").Validate);

        Assert.Contains("more than once", ex.Message);
    }

    [Fact]
    public void Validate_PolicyOnPlanWithoutPolicies_Passes()
    {
        var args = ArgsWithPolicies("singleOrg");
        args.PlanType = "teams-annually";

        args.Validate();
    }

    private static OrganizationArgs ArgsWithPolicies(params string[] policies)
    {
        var args = BaseArgs();
        args.Policies = [.. policies];
        return args;
    }

    [Theory]
    [InlineData(10, null)]
    [InlineData(null, 60)]
    public void Validate_SmFlagsWithoutSecretsManager_Throws(int? smSeats, int? machineAccountLimit)
    {
        var args = BaseArgs();
        args.SmSeats = smSeats;
        args.SmMachineAccountLimit = machineAccountLimit;

        var ex = Assert.Throws<ArgumentException>(args.Validate);
        Assert.Contains("--use-sm", ex.Message);
    }

    [Fact]
    public void Validate_SmCountsWithoutSecretsManager_ThrowsNamingEachFlag()
    {
        var args = BaseArgs();
        args.SmProjects = 5;
        args.SmSecrets = 40;
        args.SmMachineAccounts = 3;

        var ex = Assert.Throws<ArgumentException>(args.Validate);
        Assert.Contains("can use --sm-projects, --sm-secrets, --sm-machine-accounts. Add --use-sm", ex.Message);
    }

    [Fact]
    public void ToOptions_SecretsManagerFlags_EachReachItsOwnOption()
    {
        var args = BaseArgs();
        args.UseSecretsManager = true;
        args.SmSeats = 7;
        args.SmMachineAccountLimit = 60;
        args.SmProjects = 5;
        args.SmSecrets = 40;
        args.SmMachineAccounts = 3;

        var options = args.ToOptions();

        Assert.Equal((5, 40, 3), (options.Projects, options.Secrets, options.MachineAccounts));
        Assert.Equal(
            new SecretsManagerOptions { Seats = 7, MachineAccountLimit = 60 },
            options.Overrides?.SecretsManager);
    }

    /// <summary>
    /// Keeps the arguments CommandDotNet parsed, without seeding.
    /// </summary>
    private class CapturingCommand
    {
        public static OrganizationArgs? Args { get; private set; }

        [DefaultCommand]
        public void Execute(OrganizationArgs args) => Args = args;
    }

    private static OrganizationArgs BaseArgs() => new()
    {
        Name = "Org",
        Domain = "demo.example",
        Users = 1,
        PlanType = "enterprise-annually",
        KdfIterations = 5_000,
    };
}

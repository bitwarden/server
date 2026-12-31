using Bit.Core.AdminConsole.Enums;
using Bit.Core.AdminConsole.Models.Data.Organizations.Policies;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies.PolicyRequirements;
using Bit.Core.Test.AdminConsole.AutoFixture;
using Bit.Core.Tools.Enums;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Xunit;

namespace Bit.Core.Test.AdminConsole.OrganizationFeatures.Policies.PolicyRequirements;

[SutProviderCustomize]
public class SendControlsPolicyRequirementFactoryTests
{
    [Theory, BitAutoData]
    public void DisableSend_IsFalse_IfNoPolicies(SutProvider<SendControlsPolicyRequirementFactory> sutProvider)
    {
        var actual = sutProvider.Sut.Create([]);

        Assert.False(actual.DisableSend);
    }

    [Theory, BitAutoData]
    public void DisableSend_IsFalse_WhenNotConfigured(
        [PolicyDetails(PolicyType.SendControls)] PolicyDetails[] policies,
        SutProvider<SendControlsPolicyRequirementFactory> sutProvider)
    {
        foreach (var policy in policies)
        {
            policy.SetDataModel(new SendControlsPolicyData { DisableSend = false, DisableHideEmail = false });
        }

        var actual = sutProvider.Sut.Create(policies);

        Assert.False(actual.DisableSend);
    }

    [Theory, BitAutoData]
    public void DisableSend_IsTrue_IfAnyPolicyHasDisableSend(
        [PolicyDetails(PolicyType.SendControls)] PolicyDetails[] policies,
        SutProvider<SendControlsPolicyRequirementFactory> sutProvider)
    {
        policies[0].SetDataModel(new SendControlsPolicyData { DisableSend = true, DisableHideEmail = false });
        policies[1].SetDataModel(new SendControlsPolicyData { DisableSend = false, DisableHideEmail = false });

        var actual = sutProvider.Sut.Create(policies);

        Assert.True(actual.DisableSend);
    }

    [Theory, BitAutoData]
    public void DisableHideEmail_IsFalse_IfNoPolicies(SutProvider<SendControlsPolicyRequirementFactory> sutProvider)
    {
        var actual = sutProvider.Sut.Create([]);

        Assert.False(actual.DisableHideEmail);
    }

    [Theory, BitAutoData]
    public void DisableHideEmail_IsFalse_WhenNotConfigured(
        [PolicyDetails(PolicyType.SendControls)] PolicyDetails[] policies,
        SutProvider<SendControlsPolicyRequirementFactory> sutProvider)
    {
        foreach (var policy in policies)
        {
            policy.SetDataModel(new SendControlsPolicyData { DisableSend = false, DisableHideEmail = false });
        }

        var actual = sutProvider.Sut.Create(policies);

        Assert.False(actual.DisableHideEmail);
    }

    [Theory, BitAutoData]
    public void DisableHideEmail_IsTrue_IfAnyPolicyHasDisableHideEmail(
        [PolicyDetails(PolicyType.SendControls)] PolicyDetails[] policies,
        SutProvider<SendControlsPolicyRequirementFactory> sutProvider)
    {
        policies[0].SetDataModel(new SendControlsPolicyData { DisableSend = false, DisableHideEmail = true });
        policies[1].SetDataModel(new SendControlsPolicyData { DisableSend = false, DisableHideEmail = false });

        var actual = sutProvider.Sut.Create(policies);

        Assert.True(actual.DisableHideEmail);
    }

    [Theory, BitAutoData]
    public void BothFields_AreOrAggregatedAcrossMultiplePolicies(
        [PolicyDetails(PolicyType.SendControls)] PolicyDetails[] policies,
        SutProvider<SendControlsPolicyRequirementFactory> sutProvider)
    {
        policies[0].SetDataModel(new SendControlsPolicyData { DisableSend = true, DisableHideEmail = false });
        policies[1].SetDataModel(new SendControlsPolicyData { DisableSend = false, DisableHideEmail = true });

        var actual = sutProvider.Sut.Create(policies);

        Assert.True(actual.DisableSend);
        Assert.True(actual.DisableHideEmail);
    }

    [Theory, BitAutoData]
    public void WhoCanAccess_IsNull_IfNoPolicies(SutProvider<SendControlsPolicyRequirementFactory> sutProvider)
    {
        var actual = sutProvider.Sut.Create([]);

        Assert.Null(actual.WhoCanAccess);
    }

    [Theory, BitAutoData]
    public void WhoCanAccess_IsNull_WhenNoPolicySpecifiesIt(
        [PolicyDetails(PolicyType.SendControls)] PolicyDetails[] policies,
        SutProvider<SendControlsPolicyRequirementFactory> sutProvider)
    {
        foreach (var policy in policies)
        {
            policy.SetDataModel(new SendControlsPolicyData { DisableSend = false });
        }

        var actual = sutProvider.Sut.Create(policies);

        Assert.Null(actual.WhoCanAccess);
    }

    [Theory]
    [BitAutoData(SendWhoCanAccessType.Any)]
    [BitAutoData(SendWhoCanAccessType.PasswordProtected)]
    [BitAutoData(SendWhoCanAccessType.SpecificPeople)]
    public void WhoCanAccess_UsesValue_FromSinglePolicy(
        SendWhoCanAccessType whoCanAccess,
        [PolicyDetails(PolicyType.SendControls)] PolicyDetails policy,
        SutProvider<SendControlsPolicyRequirementFactory> sutProvider)
    {
        policy.SetDataModel(new SendControlsPolicyData { WhoCanAccess = whoCanAccess });

        var actual = sutProvider.Sut.Create([policy]);

        Assert.Equal(whoCanAccess, actual.WhoCanAccess);
    }

    [Theory]
    [BitAutoData(SendWhoCanAccessType.Any, SendWhoCanAccessType.PasswordProtected, SendWhoCanAccessType.PasswordProtected, false)]
    [BitAutoData(SendWhoCanAccessType.Any, SendWhoCanAccessType.PasswordProtected, SendWhoCanAccessType.PasswordProtected, true)]
    [BitAutoData(SendWhoCanAccessType.Any, SendWhoCanAccessType.SpecificPeople, SendWhoCanAccessType.SpecificPeople, false)]
    [BitAutoData(SendWhoCanAccessType.Any, SendWhoCanAccessType.SpecificPeople, SendWhoCanAccessType.SpecificPeople, true)]
    [BitAutoData(SendWhoCanAccessType.PasswordProtected, SendWhoCanAccessType.SpecificPeople, SendWhoCanAccessType.SpecificPeople, false)]
    [BitAutoData(SendWhoCanAccessType.PasswordProtected, SendWhoCanAccessType.SpecificPeople, SendWhoCanAccessType.SpecificPeople, true)]
    [BitAutoData(SendWhoCanAccessType.Any, SendWhoCanAccessType.Any, SendWhoCanAccessType.Any, false)]
    public void WhoCanAccess_IsMostRestrictive_AcrossMultiplePolicies(
        SendWhoCanAccessType first,
        SendWhoCanAccessType second,
        SendWhoCanAccessType expected,
        bool reverseOrder,
        [PolicyDetails(PolicyType.SendControls)] PolicyDetails policy1,
        [PolicyDetails(PolicyType.SendControls)] PolicyDetails policy2,
        SutProvider<SendControlsPolicyRequirementFactory> sutProvider)
    {
        policy1.SetDataModel(new SendControlsPolicyData { WhoCanAccess = first });
        policy2.SetDataModel(new SendControlsPolicyData { WhoCanAccess = second });

        var actual = sutProvider.Sut.Create(InOrder(reverseOrder, policy1, policy2));

        Assert.Equal(expected, actual.WhoCanAccess);
    }

    [Theory]
    [BitAutoData(false)]
    [BitAutoData(true)]
    public void WhoCanAccess_IgnoresPoliciesThatDoNotSpecifyIt(
        bool reverseOrder,
        [PolicyDetails(PolicyType.SendControls)] PolicyDetails specifying,
        [PolicyDetails(PolicyType.SendControls)] PolicyDetails notSpecifying,
        [PolicyDetails(PolicyType.SendControls)] PolicyDetails missingData,
        SutProvider<SendControlsPolicyRequirementFactory> sutProvider)
    {
        specifying.SetDataModel(new SendControlsPolicyData { WhoCanAccess = SendWhoCanAccessType.PasswordProtected });
        notSpecifying.SetDataModel(new SendControlsPolicyData { DisableHideEmail = true });
        missingData.PolicyData = null;

        var actual = sutProvider.Sut.Create(InOrder(reverseOrder, specifying, notSpecifying, missingData));

        Assert.Equal(SendWhoCanAccessType.PasswordProtected, actual.WhoCanAccess);
    }

    [Theory, BitAutoData]
    public void AllowedDomains_IsNull_IfNoPolicies(SutProvider<SendControlsPolicyRequirementFactory> sutProvider)
    {
        var actual = sutProvider.Sut.Create([]);

        Assert.Null(actual.AllowedDomains);
    }

    [Theory, BitAutoData]
    public void AllowedDomains_IsNull_WhenNoPolicySpecifiesIt(
        [PolicyDetails(PolicyType.SendControls)] PolicyDetails[] policies,
        SutProvider<SendControlsPolicyRequirementFactory> sutProvider)
    {
        policies[0].SetDataModel(new SendControlsPolicyData { AllowedDomains = null });
        policies[1].SetDataModel(new SendControlsPolicyData { AllowedDomains = " , " });
        policies[2].PolicyData = null;

        var actual = sutProvider.Sut.Create(policies);

        Assert.Null(actual.AllowedDomains);
    }

    [Theory, BitAutoData]
    public void AllowedDomains_NormalizesValue_FromSinglePolicy(
        [PolicyDetails(PolicyType.SendControls)] PolicyDetails policy,
        SutProvider<SendControlsPolicyRequirementFactory> sutProvider)
    {
        policy.SetDataModel(new SendControlsPolicyData { AllowedDomains = " Example.com,,bitwarden.com " });

        var actual = sutProvider.Sut.Create([policy]);

        Assert.Equal("bitwarden.com, example.com", actual.AllowedDomains);
    }

    [Theory]
    [BitAutoData(false)]
    [BitAutoData(true)]
    public void AllowedDomains_IsUnionOfAllPolicies_DeduplicatedCaseInsensitively(
        bool reverseOrder,
        [PolicyDetails(PolicyType.SendControls)] PolicyDetails policy1,
        [PolicyDetails(PolicyType.SendControls)] PolicyDetails policy2,
        SutProvider<SendControlsPolicyRequirementFactory> sutProvider)
    {
        policy1.SetDataModel(new SendControlsPolicyData
        {
            WhoCanAccess = SendWhoCanAccessType.SpecificPeople,
            AllowedDomains = "example.com, Bitwarden.com",
        });
        policy2.SetDataModel(new SendControlsPolicyData
        {
            WhoCanAccess = SendWhoCanAccessType.PasswordProtected,
            AllowedDomains = "BITWARDEN.COM,contoso.com,example.com",
        });

        var actual = sutProvider.Sut.Create(InOrder(reverseOrder, policy1, policy2));

        Assert.Equal("bitwarden.com, contoso.com, example.com", actual.AllowedDomains);
    }

    [Theory]
    [BitAutoData(false)]
    [BitAutoData(true)]
    public void AllowedDomains_IgnoresPoliciesThatDoNotSpecifyIt(
        bool reverseOrder,
        [PolicyDetails(PolicyType.SendControls)] PolicyDetails specifying,
        [PolicyDetails(PolicyType.SendControls)] PolicyDetails notSpecifying,
        [PolicyDetails(PolicyType.SendControls)] PolicyDetails missingData,
        SutProvider<SendControlsPolicyRequirementFactory> sutProvider)
    {
        specifying.SetDataModel(new SendControlsPolicyData { AllowedDomains = "example.com" });
        notSpecifying.SetDataModel(new SendControlsPolicyData { WhoCanAccess = SendWhoCanAccessType.SpecificPeople });
        missingData.PolicyData = null;

        var actual = sutProvider.Sut.Create(InOrder(reverseOrder, specifying, notSpecifying, missingData));

        Assert.Equal("example.com", actual.AllowedDomains);
    }

    [Theory, BitAutoData]
    public void DeletionHours_IsNull_IfNoPolicies(SutProvider<SendControlsPolicyRequirementFactory> sutProvider)
    {
        var actual = sutProvider.Sut.Create([]);

        Assert.Null(actual.DeletionHours);
    }

    [Theory, BitAutoData]
    public void DeletionHours_IsNull_WhenNoPolicySpecifiesIt(
        [PolicyDetails(PolicyType.SendControls)] PolicyDetails[] policies,
        SutProvider<SendControlsPolicyRequirementFactory> sutProvider)
    {
        policies[0].SetDataModel(new SendControlsPolicyData { DisableSend = false });
        policies[1].PolicyData = null;

        var actual = sutProvider.Sut.Create(policies);

        Assert.Null(actual.DeletionHours);
    }

    [Theory, BitAutoData]
    public void DeletionHours_UsesValue_FromSinglePolicy(
        [PolicyDetails(PolicyType.SendControls)] PolicyDetails policy,
        SutProvider<SendControlsPolicyRequirementFactory> sutProvider)
    {
        policy.SetDataModel(new SendControlsPolicyData { DeletionHours = 48 });

        var actual = sutProvider.Sut.Create([policy]);

        Assert.Equal(48, actual.DeletionHours);
    }

    [Theory]
    [BitAutoData(false)]
    [BitAutoData(true)]
    public void DeletionHours_IsMinimum_AcrossMultiplePolicies(
        bool reverseOrder,
        [PolicyDetails(PolicyType.SendControls)] PolicyDetails longer,
        [PolicyDetails(PolicyType.SendControls)] PolicyDetails shorter,
        [PolicyDetails(PolicyType.SendControls)] PolicyDetails notSpecifying,
        SutProvider<SendControlsPolicyRequirementFactory> sutProvider)
    {
        longer.SetDataModel(new SendControlsPolicyData { DeletionHours = 168 });
        shorter.SetDataModel(new SendControlsPolicyData { DeletionHours = 24 });
        notSpecifying.PolicyData = null;

        var actual = sutProvider.Sut.Create(InOrder(reverseOrder, longer, notSpecifying, shorter));

        Assert.Equal(24, actual.DeletionHours);
    }

    [Theory, BitAutoData]
    public void AllowedSendTypes_IsNull_IfNoPolicies(SutProvider<SendControlsPolicyRequirementFactory> sutProvider)
    {
        var actual = sutProvider.Sut.Create([]);

        Assert.Null(actual.AllowedSendTypes);
        Assert.False(actual.DisableSend);
    }

    [Theory, BitAutoData]
    public void AllowedSendTypes_IsNull_WhenNoPolicyRestrictsSendTypes(
        [PolicyDetails(PolicyType.SendControls)] PolicyDetails[] policies,
        SutProvider<SendControlsPolicyRequirementFactory> sutProvider)
    {
        foreach (var policy in policies)
        {
            policy.SetDataModel(new SendControlsPolicyData { AllowedSendTypes = null });
        }

        var actual = sutProvider.Sut.Create(policies);

        Assert.Null(actual.AllowedSendTypes);
        Assert.False(actual.DisableSend);
    }

    [Theory, BitAutoData]
    public void AllowedSendTypes_UsesSinglePolicyRestriction(
        [PolicyDetails(PolicyType.SendControls)] PolicyDetails policy,
        SutProvider<SendControlsPolicyRequirementFactory> sutProvider)
    {
        policy.SetDataModel(new SendControlsPolicyData { AllowedSendTypes = [SendType.File, SendType.Text] });

        var actual = sutProvider.Sut.Create([policy]);

        Assert.Equal([SendType.Text, SendType.File], actual.AllowedSendTypes);
        Assert.False(actual.DisableSend);
    }

    [Theory]
    [BitAutoData(true)]
    [BitAutoData(false)]
    public void AllowedSendTypes_IgnoresUnrestrictedPolicy_RegardlessOfOrder(
        bool restrictedFirst,
        [PolicyDetails(PolicyType.SendControls)] PolicyDetails restricted,
        [PolicyDetails(PolicyType.SendControls)] PolicyDetails unrestricted,
        SutProvider<SendControlsPolicyRequirementFactory> sutProvider)
    {
        restricted.SetDataModel(new SendControlsPolicyData { AllowedSendTypes = [SendType.Text] });
        unrestricted.SetDataModel(new SendControlsPolicyData { AllowedSendTypes = null });
        PolicyDetails[] policies = restrictedFirst ? [restricted, unrestricted] : [unrestricted, restricted];

        var actual = sutProvider.Sut.Create(policies);

        Assert.Equal([SendType.Text], actual.AllowedSendTypes);
        Assert.False(actual.DisableSend);
    }

    [Theory]
    [BitAutoData(true)]
    [BitAutoData(false)]
    public void AllowedSendTypes_IgnoresPolicyWithoutData_RegardlessOfOrder(
        bool restrictedFirst,
        [PolicyDetails(PolicyType.SendControls)] PolicyDetails restricted,
        [PolicyDetails(PolicyType.SendControls)] PolicyDetails withoutData,
        SutProvider<SendControlsPolicyRequirementFactory> sutProvider)
    {
        restricted.SetDataModel(new SendControlsPolicyData { AllowedSendTypes = [SendType.Item] });
        withoutData.PolicyData = null;
        PolicyDetails[] policies = restrictedFirst ? [restricted, withoutData] : [withoutData, restricted];

        var actual = sutProvider.Sut.Create(policies);

        Assert.Equal([SendType.Item], actual.AllowedSendTypes);
        Assert.False(actual.DisableSend);
    }

    [Theory]
    [BitAutoData(true)]
    [BitAutoData(false)]
    public void AllowedSendTypes_IsIntersection_WhenRestrictionsOverlap(
        bool reversed,
        [PolicyDetails(PolicyType.SendControls)] PolicyDetails policy1,
        [PolicyDetails(PolicyType.SendControls)] PolicyDetails policy2,
        [PolicyDetails(PolicyType.SendControls)] PolicyDetails policy3,
        SutProvider<SendControlsPolicyRequirementFactory> sutProvider)
    {
        policy1.SetDataModel(new SendControlsPolicyData { AllowedSendTypes = [SendType.Item, SendType.Text, SendType.File] });
        policy2.SetDataModel(new SendControlsPolicyData { AllowedSendTypes = [SendType.File, SendType.Item] });
        policy3.SetDataModel(new SendControlsPolicyData { AllowedSendTypes = null });
        PolicyDetails[] policies = reversed ? [policy3, policy2, policy1] : [policy1, policy2, policy3];

        var actual = sutProvider.Sut.Create(policies);

        Assert.Equal([SendType.File, SendType.Item], actual.AllowedSendTypes);
        Assert.False(actual.DisableSend);
    }

    [Theory]
    [BitAutoData(true)]
    [BitAutoData(false)]
    public void AllowedSendTypes_IsEmptyAndSendDisabled_WhenRestrictionsAreDisjoint(
        bool reversed,
        [PolicyDetails(PolicyType.SendControls)] PolicyDetails policy1,
        [PolicyDetails(PolicyType.SendControls)] PolicyDetails policy2,
        [PolicyDetails(PolicyType.SendControls)] PolicyDetails policy3,
        SutProvider<SendControlsPolicyRequirementFactory> sutProvider)
    {
        policy1.SetDataModel(new SendControlsPolicyData { AllowedSendTypes = [SendType.Text] });
        policy2.SetDataModel(new SendControlsPolicyData { AllowedSendTypes = [SendType.File, SendType.Item] });
        policy3.SetDataModel(new SendControlsPolicyData { AllowedSendTypes = null });
        PolicyDetails[] policies = reversed ? [policy3, policy2, policy1] : [policy1, policy2, policy3];

        var actual = sutProvider.Sut.Create(policies);

        Assert.NotNull(actual.AllowedSendTypes);
        Assert.Empty(actual.AllowedSendTypes);
        Assert.True(actual.DisableSend);
    }

    private static PolicyDetails[] InOrder(bool reverseOrder, params PolicyDetails[] policies)
        => reverseOrder ? Enumerable.Reverse(policies).ToArray() : policies;
}

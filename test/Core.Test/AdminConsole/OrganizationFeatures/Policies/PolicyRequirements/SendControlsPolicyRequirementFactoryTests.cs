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
}

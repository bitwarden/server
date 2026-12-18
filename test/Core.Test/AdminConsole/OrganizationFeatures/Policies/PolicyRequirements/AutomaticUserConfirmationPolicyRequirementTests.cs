using Bit.Core.AdminConsole.Enums;
using Bit.Core.AdminConsole.Models.Data.Organizations.Policies;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies.PolicyRequirements;
using Bit.Core.Enums;
using Xunit;

namespace Bit.Core.Test.AdminConsole.OrganizationFeatures.Policies.PolicyRequirements;

public class AutomaticUserConfirmationPolicyRequirementTests
{
    [Theory]
    [InlineData(OrganizationUserStatusType.Accepted)]
    [InlineData(OrganizationUserStatusType.Confirmed)]
    [InlineData(OrganizationUserStatusType.Revoked)]
    public void CannotGrantEmergencyAccess_WithActiveStatus_ReturnsTrue(OrganizationUserStatusType status)
    {
        var policyDetails = new[]
        {
            new PolicyDetails
            {
                OrganizationId = Guid.NewGuid(),
                PolicyType = PolicyType.AutomaticUserConfirmation,
                OrganizationUserStatus = status
            }
        };

        var sut = new AutomaticUserConfirmationPolicyRequirement(policyDetails);

        Assert.True(sut.GrantorCannotInviteToEmergencyAccess());
    }

    [Theory]
    [InlineData(OrganizationUserStatusType.Invited)]
    [InlineData(OrganizationUserStatusType.Staged)]
    public void CannotGrantEmergencyAccess_WithInactiveStatus_ReturnsFalse(OrganizationUserStatusType status)
    {
        var policyDetails = new[]
        {
            new PolicyDetails
            {
                OrganizationId = Guid.NewGuid(),
                PolicyType = PolicyType.AutomaticUserConfirmation,
                OrganizationUserStatus = status
            }
        };

        var sut = new AutomaticUserConfirmationPolicyRequirement(policyDetails);

        Assert.False(sut.GrantorCannotInviteToEmergencyAccess());
    }

    [Fact]
    public void CannotGrantEmergencyAccess_WithNoPolicies_ReturnsFalse()
    {
        var sut = new AutomaticUserConfirmationPolicyRequirement([]);

        Assert.False(sut.GrantorCannotInviteToEmergencyAccess());
    }

    [Theory]
    [InlineData(OrganizationUserStatusType.Accepted)]
    [InlineData(OrganizationUserStatusType.Confirmed)]
    [InlineData(OrganizationUserStatusType.Revoked)]
    public void CannotBeGrantedEmergencyAccess_WithActiveStatus_ReturnsTrue(OrganizationUserStatusType status)
    {
        var policyDetails = new[]
        {
            new PolicyDetails
            {
                OrganizationId = Guid.NewGuid(),
                PolicyType = PolicyType.AutomaticUserConfirmation,
                OrganizationUserStatus = status
            }
        };

        var sut = new AutomaticUserConfirmationPolicyRequirement(policyDetails);

        Assert.True(sut.GranteeCannotAcceptEmergencyAccess());
    }

    [Theory]
    [InlineData(OrganizationUserStatusType.Invited)]
    [InlineData(OrganizationUserStatusType.Staged)]
    public void CannotBeGrantedEmergencyAccess_WithInactiveStatus_ReturnsFalse(OrganizationUserStatusType status)
    {
        var policyDetails = new[]
        {
            new PolicyDetails
            {
                OrganizationId = Guid.NewGuid(),
                PolicyType = PolicyType.AutomaticUserConfirmation,
                OrganizationUserStatus = status
            }
        };

        var sut = new AutomaticUserConfirmationPolicyRequirement(policyDetails);

        Assert.False(sut.GranteeCannotAcceptEmergencyAccess());
    }

    [Fact]
    public void CannotBeGrantedEmergencyAccess_WithNoPolicies_ReturnsFalse()
    {
        var sut = new AutomaticUserConfirmationPolicyRequirement([]);

        Assert.False(sut.GranteeCannotAcceptEmergencyAccess());
    }

    [Fact]
    public void CannotGrantEmergencyAccess_WithMultiplePolicies_OneActive_ReturnsTrue()
    {
        var policyDetails = new[]
        {
            new PolicyDetails
            {
                OrganizationId = Guid.NewGuid(),
                PolicyType = PolicyType.AutomaticUserConfirmation,
                OrganizationUserStatus = OrganizationUserStatusType.Invited
            },
            new PolicyDetails
            {
                OrganizationId = Guid.NewGuid(),
                PolicyType = PolicyType.AutomaticUserConfirmation,
                OrganizationUserStatus = OrganizationUserStatusType.Confirmed
            }
        };

        var sut = new AutomaticUserConfirmationPolicyRequirement(policyDetails);

        Assert.True(sut.GrantorCannotInviteToEmergencyAccess());
    }

    [Fact]
    public void CannotBeGrantedEmergencyAccess_WithMultiplePolicies_OneActive_ReturnsTrue()
    {
        var policyDetails = new[]
        {
            new PolicyDetails
            {
                OrganizationId = Guid.NewGuid(),
                PolicyType = PolicyType.AutomaticUserConfirmation,
                OrganizationUserStatus = OrganizationUserStatusType.Invited
            },
            new PolicyDetails
            {
                OrganizationId = Guid.NewGuid(),
                PolicyType = PolicyType.AutomaticUserConfirmation,
                OrganizationUserStatus = OrganizationUserStatusType.Confirmed
            }
        };

        var sut = new AutomaticUserConfirmationPolicyRequirement(policyDetails);

        Assert.True(sut.GranteeCannotAcceptEmergencyAccess());
    }

    [Theory]
    [InlineData(OrganizationUserStatusType.Accepted)]
    [InlineData(OrganizationUserStatusType.Confirmed)]
    [InlineData(OrganizationUserStatusType.Revoked)]
    public void CannotCreateNewOrganization_WithMemberStatus_ReturnsTrue(OrganizationUserStatusType status)
    {
        var sut = new AutomaticUserConfirmationPolicyRequirement([CreatePolicyDetails(Guid.NewGuid(), status)]);

        Assert.True(sut.CannotCreateNewOrganization());
    }

    [Theory]
    [InlineData(OrganizationUserStatusType.Invited)]
    public void CannotCreateNewOrganization_WithNonMemberStatus_ReturnsFalse(OrganizationUserStatusType status)
    {
        var sut = new AutomaticUserConfirmationPolicyRequirement([CreatePolicyDetails(Guid.NewGuid(), status)]);

        Assert.False(sut.CannotCreateNewOrganization());
    }

    [Theory]
    [InlineData(OrganizationUserStatusType.Accepted)]
    [InlineData(OrganizationUserStatusType.Confirmed)]
    [InlineData(OrganizationUserStatusType.Revoked)]
    public void CannotJoinProvider_WithMemberStatus_ReturnsTrue(OrganizationUserStatusType status)
    {
        var sut = new AutomaticUserConfirmationPolicyRequirement([CreatePolicyDetails(Guid.NewGuid(), status)]);

        Assert.True(sut.CannotJoinProvider());
    }

    [Theory]
    [InlineData(OrganizationUserStatusType.Invited)]
    public void CannotJoinProvider_WithNonMemberStatus_ReturnsFalse(OrganizationUserStatusType status)
    {
        var sut = new AutomaticUserConfirmationPolicyRequirement([CreatePolicyDetails(Guid.NewGuid(), status)]);

        Assert.False(sut.CannotJoinProvider());
    }

    [Theory]
    [InlineData(OrganizationUserStatusType.Accepted)]
    [InlineData(OrganizationUserStatusType.Confirmed)]
    [InlineData(OrganizationUserStatusType.Revoked)]
    public void CannotCreateProvider_WithMemberStatus_ReturnsTrue(OrganizationUserStatusType status)
    {
        var sut = new AutomaticUserConfirmationPolicyRequirement([CreatePolicyDetails(Guid.NewGuid(), status)]);

        Assert.True(sut.CannotCreateProvider());
    }

    [Theory]
    [InlineData(OrganizationUserStatusType.Invited)]
    public void CannotCreateProvider_WithNonMemberStatus_ReturnsFalse(OrganizationUserStatusType status)
    {
        var sut = new AutomaticUserConfirmationPolicyRequirement([CreatePolicyDetails(Guid.NewGuid(), status)]);

        Assert.False(sut.CannotCreateProvider());
    }

    [Theory]
    [InlineData(OrganizationUserStatusType.Accepted)]
    [InlineData(OrganizationUserStatusType.Confirmed)]
    [InlineData(OrganizationUserStatusType.Revoked)]
    public void IsEnabledForOrganizationsOtherThan_OtherOrgMember_ReturnsTrue(OrganizationUserStatusType status)
    {
        var sut = new AutomaticUserConfirmationPolicyRequirement([CreatePolicyDetails(Guid.NewGuid(), status)]);

        Assert.True(sut.IsEnabledForOrganizationsOtherThan(Guid.NewGuid()));
    }

    [Theory]
    [InlineData(OrganizationUserStatusType.Invited)]
    public void IsEnabledForOrganizationsOtherThan_OtherOrgNonMember_ReturnsFalse(OrganizationUserStatusType status)
    {
        var sut = new AutomaticUserConfirmationPolicyRequirement([CreatePolicyDetails(Guid.NewGuid(), status)]);

        Assert.False(sut.IsEnabledForOrganizationsOtherThan(Guid.NewGuid()));
    }

    [Fact]
    public void IsEnabledForOrganizationsOtherThan_SameOrgMember_ReturnsFalse()
    {
        var organizationId = Guid.NewGuid();
        var sut = new AutomaticUserConfirmationPolicyRequirement(
            [CreatePolicyDetails(organizationId, OrganizationUserStatusType.Confirmed)]);

        Assert.False(sut.IsEnabledForOrganizationsOtherThan(organizationId));
    }

    [Theory]
    [InlineData(OrganizationUserStatusType.Invited)]
    [InlineData(OrganizationUserStatusType.Accepted)]
    [InlineData(OrganizationUserStatusType.Confirmed)]
    [InlineData(OrganizationUserStatusType.Revoked)]
    public void IsEnabled_AnyStatus_ReturnsTrue(OrganizationUserStatusType status)
    {
        var organizationId = Guid.NewGuid();
        var sut = new AutomaticUserConfirmationPolicyRequirement([CreatePolicyDetails(organizationId, status)]);

        Assert.True(sut.IsEnabled(organizationId));
    }

    private static PolicyDetails CreatePolicyDetails(Guid organizationId, OrganizationUserStatusType status) => new()
    {
        OrganizationId = organizationId,
        PolicyType = PolicyType.AutomaticUserConfirmation,
        OrganizationUserStatus = status
    };
}

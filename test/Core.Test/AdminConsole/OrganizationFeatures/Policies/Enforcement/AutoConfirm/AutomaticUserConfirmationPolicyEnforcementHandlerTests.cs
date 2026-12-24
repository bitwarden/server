using Bit.Core.AdminConsole.Entities.Provider;
using Bit.Core.AdminConsole.Enums;
using Bit.Core.AdminConsole.Models.Data.Organizations.Policies;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.AutoConfirmUser;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies.Enforcement.AutoConfirm;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies.PolicyRequirements;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using NSubstitute;
using Xunit;

namespace Bit.Core.Test.AdminConsole.OrganizationFeatures.Policies.Enforcement.AutoConfirm;

[SutProviderCustomize]
public class AutomaticUserConfirmationPolicyEnforcementHandlerTests
{
    [Theory]
    [BitAutoData]
    public async Task IsCompliantAsync_WithPolicyEnabledAndUserIsProviderMember_ReturnsProviderUsersCannotJoinError(
        SutProvider<AutomaticUserConfirmationPolicyEnforcementHandler> sutProvider,
        OrganizationUser organizationUser,
        ProviderUser providerUser,
        User user)
    {
        // Arrange
        organizationUser.UserId = providerUser.UserId = user.Id;

        var policyDetails = new PolicyDetails
        {
            OrganizationId = organizationUser.OrganizationId,
            PolicyType = PolicyType.AutomaticUserConfirmation
        };

        var request = new AutomaticUserConfirmationPolicyEnforcementRequest(
            organizationUser.OrganizationId,
            [organizationUser],
            user);

        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<AutomaticUserConfirmationPolicyRequirement>(user.Id)
            .Returns(new AutomaticUserConfirmationPolicyRequirement([policyDetails]));

        sutProvider.GetDependency<IProviderUserRepository>()
            .GetManyByUserAsync(user.Id)
            .Returns([providerUser]);

        // Act
        var result = await sutProvider.Sut.IsCompliantAsync(request);

        // Assert
        Assert.True(result.IsError);
        Assert.IsType<ProviderUsersCannotJoin>(result.AsError);
    }

    [Theory]
    [BitAutoData(OrganizationUserStatusType.Accepted)]
    [BitAutoData(OrganizationUserStatusType.Confirmed)]
    [BitAutoData(OrganizationUserStatusType.Revoked)]
    public async Task IsCompliantAsync_WithPolicyEnabledOnOtherOrganization_ReturnsOtherOrganizationDoesNotAllowOtherMembershipError(
        OrganizationUserStatusType status,
        SutProvider<AutomaticUserConfirmationPolicyEnforcementHandler> sutProvider,
        OrganizationUser organizationUser,
        OrganizationUser otherOrganizationUser,
        User user)
    {
        // Arrange
        organizationUser.UserId = user.Id;
        otherOrganizationUser.UserId = user.Id;

        var otherOrgId = Guid.NewGuid();
        var policyDetails = new PolicyDetails
        {
            OrganizationId = otherOrgId, // Different from organizationUser.OrganizationId
            PolicyType = PolicyType.AutomaticUserConfirmation,
            OrganizationUserStatus = status
        };

        var request = new AutomaticUserConfirmationPolicyEnforcementRequest(
            organizationUser.OrganizationId,
            [organizationUser, otherOrganizationUser],
            user);

        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<AutomaticUserConfirmationPolicyRequirement>(user.Id)
            .Returns(new AutomaticUserConfirmationPolicyRequirement([policyDetails]));

        sutProvider.GetDependency<IProviderUserRepository>()
            .GetManyByUserAsync(user.Id)
            .Returns([]);

        // Act
        var result = await sutProvider.Sut.IsCompliantAsync(request);

        // Assert
        Assert.True(result.IsError);
        Assert.IsType<OtherOrganizationDoesNotAllowOtherMembership>(result.AsError);
    }

    [Theory]
    [BitAutoData]
    public async Task IsCompliantAsync_RevokedFromAutoConfirmOrgAndMemberOfAnother_ReturnsCannotBeMemberOfAnotherOrgError(
        SutProvider<AutomaticUserConfirmationPolicyEnforcementHandler> sutProvider,
        OrganizationUser organizationUser,
        OrganizationUser otherOrgUser,
        User user)
    {
        // Arrange
        organizationUser.UserId = user.Id;
        organizationUser.Status = OrganizationUserStatusType.Revoked;
        otherOrgUser.UserId = user.Id;

        var request = new AutomaticUserConfirmationPolicyEnforcementRequest(
            organizationUser.OrganizationId,
            [organizationUser, otherOrgUser],
            user);

        var policyDetails = new PolicyDetails
        {
            OrganizationId = organizationUser.OrganizationId,
            PolicyType = PolicyType.AutomaticUserConfirmation,
            OrganizationUserStatus = OrganizationUserStatusType.Revoked
        };

        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<AutomaticUserConfirmationPolicyRequirement>(user.Id)
            .Returns(new AutomaticUserConfirmationPolicyRequirement([policyDetails]));

        sutProvider.GetDependency<IProviderUserRepository>()
            .GetManyByUserAsync(user.Id)
            .Returns([]);

        // Act
        var result = await sutProvider.Sut.IsCompliantAsync(request);

        // Assert
        Assert.True(result.IsError);
        Assert.IsType<UserCannotBelongToAnotherOrganization>(result.AsError);
    }

    [Theory]
    [BitAutoData]
    public async Task IsCompliantAsync_InvitedToOtherAutoConfirmOrg_ReturnsValid(
        SutProvider<AutomaticUserConfirmationPolicyEnforcementHandler> sutProvider,
        OrganizationUser organizationUser,
        User user)
    {
        // Arrange
        organizationUser.UserId = user.Id;

        var policyDetails = new PolicyDetails
        {
            OrganizationId = Guid.NewGuid(),
            PolicyType = PolicyType.AutomaticUserConfirmation,
            OrganizationUserStatus = OrganizationUserStatusType.Invited
        };

        var request = new AutomaticUserConfirmationPolicyEnforcementRequest(
            organizationUser.OrganizationId,
            [organizationUser],
            user);

        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<AutomaticUserConfirmationPolicyRequirement>(user.Id)
            .Returns(new AutomaticUserConfirmationPolicyRequirement([policyDetails]));

        sutProvider.GetDependency<IProviderUserRepository>()
            .GetManyByUserAsync(user.Id)
            .Returns([]);

        // Act
        var result = await sutProvider.Sut.IsCompliantAsync(request);

        // Assert
        Assert.True(result.IsValid);
    }

    [Theory]
    [BitAutoData]
    public async Task IsCompliantAsync_WithPolicyDisabledUserIsAMemberOfAnotherOrgReturnsValid(
        SutProvider<AutomaticUserConfirmationPolicyEnforcementHandler> sutProvider,
        OrganizationUser organizationUser,
        OrganizationUser otherOrgUser,
        User user)
    {
        // Arrange
        organizationUser.UserId = user.Id;
        otherOrgUser.UserId = user.Id;

        var request = new AutomaticUserConfirmationPolicyEnforcementRequest(
            organizationUser.OrganizationId,
            [organizationUser, otherOrgUser],
            user);

        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<AutomaticUserConfirmationPolicyRequirement>(user.Id)
            .Returns(new AutomaticUserConfirmationPolicyRequirement([]));

        sutProvider.GetDependency<IProviderUserRepository>()
            .GetManyByUserAsync(user.Id)
            .Returns([]);

        // Act
        var result = await sutProvider.Sut.IsCompliantAsync(request);

        // Assert
        Assert.True(result.IsValid);
    }

    [Theory]
    [BitAutoData]
    public async Task IsCompliantAsync_WithPolicyEnabledUserIsAMemberOfAnotherOrg_ReturnsCannotBeMemberOfAnotherOrgError(
        SutProvider<AutomaticUserConfirmationPolicyEnforcementHandler> sutProvider,
        OrganizationUser organizationUser,
        OrganizationUser otherOrgUser,
        User user)
    {
        // Arrange
        organizationUser.UserId = user.Id;
        otherOrgUser.UserId = user.Id;

        var request = new AutomaticUserConfirmationPolicyEnforcementRequest(
            organizationUser.OrganizationId,
            [organizationUser, otherOrgUser],
            user);

        var policyDetails = new PolicyDetails
        {
            OrganizationId = organizationUser.OrganizationId,
            PolicyType = PolicyType.AutomaticUserConfirmation
        };

        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<AutomaticUserConfirmationPolicyRequirement>(user.Id)
            .Returns(new AutomaticUserConfirmationPolicyRequirement([policyDetails]));

        sutProvider.GetDependency<IProviderUserRepository>()
            .GetManyByUserAsync(user.Id)
            .Returns([]);

        // Act
        var result = await sutProvider.Sut.IsCompliantAsync(request);

        // Assert
        Assert.True(result.IsError);
        Assert.IsType<UserCannotBelongToAnotherOrganization>(result.AsError);
    }

    [Theory]
    [BitAutoData]
    public async Task IsCompliantAsync_WithPolicyEnabledAndChecksConditionsInCorrectOrder_ReturnsFirstFailure(
        SutProvider<AutomaticUserConfirmationPolicyEnforcementHandler> sutProvider,
        OrganizationUser organizationUser,
        OrganizationUser otherOrgUser,
        ProviderUser providerUser,
        User user)
    {
        // Arrange
        var policyDetails = new PolicyDetails
        {
            OrganizationId = organizationUser.OrganizationId,
            PolicyType = PolicyType.AutomaticUserConfirmation,
            OrganizationUserId = organizationUser.Id
        };

        var request = new AutomaticUserConfirmationPolicyEnforcementRequest(
            organizationUser.OrganizationId,
            [organizationUser, otherOrgUser],
            user);

        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<AutomaticUserConfirmationPolicyRequirement>(user.Id)
            .Returns(new AutomaticUserConfirmationPolicyRequirement([policyDetails]));

        sutProvider.GetDependency<IProviderUserRepository>()
            .GetManyByUserAsync(user.Id)
            .Returns([providerUser]);

        // Act
        var result = await sutProvider.Sut.IsCompliantAsync(request);

        // Assert
        Assert.True(result.IsError);
        Assert.IsType<CurrentOrganizationUserIsNotPresentInRequest>(result.AsError);
    }

    [Theory]
    [BitAutoData]
    public async Task IsCompliantAsync_WithPolicyIsEnabledNoOtherOrganizationsAndNotAProvider_ReturnsValid(
        SutProvider<AutomaticUserConfirmationPolicyEnforcementHandler> sutProvider,
        OrganizationUser organizationUser,
        User user)
    {
        // Arrange
        organizationUser.UserId = user.Id;

        var request = new AutomaticUserConfirmationPolicyEnforcementRequest(
            organizationUser.OrganizationId,
            [organizationUser],
            user);

        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<AutomaticUserConfirmationPolicyRequirement>(user.Id)
            .Returns(new AutomaticUserConfirmationPolicyRequirement([
                new PolicyDetails
                {
                    OrganizationUserId = organizationUser.Id,
                    OrganizationId = organizationUser.OrganizationId,
                    PolicyType = PolicyType.AutomaticUserConfirmation,
                }
            ]));

        sutProvider.GetDependency<IProviderUserRepository>()
            .GetManyByUserAsync(user.Id)
            .Returns([]);

        // Act
        var result = await sutProvider.Sut.IsCompliantAsync(request);

        // Assert
        Assert.True(result.IsValid);
    }

    [Theory]
    [BitAutoData]
    public async Task IsCompliantAsync_WithPolicyDisabledForCurrentAndOtherOrg_ReturnsValid(
        SutProvider<AutomaticUserConfirmationPolicyEnforcementHandler> sutProvider,
        OrganizationUser organizationUser,
        OrganizationUser otherOrgUser,
        User user)
    {
        // Arrange
        otherOrgUser.UserId = organizationUser.UserId = user.Id;

        var request = new AutomaticUserConfirmationPolicyEnforcementRequest(
            organizationUser.OrganizationId,
            [organizationUser],
            user);

        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<AutomaticUserConfirmationPolicyRequirement>(user.Id)
            .Returns(new AutomaticUserConfirmationPolicyRequirement([]));

        sutProvider.GetDependency<IProviderUserRepository>()
            .GetManyByUserAsync(user.Id)
            .Returns([]);

        // Act
        var result = await sutProvider.Sut.IsCompliantAsync(request);

        // Assert
        Assert.True(result.IsValid);
    }

    [Theory]
    [BitAutoData]
    public async Task IsCompliantAsync_WithPolicyDisabledForCurrentAndOtherOrgAndIsProvider_ReturnsValid(
        SutProvider<AutomaticUserConfirmationPolicyEnforcementHandler> sutProvider,
        OrganizationUser organizationUser,
        OrganizationUser otherOrgUser,
        ProviderUser providerUser,
        User user)
    {
        // Arrange
        providerUser.UserId = otherOrgUser.UserId = organizationUser.UserId = user.Id;

        var request = new AutomaticUserConfirmationPolicyEnforcementRequest(
            organizationUser.OrganizationId,
            [organizationUser],
            user);

        sutProvider.GetDependency<IPolicyRequirementQuery>()
            .GetAsync<AutomaticUserConfirmationPolicyRequirement>(user.Id)
            .Returns(new AutomaticUserConfirmationPolicyRequirement([]));

        sutProvider.GetDependency<IProviderUserRepository>()
            .GetManyByUserAsync(user.Id)
            .Returns([providerUser]);

        // Act
        var result = await sutProvider.Sut.IsCompliantAsync(request);

        // Assert
        Assert.True(result.IsValid);
    }
}

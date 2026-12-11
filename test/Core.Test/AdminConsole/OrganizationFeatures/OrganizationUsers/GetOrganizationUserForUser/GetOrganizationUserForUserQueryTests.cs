using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.GetOrganizationUserForUser;
using Bit.Core.Auth.Entities;
using Bit.Core.Auth.Repositories;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Repositories;
using Bit.Core.Test.AutoFixture.OrganizationUserFixtures;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Bitwarden.Server.Sdk.Features;
using NSubstitute;
using NSubstitute.ReturnsExtensions;
using Xunit;

namespace Bit.Core.Test.AdminConsole.OrganizationFeatures.OrganizationUsers.GetOrganizationUserForUser;

[SutProviderCustomize]
public class GetOrganizationUserForUserQueryTests
{
    [Theory]
    [BitAutoData(OrganizationUserStatusType.Invited)]
    [BitAutoData(OrganizationUserStatusType.Accepted)]
    [BitAutoData(OrganizationUserStatusType.Confirmed)]
    public async Task GetAsync_MemberLinkedByUserId_ReturnsItWithoutEmailLookup(
        OrganizationUserStatusType status, User user, SutProvider<GetOrganizationUserForUserQuery> sutProvider)
    {
        var orgUser = OrganizationUserCustomization.Create(status);
        orgUser.UserId = user.Id;
        var repository = sutProvider.GetDependency<IOrganizationUserRepository>();
        repository.GetByOrganizationAsync(orgUser.OrganizationId, user.Id).Returns(orgUser);

        var result = await sutProvider.Sut.GetAsync(orgUser.OrganizationId, user);

        Assert.Same(orgUser, result);
        await repository.DidNotReceiveWithAnyArgs().GetByOrganizationEmailAsync(default, default!);
    }

    [Theory]
    [BitAutoData(true)]
    [BitAutoData(false)]
    public async Task GetAsync_InvitedMemberFoundByEmailAfterSsoLogin_ReturnsItWhetherOrNotFlagIsOn(
        bool flagEnabled,
        User user,
        [OrganizationUser(OrganizationUserStatusType.Invited)] OrganizationUser orgUser,
        SsoUser ssoUser,
        SutProvider<GetOrganizationUserForUserQuery> sutProvider)
    {
        sutProvider.GetDependency<IFeatureService>()
            .IsEnabled(FeatureFlagKeys.SsoJitProvisionValidOrgUser)
            .Returns(flagEnabled);
        user.Email = "Invited.User@Example.com";
        ArrangeInvitedMemberFoundByEmail(sutProvider, user, orgUser, "invited.user@example.com", ssoUser);

        var result = await sutProvider.Sut.GetAsync(orgUser.OrganizationId, user);

        Assert.Same(orgUser, result);
    }

    [Theory, BitAutoData]
    public async Task GetAsync_InvitedMemberFoundByEmailWithoutSsoLogin_IsIgnored(
        User user,
        [OrganizationUser(OrganizationUserStatusType.Invited)] OrganizationUser orgUser,
        SutProvider<GetOrganizationUserForUserQuery> sutProvider)
    {
        ArrangeInvitedMemberFoundByEmail(sutProvider, user, orgUser, user.Email.ToLowerInvariant(), ssoUser: null);

        var result = await sutProvider.Sut.GetAsync(orgUser.OrganizationId, user);

        Assert.Null(result);
    }

    [Theory, BitAutoData]
    public async Task GetAsync_StagedMemberFoundByEmail_IsIgnored(
        User user,
        [OrganizationUser(OrganizationUserStatusType.Staged)] OrganizationUser stagedOrgUser,
        SsoUser ssoUser,
        SutProvider<GetOrganizationUserForUserQuery> sutProvider)
    {
        ArrangeInvitedMemberFoundByEmail(sutProvider, user, stagedOrgUser, user.Email.ToLowerInvariant(), ssoUser);

        var result = await sutProvider.Sut.GetAsync(stagedOrgUser.OrganizationId, user);

        Assert.Null(result);
    }

    [Theory, BitAutoData]
    public async Task GetAsync_ByUserId_MemberLinkedByUserId_ReturnsItWithoutLoadingUser(
        Guid userId,
        [OrganizationUser(OrganizationUserStatusType.Confirmed)] OrganizationUser orgUser,
        SutProvider<GetOrganizationUserForUserQuery> sutProvider)
    {
        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetByOrganizationAsync(orgUser.OrganizationId, userId)
            .Returns(orgUser);

        var result = await sutProvider.Sut.GetAsync(orgUser.OrganizationId, userId);

        Assert.Same(orgUser, result);
        await sutProvider.GetDependency<IUserRepository>().DidNotReceiveWithAnyArgs().GetByIdAsync(default);
    }

    [Theory, BitAutoData]
    public async Task GetAsync_ByUserId_NoMemberLinkedByUserId_ReturnsInvitedMemberFoundByEmail(
        User user,
        [OrganizationUser(OrganizationUserStatusType.Invited)] OrganizationUser orgUser,
        SsoUser ssoUser,
        SutProvider<GetOrganizationUserForUserQuery> sutProvider)
    {
        sutProvider.GetDependency<IUserRepository>().GetByIdAsync(user.Id).Returns(user);
        ArrangeInvitedMemberFoundByEmail(sutProvider, user, orgUser, user.Email.ToLowerInvariant(), ssoUser);

        var result = await sutProvider.Sut.GetAsync(orgUser.OrganizationId, user.Id);

        Assert.Same(orgUser, result);
    }

    private static void ArrangeInvitedMemberFoundByEmail(SutProvider<GetOrganizationUserForUserQuery> sutProvider,
        User user, OrganizationUser orgUser, string lookupEmail, SsoUser? ssoUser)
    {
        var repository = sutProvider.GetDependency<IOrganizationUserRepository>();
        repository.GetByOrganizationAsync(orgUser.OrganizationId, user.Id).ReturnsNull();
        repository.GetByOrganizationEmailAsync(orgUser.OrganizationId, lookupEmail).Returns(orgUser);
        sutProvider.GetDependency<ISsoUserRepository>()
            .GetByUserIdOrganizationIdAsync(orgUser.OrganizationId, user.Id)
            .Returns(ssoUser);
    }
}

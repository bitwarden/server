using System.Security.Claims;
using Bit.Api.AdminConsole.Authorization;
using Bit.Core;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.GetOrganizationUserForUser;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Services;
using Bit.Core.Test.AutoFixture.OrganizationUserFixtures;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Bitwarden.Server.Sdk.Features;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using NSubstitute;
using NSubstitute.ReturnsExtensions;
using Xunit;

namespace Bit.Api.Test.AdminConsole.Authorization;

[SutProviderCustomize]
public class OrgUserLinkedToUserIdHandlerTests
{
    [Theory]
    [BitAutoData(OrganizationUserStatusType.Invited)]
    [BitAutoData(OrganizationUserStatusType.Accepted)]
    [BitAutoData(OrganizationUserStatusType.Confirmed)]
    public async Task HandleRequirementAsync_FlagEnabled_MemberInAllowedStatus_Succeeds(
        OrganizationUserStatusType status, Guid orgId, Guid userId,
        SutProvider<OrgUserLinkedToUserIdHandler> sutProvider)
    {
        ArrangeRequest(sutProvider, orgId, userId, OrganizationUserCustomization.Create(status), flagEnabled: true);

        var context = await AuthorizeAsync(sutProvider);

        Assert.True(context.HasSucceeded);
    }

    [Theory]
    [BitAutoData(OrganizationUserStatusType.Revoked)]
    [BitAutoData(OrganizationUserStatusType.Staged)]
    public async Task HandleRequirementAsync_FlagEnabled_MemberInOtherStatus_DoesNotSucceed(
        OrganizationUserStatusType status, Guid orgId, Guid userId,
        SutProvider<OrgUserLinkedToUserIdHandler> sutProvider)
    {
        ArrangeRequest(sutProvider, orgId, userId, OrganizationUserCustomization.Create(status), flagEnabled: true);

        var context = await AuthorizeAsync(sutProvider);

        Assert.False(context.HasSucceeded);
    }

    [Theory]
    [BitAutoData(OrganizationUserStatusType.Invited)]
    [BitAutoData(OrganizationUserStatusType.Revoked)]
    public async Task HandleRequirementAsync_FlagDisabled_MemberInAnyStatus_Succeeds(
        OrganizationUserStatusType status, Guid orgId, Guid userId,
        SutProvider<OrgUserLinkedToUserIdHandler> sutProvider)
    {
        ArrangeRequest(sutProvider, orgId, userId, OrganizationUserCustomization.Create(status), flagEnabled: false);

        var context = await AuthorizeAsync(sutProvider);

        Assert.True(context.HasSucceeded);
    }

    [Theory, BitAutoData]
    public async Task HandleRequirementAsync_NotAMember_DoesNotSucceed(
        Guid orgId, Guid userId, SutProvider<OrgUserLinkedToUserIdHandler> sutProvider)
    {
        ArrangeRequest(sutProvider, orgId, userId, orgUser: null, flagEnabled: true);

        var context = await AuthorizeAsync(sutProvider);

        Assert.False(context.HasSucceeded);
    }

    private static void ArrangeRequest(SutProvider<OrgUserLinkedToUserIdHandler> sutProvider, Guid orgId,
        Guid userId, OrganizationUser? orgUser, bool flagEnabled)
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.RouteValues["orgId"] = orgId.ToString();
        sutProvider.GetDependency<IHttpContextAccessor>().HttpContext = httpContext;
        sutProvider.GetDependency<IUserService>().GetProperUserId(Arg.Any<ClaimsPrincipal>()).Returns(userId);
        sutProvider.GetDependency<IFeatureService>()
            .IsEnabled(FeatureFlagKeys.SsoJitProvisionValidOrgUser)
            .Returns(flagEnabled);

        var query = sutProvider.GetDependency<IGetOrganizationUserForUserQuery>();
        if (orgUser is null)
        {
            query.GetAsync(orgId, userId).ReturnsNull();
        }
        else
        {
            query.GetAsync(orgId, userId).Returns(orgUser);
        }
    }

    private static async Task<AuthorizationHandlerContext> AuthorizeAsync(
        SutProvider<OrgUserLinkedToUserIdHandler> sutProvider)
    {
        var context = new AuthorizationHandlerContext([new OrgUserLinkedToUserIdRequirement()],
            new ClaimsPrincipal(new ClaimsIdentity()), null);
        await sutProvider.Sut.HandleAsync(context);
        return context;
    }
}

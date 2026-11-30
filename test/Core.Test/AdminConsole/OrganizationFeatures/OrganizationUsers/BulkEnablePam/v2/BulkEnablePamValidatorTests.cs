using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.BulkEnablePam.v2;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.UpdateUser.v2;
using Bit.Core.AdminConsole.Utilities.v2;
using Bit.Core.AdminConsole.Utilities.v2.Results;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Xunit;

namespace Bit.Core.Test.AdminConsole.OrganizationFeatures.OrganizationUsers.BulkEnablePam.v2;

[SutProviderCustomize]
public class BulkEnablePamValidatorTests
{
    [Theory]
    [BitAutoData(OrganizationUserStatusType.Staged)]
    [BitAutoData(OrganizationUserStatusType.Invited)]
    [BitAutoData(OrganizationUserStatusType.Accepted)]
    [BitAutoData(OrganizationUserStatusType.Confirmed)]
    public void Validate_MemberWithoutAccess_IsValid(OrganizationUserStatusType status, Organization organization,
        SutProvider<BulkEnablePamValidator> sutProvider)
    {
        organization.UsePam = true;
        var organizationUser = CreateOrganizationUser(organization, status);

        var results = Validate(sutProvider, organization, ById(organizationUser));

        var result = Assert.Single(results);
        Assert.Equal(organizationUser.Id, result.Id);
        Assert.True(result.Result.IsSuccess);
        Assert.Same(organizationUser, result.Result.AsSuccess);
    }

    [Theory]
    [BitAutoData]
    public void Validate_MemberNotFound_ReturnsOrganizationUserNotFound(Organization organization, Guid missingId,
        SutProvider<BulkEnablePamValidator> sutProvider)
    {
        organization.UsePam = true;

        var results = Validate(sutProvider, organization, new Dictionary<Guid, OrganizationUser?> { [missingId] = null });

        AssertError<OrganizationUserNotFound>(results, missingId);
    }

    [Theory]
    [BitAutoData]
    public void Validate_MemberOfAnotherOrganization_ReturnsOrganizationUserNotFound(Organization organization,
        Organization otherOrganization, SutProvider<BulkEnablePamValidator> sutProvider)
    {
        organization.UsePam = true;
        var organizationUser = CreateOrganizationUser(otherOrganization);

        var results = Validate(sutProvider, organization, ById(organizationUser));

        AssertError<OrganizationUserNotFound>(results, organizationUser.Id);
    }

    [Theory]
    [BitAutoData]
    public void Validate_MemberAlreadyHasAccess_ReturnsAlreadyHasPamAccess(Organization organization,
        SutProvider<BulkEnablePamValidator> sutProvider)
    {
        organization.UsePam = true;
        var organizationUser = CreateOrganizationUser(organization, accessPam: true);

        var results = Validate(sutProvider, organization, ById(organizationUser));

        AssertError<AlreadyHasPamAccess>(results, organizationUser.Id);
    }

    [Theory]
    [BitAutoData]
    public void Validate_RevokedMember_ReturnsCannotGrantPamToRevokedUser(Organization organization,
        SutProvider<BulkEnablePamValidator> sutProvider)
    {
        organization.UsePam = true;
        var organizationUser = CreateOrganizationUser(organization, OrganizationUserStatusType.Revoked);

        var results = Validate(sutProvider, organization, ById(organizationUser));

        AssertError<CannotGrantPamToRevokedUser>(results, organizationUser.Id);
    }

    [Theory]
    [BitAutoData]
    public void Validate_RevokedMemberAlreadyHasAccess_ReturnsAlreadyHasPamAccess(Organization organization,
        SutProvider<BulkEnablePamValidator> sutProvider)
    {
        organization.UsePam = true;
        var organizationUser = CreateOrganizationUser(organization, OrganizationUserStatusType.Revoked, accessPam: true);

        var results = Validate(sutProvider, organization, ById(organizationUser));

        AssertError<AlreadyHasPamAccess>(results, organizationUser.Id);
    }

    [Theory]
    [BitAutoData]
    public void Validate_OrganizationDoesNotUsePam_ReturnsPamNotEnabledForEveryMemberFound(Organization organization,
        Guid missingId, SutProvider<BulkEnablePamValidator> sutProvider)
    {
        organization.UsePam = false;
        OrganizationUser[] organizationUsers =
        [
            CreateOrganizationUser(organization),
            CreateOrganizationUser(organization, accessPam: true),
            CreateOrganizationUser(organization, OrganizationUserStatusType.Revoked)
        ];
        var organizationUsersById = ById(organizationUsers);
        organizationUsersById[missingId] = null;

        var results = Validate(sutProvider, organization, organizationUsersById);

        AssertError<OrganizationUserNotFound>(results, missingId);
        Assert.All(organizationUsers, organizationUser =>
            AssertError<PamNotEnabled>(results, organizationUser.Id));
    }

    [Theory]
    [BitAutoData]
    public void Validate_MixedMembers_ReturnsAResultPerRequestedId(Organization organization, Guid missingId,
        SutProvider<BulkEnablePamValidator> sutProvider)
    {
        organization.UsePam = true;
        var organizationUser = CreateOrganizationUser(organization);
        var alreadyEnabledUser = CreateOrganizationUser(organization, accessPam: true);
        var revokedUser = CreateOrganizationUser(organization, OrganizationUserStatusType.Revoked);
        var organizationUsersById = ById(organizationUser, alreadyEnabledUser, revokedUser);
        organizationUsersById[missingId] = null;

        var results = Validate(sutProvider, organization, organizationUsersById);

        Assert.Equal(4, results.Count);
        Assert.True(Assert.Single(results, r => r.Id == organizationUser.Id).Result.IsSuccess);
        AssertError<AlreadyHasPamAccess>(results, alreadyEnabledUser.Id);
        AssertError<CannotGrantPamToRevokedUser>(results, revokedUser.Id);
        AssertError<OrganizationUserNotFound>(results, missingId);
    }

    private static ICollection<BulkCommandResult<OrganizationUser>> Validate(
        SutProvider<BulkEnablePamValidator> sutProvider, Organization organization,
        IReadOnlyDictionary<Guid, OrganizationUser?> organizationUsersById) =>
        sutProvider.Sut.Validate(new BulkEnablePamRequest(organization, organizationUsersById));

    private static Dictionary<Guid, OrganizationUser?> ById(params OrganizationUser[] organizationUsers) =>
        organizationUsers.ToDictionary(organizationUser => organizationUser.Id,
            organizationUser => (OrganizationUser?)organizationUser);

    private static OrganizationUser CreateOrganizationUser(Organization organization,
        OrganizationUserStatusType status = OrganizationUserStatusType.Confirmed, bool accessPam = false) =>
        new() { Id = Guid.NewGuid(), OrganizationId = organization.Id, Status = status, AccessPam = accessPam };

    private static void AssertError<TError>(IEnumerable<BulkCommandResult<OrganizationUser>> results, Guid id)
        where TError : Error
    {
        var result = Assert.Single(results, r => r.Id == id);
        Assert.True(result.Result.IsError);
        Assert.IsType<TError>(result.Result.AsError);
    }
}

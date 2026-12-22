using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.BulkEnableSecretsManager;
using Bit.Core.AdminConsole.Utilities.v2;
using Bit.Core.AdminConsole.Utilities.v2.Results;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Xunit;

namespace Bit.Core.Test.AdminConsole.OrganizationFeatures.OrganizationUsers.BulkEnableSecretsManager;

[SutProviderCustomize]
public class BulkEnableSecretsManagerValidatorTests
{
    [Theory]
    [BitAutoData(OrganizationUserStatusType.Staged)]
    [BitAutoData(OrganizationUserStatusType.Invited)]
    [BitAutoData(OrganizationUserStatusType.Accepted)]
    [BitAutoData(OrganizationUserStatusType.Confirmed)]
    public void Validate_MemberWithoutAccess_IsValid(OrganizationUserStatusType status, Organization organization,
        SutProvider<BulkEnableSecretsManagerValidator> sutProvider)
    {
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
        SutProvider<BulkEnableSecretsManagerValidator> sutProvider)
    {
        var results = Validate(sutProvider, organization, new Dictionary<Guid, OrganizationUser?> { [missingId] = null });

        AssertError<OrganizationUserNotFound>(results, missingId);
    }

    [Theory]
    [BitAutoData]
    public void Validate_MemberOfAnotherOrganization_ReturnsOrganizationUserNotFound(Organization organization,
        Organization otherOrganization, SutProvider<BulkEnableSecretsManagerValidator> sutProvider)
    {
        var organizationUser = CreateOrganizationUser(otherOrganization);

        var results = Validate(sutProvider, organization, ById(organizationUser));

        AssertError<OrganizationUserNotFound>(results, organizationUser.Id);
    }

    [Theory]
    [BitAutoData]
    public void Validate_MemberAlreadyHasAccess_ReturnsAlreadyHasSecretsManagerAccess(Organization organization,
        SutProvider<BulkEnableSecretsManagerValidator> sutProvider)
    {
        var organizationUser = CreateOrganizationUser(organization, accessSecretsManager: true);

        var results = Validate(sutProvider, organization, ById(organizationUser));

        AssertError<AlreadyHasSecretsManagerAccess>(results, organizationUser.Id);
    }

    [Theory]
    [BitAutoData]
    public void Validate_RevokedMember_ReturnsCannotGrantSecretsManagerToRevokedUser(Organization organization,
        SutProvider<BulkEnableSecretsManagerValidator> sutProvider)
    {
        var organizationUser = CreateOrganizationUser(organization, OrganizationUserStatusType.Revoked);

        var results = Validate(sutProvider, organization, ById(organizationUser));

        AssertError<CannotGrantSecretsManagerToRevokedUser>(results, organizationUser.Id);
    }

    [Theory]
    [BitAutoData]
    public void Validate_RevokedMemberAlreadyHasAccess_ReturnsAlreadyHasSecretsManagerAccess(Organization organization,
        SutProvider<BulkEnableSecretsManagerValidator> sutProvider)
    {
        var organizationUser = CreateOrganizationUser(organization, OrganizationUserStatusType.Revoked,
            accessSecretsManager: true);

        var results = Validate(sutProvider, organization, ById(organizationUser));

        AssertError<AlreadyHasSecretsManagerAccess>(results, organizationUser.Id);
    }

    [Theory]
    [BitAutoData]
    public void Validate_MixedMembers_ReturnsAResultPerRequestedId(Organization organization, Guid missingId,
        Organization otherOrganization, SutProvider<BulkEnableSecretsManagerValidator> sutProvider)
    {
        var organizationUser = CreateOrganizationUser(organization);
        var alreadyEnabledUser = CreateOrganizationUser(organization, accessSecretsManager: true);
        var revokedUser = CreateOrganizationUser(organization, OrganizationUserStatusType.Revoked);
        var otherOrganizationUser = CreateOrganizationUser(otherOrganization);
        var organizationUsersById = ById(organizationUser, alreadyEnabledUser, revokedUser, otherOrganizationUser);
        organizationUsersById[missingId] = null;

        var results = Validate(sutProvider, organization, organizationUsersById);

        Assert.Equal(5, results.Count);
        Assert.True(Assert.Single(results, r => r.Id == organizationUser.Id).Result.IsSuccess);
        AssertError<AlreadyHasSecretsManagerAccess>(results, alreadyEnabledUser.Id);
        AssertError<CannotGrantSecretsManagerToRevokedUser>(results, revokedUser.Id);
        AssertError<OrganizationUserNotFound>(results, otherOrganizationUser.Id);
        AssertError<OrganizationUserNotFound>(results, missingId);
    }

    private static ICollection<BulkCommandResult<OrganizationUser>> Validate(
        SutProvider<BulkEnableSecretsManagerValidator> sutProvider, Organization organization,
        IReadOnlyDictionary<Guid, OrganizationUser?> organizationUsersById) =>
        sutProvider.Sut.Validate(new BulkEnableSecretsManagerRequest(organization, organizationUsersById));

    private static Dictionary<Guid, OrganizationUser?> ById(params OrganizationUser[] organizationUsers) =>
        organizationUsers.ToDictionary(organizationUser => organizationUser.Id,
            organizationUser => (OrganizationUser?)organizationUser);

    private static OrganizationUser CreateOrganizationUser(Organization organization,
        OrganizationUserStatusType status = OrganizationUserStatusType.Confirmed, bool accessSecretsManager = false) =>
        new()
        {
            Id = Guid.NewGuid(),
            OrganizationId = organization.Id,
            Status = status,
            AccessSecretsManager = accessSecretsManager
        };

    private static void AssertError<TError>(IEnumerable<BulkCommandResult<OrganizationUser>> results, Guid id)
        where TError : Error
    {
        var result = Assert.Single(results, r => r.Id == id);
        Assert.True(result.Result.IsError);
        Assert.IsType<TError>(result.Result.AsError);
    }
}

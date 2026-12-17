using Bit.Core.Context;
using Bit.Core.Enums;
using Bit.Core.Models.Data;
using Bit.Services.Pam.Governance.Api.Authorization;
using Xunit;

namespace Bit.Services.Pam.Test.Governance.Api;

public class ViewGovernanceRequirementTests
{
    private readonly ViewGovernanceRequirement _sut = new();

    private bool _providerConsulted;

    private Task<bool> IsProviderUserForOrg()
    {
        _providerConsulted = true;
        return Task.FromResult(true);
    }

    private static CurrentContextOrganization Member(OrganizationUserType type, Permissions? permissions = null) =>
        new() { Id = Guid.NewGuid(), Type = type, Permissions = permissions ?? new Permissions() };

    [Theory]
    [InlineData(OrganizationUserType.Owner)]
    [InlineData(OrganizationUserType.Admin)]
    public async Task AuthorizeAsync_AuthorizesOwnersAndAdmins(OrganizationUserType type)
    {
        Assert.True(await _sut.AuthorizeAsync(Member(type), IsProviderUserForOrg));
    }

    [Fact]
    public async Task AuthorizeAsync_AuthorizesCustomUserWithAccessReports()
    {
        var claims = Member(OrganizationUserType.Custom, new Permissions { AccessReports = true });

        Assert.True(await _sut.AuthorizeAsync(claims, IsProviderUserForOrg));
    }

    [Fact]
    public async Task AuthorizeAsync_DoesNotRequireCollectionAccessOrTheOtherPamPermissions()
    {
        // The figures are organization-wide, so AccessReports alone is enough.
        var claims = Member(OrganizationUserType.Custom, new Permissions
        {
            AccessReports = true,
            ManageAccessRules = false,
            AccessEventLogs = false,
            EditAnyCollection = false,
        });

        Assert.True(await _sut.AuthorizeAsync(claims, IsProviderUserForOrg));
    }

    [Theory]
    [InlineData(nameof(Permissions.ManageAccessRules))]
    [InlineData(nameof(Permissions.AccessEventLogs))]
    [InlineData(nameof(Permissions.EditAnyCollection))]
    [InlineData(nameof(Permissions.ManageUsers))]
    public async Task AuthorizeAsync_DoesNotAuthorizeCustomUserWithoutAccessReports(string permission)
    {
        var permissions = new Permissions();
        typeof(Permissions).GetProperty(permission)!.SetValue(permissions, true);

        Assert.False(await _sut.AuthorizeAsync(Member(OrganizationUserType.Custom, permissions), IsProviderUserForOrg));
    }

    [Fact]
    public async Task AuthorizeAsync_DoesNotAuthorizePlainUser()
    {
        var claims = Member(OrganizationUserType.User, new Permissions { AccessReports = true });

        Assert.False(await _sut.AuthorizeAsync(claims, IsProviderUserForOrg));
    }

    // Another organization's member has no claims for this one, as does a provider user.
    [Fact]
    public async Task AuthorizeAsync_DoesNotAuthorizeANonMember_NorConsultTheProvider()
    {
        Assert.False(await _sut.AuthorizeAsync(null, IsProviderUserForOrg));
        Assert.False(_providerConsulted);
    }
}

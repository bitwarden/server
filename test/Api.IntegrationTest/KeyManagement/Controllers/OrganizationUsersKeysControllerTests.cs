using System.Net;
using Bit.Api.IntegrationTest.Factories;
using Bit.Api.IntegrationTest.Helpers;
using Bit.Api.KeyManagement.Models.Requests;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Enums.Provider;
using Bit.Core.Billing.Enums;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Models.Data;
using Bit.Core.Repositories;
using Bit.Test.Common.Helpers;
using Xunit;

namespace Bit.Api.IntegrationTest.KeyManagement.Controllers;

public class OrganizationUsersKeysControllerTests : IClassFixture<ApiApplicationFactory>, IAsyncLifetime
{
    private const string _userKeyId = "0123456789abcdef0123456789abcdef";
    private const string _v1AccountRecoveryKey = "4.AOs41Hd8OQiCPXjyJKCiDA==";
    private const string _v2AccountRecoveryKey = "4.06CDSJjTZaigYHUuswIq5A==";
    private const string _v2UpgradeToken =
        """{"WrappedUserKey1":"7.AOs41Hd8OQiCPXjyJKCiDA==","WrappedUserKey2":"7.Mi1iaXR3YXJkZW4tZGF0YQo="}""";

    private readonly HttpClient _client;
    private readonly ApiApplicationFactory _factory;
    private readonly LoginHelper _loginHelper;
    private readonly IUserRepository _userRepository;
    private readonly IOrganizationUserRepository _organizationUserRepository;

    private string _ownerEmail = null!;
    private Organization _organization = null!;

    public OrganizationUsersKeysControllerTests(ApiApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
        _loginHelper = new LoginHelper(_factory, _client);
        _userRepository = _factory.GetService<IUserRepository>();
        _organizationUserRepository = _factory.GetService<IOrganizationUserRepository>();
    }

    public async Task InitializeAsync()
    {
        _ownerEmail = $"integration-test{Guid.NewGuid()}@bitwarden.com";
        await _factory.LoginWithNewAccount(_ownerEmail);

        var (organization, _) = await OrganizationTestHelpers.SignUpAsync(_factory,
            PlanType.EnterpriseAnnually, _ownerEmail, passwordManagerSeats: 10,
            paymentMethod: PaymentMethodType.Card);
        _organization = organization;
    }

    public Task DisposeAsync()
    {
        _client.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task GetPendingV2UpgradesAsync_User_Forbidden()
    {
        // Arrange
        var memberEmail = await CreateMemberAsync(OrganizationUserType.User);
        await _loginHelper.LoginAsync(memberEmail);

        // Act
        var response = await _client.GetAsync(PendingUpgradesUri());

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task PostV2UpgradesAsync_User_ForbiddenAndKeyIsUnchanged()
    {
        // Arrange
        var memberEmail = await CreateMemberAsync(OrganizationUserType.User);
        var organizationUser = await GivenAPendingUpgradeAsync(memberEmail);
        await _loginHelper.LoginAsync(memberEmail);

        // Act
        var response = await _client.PostAsJsonAsync(UpgradesUri(), RequestFor(organizationUser.Id, _userKeyId));

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        var written = await _organizationUserRepository.GetByIdAsync(organizationUser.Id);
        Assert.NotNull(written);
        Assert.Equal(_v1AccountRecoveryKey, written.ResetPasswordKey);
        Assert.Equal(_v2UpgradeToken, written.V2UpgradeToken);
    }

    [Fact]
    public async Task GetPendingV2UpgradesAsync_CustomWithAccountRecoveryAndManageUsers_Forbidden()
    {
        // Arrange - only Owners and Admins are supported, whatever permissions a Custom user has
        var memberEmail = await CreateCustomMemberAsync(new Permissions
        {
            ManageResetPassword = true,
            ManageUsers = true
        });
        await _loginHelper.LoginAsync(memberEmail);

        // Act
        var response = await _client.GetAsync(PendingUpgradesUri());

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task PostV2UpgradesAsync_CustomWithAccountRecoveryAndManageUsers_ForbiddenAndKeyIsUnchanged()
    {
        // Arrange
        var memberEmail = await CreateMemberAsync(OrganizationUserType.User);
        var organizationUser = await GivenAPendingUpgradeAsync(memberEmail);
        var customEmail = await CreateCustomMemberAsync(new Permissions
        {
            ManageResetPassword = true,
            ManageUsers = true
        });
        await _loginHelper.LoginAsync(customEmail);

        // Act
        var response = await _client.PostAsJsonAsync(UpgradesUri(), RequestFor(organizationUser.Id, _userKeyId));

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        var written = await _organizationUserRepository.GetByIdAsync(organizationUser.Id);
        Assert.NotNull(written);
        Assert.Equal(_v1AccountRecoveryKey, written.ResetPasswordKey);
        Assert.Equal(_v2UpgradeToken, written.V2UpgradeToken);
    }

    [Fact]
    public async Task V2Upgrade_AdminActingOnAnOwner_OwnerIsNotListedAndPostIsNotFound()
    {
        // Arrange - an Admin cannot access the key material of an Owner
        var organizationUser = await GivenAPendingUpgradeAsync(_ownerEmail);
        var adminEmail = await CreateMemberAsync(OrganizationUserType.Admin);
        await _loginHelper.LoginAsync(adminEmail);

        // Act - the admin reads the pending upgrades
        var pending = await _client.GetAsync(PendingUpgradesUri());

        // Assert - the owner's membership is not listed
        await Assert.SuccessResponseAsync(pending);
        Assert.DoesNotContain(organizationUser.Id.ToString(), await pending.Content.ReadAsStringAsync());

        // Act - the admin posts a key for the owner anyway
        var upgrade = await _client.PostAsJsonAsync(UpgradesUri(), RequestFor(organizationUser.Id, _userKeyId));

        // Assert - the request is rejected
        Assert.Equal(HttpStatusCode.NotFound, upgrade.StatusCode);
        var written = await _organizationUserRepository.GetByIdAsync(organizationUser.Id);
        Assert.NotNull(written);
        Assert.Equal(_v1AccountRecoveryKey, written.ResetPasswordKey);
        Assert.Equal(_v2UpgradeToken, written.V2UpgradeToken);
    }

    [Fact]
    public async Task V2Upgrade_RoundTrip_ReplacesTheKeyAndEmptiesThePendingList()
    {
        // Arrange
        var memberEmail = await CreateMemberAsync(OrganizationUserType.User);
        var organizationUser = await GivenAPendingUpgradeAsync(memberEmail);
        await _loginHelper.LoginAsync(_ownerEmail);

        // Act - the admin reads the pending upgrade
        var pending = await _client.GetAsync(PendingUpgradesUri());
        await Assert.SuccessResponseAsync(pending);
        var pendingBody = await pending.Content.ReadAsStringAsync();

        // Assert - the response contains the token and the key id
        Assert.Contains(organizationUser.Id.ToString(), pendingBody);
        Assert.Contains(_userKeyId, pendingBody);
        Assert.Contains("wrappedUserKey2", pendingBody);

        // Act - the admin posts the re-wrapped key
        var upgrade = await _client.PostAsJsonAsync(UpgradesUri(), RequestFor(organizationUser.Id, _userKeyId));
        await Assert.SuccessResponseAsync(upgrade);

        // Assert - the key and its contained key id are replaced, and the token is cleared
        var written = await _organizationUserRepository.GetByIdAsync(organizationUser.Id);
        Assert.NotNull(written);
        Assert.Equal(_v2AccountRecoveryKey, written.ResetPasswordKey);
        Assert.Equal(_userKeyId, written.ResetPasswordKeyContainedKeyId);
        Assert.Null(written.V2UpgradeToken);

        var pendingAfter = await _client.GetAsync(PendingUpgradesUri());
        await Assert.SuccessResponseAsync(pendingAfter);
        Assert.DoesNotContain(organizationUser.Id.ToString(), await pendingAfter.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task V2Upgrade_OwnerActingOnTheirOwnMembership_ReplacesTheKeyAndEmptiesThePendingList()
    {
        // Arrange - only an Owner can recover an Owner, so a sole Owner has to complete their own upgrade
        var organizationUser = await GivenAPendingUpgradeAsync(_ownerEmail);
        await _loginHelper.LoginAsync(_ownerEmail);

        // Act - the owner reads their own pending upgrade
        var pending = await _client.GetAsync(PendingUpgradesUri());
        await Assert.SuccessResponseAsync(pending);

        // Assert - the owner's own membership is listed
        Assert.Contains(organizationUser.Id.ToString(), await pending.Content.ReadAsStringAsync());

        // Act - the owner posts their own re-wrapped key
        var upgrade = await _client.PostAsJsonAsync(UpgradesUri(), RequestFor(organizationUser.Id, _userKeyId));
        await Assert.SuccessResponseAsync(upgrade);

        // Assert - the key and its contained key id are replaced, and the token is cleared
        var written = await _organizationUserRepository.GetByIdAsync(organizationUser.Id);
        Assert.NotNull(written);
        Assert.Equal(_v2AccountRecoveryKey, written.ResetPasswordKey);
        Assert.Equal(_userKeyId, written.ResetPasswordKeyContainedKeyId);
        Assert.Null(written.V2UpgradeToken);

        var pendingAfter = await _client.GetAsync(PendingUpgradesUri());
        await Assert.SuccessResponseAsync(pendingAfter);
        Assert.DoesNotContain(organizationUser.Id.ToString(), await pendingAfter.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task V2Upgrade_TokenCannotBeParsed_ListedWithANullTokenAndUnenrolled()
    {
        // Arrange
        var memberEmail = await CreateMemberAsync(OrganizationUserType.User);
        var organizationUser = await GivenAPendingUpgradeAsync(memberEmail, v2UpgradeToken: "not-json");
        await _loginHelper.LoginAsync(_ownerEmail);

        // Act - the admin reads the pending upgrade
        var pending = await _client.GetAsync(PendingUpgradesUri());
        await Assert.SuccessResponseAsync(pending);
        var pendingBody = await pending.Content.ReadAsStringAsync();

        // Assert - the membership is listed with a null token
        Assert.Contains(organizationUser.Id.ToString(), pendingBody);
        Assert.Contains("\"v2UpgradeToken\":null", pendingBody);

        // Act - the admin sends no key
        var upgrade = await _client.PostAsJsonAsync(UpgradesUri(),
            RequestFor(organizationUser.Id, _userKeyId, accountRecoveryKey: null));
        await Assert.SuccessResponseAsync(upgrade);

        // Assert - the member is unenrolled and the token is cleared
        var written = await _organizationUserRepository.GetByIdAsync(organizationUser.Id);
        Assert.NotNull(written);
        Assert.Null(written.ResetPasswordKey);
        Assert.Null(written.V2UpgradeToken);

        var pendingAfter = await _client.GetAsync(PendingUpgradesUri());
        await Assert.SuccessResponseAsync(pendingAfter);
        Assert.DoesNotContain(organizationUser.Id.ToString(), await pendingAfter.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task PostV2UpgradesAsync_NoAccountRecoveryKey_UnenrollsTheMemberAndEmptiesThePendingList()
    {
        // Arrange - the upgrade cannot be completed, so the admin unenrolls the member instead
        var memberEmail = await CreateMemberAsync(OrganizationUserType.User);
        var organizationUser = await GivenAPendingUpgradeAsync(memberEmail);
        await _loginHelper.LoginAsync(_ownerEmail);

        // Act
        var response = await _client.PostAsJsonAsync(UpgradesUri(),
            RequestFor(organizationUser.Id, _userKeyId, accountRecoveryKey: null));

        // Assert
        await Assert.SuccessResponseAsync(response);

        var written = await _organizationUserRepository.GetByIdAsync(organizationUser.Id);
        Assert.NotNull(written);
        Assert.Null(written.ResetPasswordKey);
        Assert.Null(written.V2UpgradeToken);

        var pendingAfter = await _client.GetAsync(PendingUpgradesUri());
        await Assert.SuccessResponseAsync(pendingAfter);
        Assert.DoesNotContain(organizationUser.Id.ToString(), await pendingAfter.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task PostV2UpgradesAsync_StaleUserKeyId_SucceedsAndLeavesTheUpgradePending()
    {
        // Arrange - the member rotated again, so the re-wrapped key uses a user key they no longer hold
        var memberEmail = await CreateMemberAsync(OrganizationUserType.User);
        var organizationUser = await GivenAPendingUpgradeAsync(memberEmail);
        await _loginHelper.LoginAsync(_ownerEmail);

        // Act
        var response = await _client.PostAsJsonAsync(UpgradesUri(),
            RequestFor(organizationUser.Id, "fedcba9876543210fedcba9876543210"));

        // Assert - the upgrade is skipped rather than rejected, and stays pending for the admin to read again
        await Assert.SuccessResponseAsync(response);

        var written = await _organizationUserRepository.GetByIdAsync(organizationUser.Id);
        Assert.NotNull(written);
        Assert.Equal(_v1AccountRecoveryKey, written.ResetPasswordKey);
        Assert.Equal(_v2UpgradeToken, written.V2UpgradeToken);

        var pendingAfter = await _client.GetAsync(PendingUpgradesUri());
        await Assert.SuccessResponseAsync(pendingAfter);
        Assert.Contains(organizationUser.Id.ToString(), await pendingAfter.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task PostV2UpgradesAsync_MalformedUserKeyId_BadRequest()
    {
        // Arrange
        var memberEmail = await CreateMemberAsync(OrganizationUserType.User);
        var organizationUser = await GivenAPendingUpgradeAsync(memberEmail);
        await _loginHelper.LoginAsync(_ownerEmail);

        // Act
        var response = await _client.PostAsJsonAsync(UpgradesUri(), new
        {
            Upgrades = new[]
            {
                new
                {
                    OrganizationUserId = organizationUser.Id,
                    UserKeyId = "not-a-key-id",
                    AccountRecoveryKey = _v2AccountRecoveryKey
                }
            }
        });

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task GetPendingV2UpgradesAsync_MalformedContinuationToken_BadRequest()
    {
        // Arrange
        await _loginHelper.LoginAsync(_ownerEmail);

        // Act
        var response = await _client.GetAsync($"{PendingUpgradesUri()}?continuationToken=not-a-guid");

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task V2Upgrade_OwnerActingOnAProviderAdminOfAnotherProvider_MemberIsNotListedAndPostIsNotFound()
    {
        // Arrange - an organization Owner who is not in the member's provider cannot recover the member
        var memberEmail = await CreateMemberAsync(OrganizationUserType.User);
        var organizationUser = await GivenAPendingUpgradeAsync(memberEmail);
        var provider = await ProviderTestHelpers.CreateProviderAndLinkToOrganizationAsync(
            _factory, _organization.Id, ProviderType.Msp);
        await ProviderTestHelpers.CreateProviderUserAsync(_factory, provider.Id, memberEmail,
            ProviderUserType.ProviderAdmin);
        await _loginHelper.LoginAsync(_ownerEmail);

        // Act - the owner reads the pending upgrades
        var pending = await _client.GetAsync(PendingUpgradesUri());

        // Assert - the member is not listed
        await Assert.SuccessResponseAsync(pending);
        Assert.DoesNotContain(organizationUser.Id.ToString(), await pending.Content.ReadAsStringAsync());

        // Act - the owner posts a key for the member anyway
        var upgrade = await _client.PostAsJsonAsync(UpgradesUri(), RequestFor(organizationUser.Id, _userKeyId));

        // Assert - the request is rejected
        Assert.Equal(HttpStatusCode.NotFound, upgrade.StatusCode);
        var written = await _organizationUserRepository.GetByIdAsync(organizationUser.Id);
        Assert.NotNull(written);
        Assert.Equal(_v1AccountRecoveryKey, written.ResetPasswordKey);
        Assert.Equal(_v2UpgradeToken, written.V2UpgradeToken);
    }

    [Fact]
    public async Task GetPendingV2UpgradesAsync_ServiceUserActingOnAProviderAdminOfTheSameProvider_MemberIsNotListed()
    {
        // Arrange - a Service User cannot recover a Provider Admin of their own provider
        var provider = await ProviderTestHelpers.CreateProviderAndLinkToOrganizationAsync(
            _factory, _organization.Id, ProviderType.Msp);

        var callerEmail = await CreateMemberAsync(OrganizationUserType.Owner);
        await ProviderTestHelpers.CreateProviderUserAsync(_factory, provider.Id, callerEmail,
            ProviderUserType.ServiceUser);

        var memberEmail = await CreateMemberAsync(OrganizationUserType.User);
        var organizationUser = await GivenAPendingUpgradeAsync(memberEmail);
        await ProviderTestHelpers.CreateProviderUserAsync(_factory, provider.Id, memberEmail,
            ProviderUserType.ProviderAdmin);

        await _loginHelper.LoginAsync(callerEmail);

        // Act
        var pending = await _client.GetAsync(PendingUpgradesUri());

        // Assert
        await Assert.SuccessResponseAsync(pending);
        Assert.DoesNotContain(organizationUser.Id.ToString(), await pending.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task V2Upgrade_ProviderAdminActingOnAProviderAdminOfTheSameProvider_ReplacesTheKey()
    {
        // Arrange - a Provider Admin can recover another Provider Admin of the same provider
        var provider = await ProviderTestHelpers.CreateProviderAndLinkToOrganizationAsync(
            _factory, _organization.Id, ProviderType.Msp);

        var callerEmail = await CreateMemberAsync(OrganizationUserType.Owner);
        await ProviderTestHelpers.CreateProviderUserAsync(_factory, provider.Id, callerEmail,
            ProviderUserType.ProviderAdmin);

        var memberEmail = await CreateMemberAsync(OrganizationUserType.User);
        var organizationUser = await GivenAPendingUpgradeAsync(memberEmail);
        await ProviderTestHelpers.CreateProviderUserAsync(_factory, provider.Id, memberEmail,
            ProviderUserType.ProviderAdmin);

        await _loginHelper.LoginAsync(callerEmail);

        // Act - the caller reads the pending upgrades
        var pending = await _client.GetAsync(PendingUpgradesUri());

        // Assert - the member is listed
        await Assert.SuccessResponseAsync(pending);
        Assert.Contains(organizationUser.Id.ToString(), await pending.Content.ReadAsStringAsync());

        // Act - the caller posts the re-wrapped key
        var upgrade = await _client.PostAsJsonAsync(UpgradesUri(), RequestFor(organizationUser.Id, _userKeyId));

        // Assert - the key is replaced and the token is cleared
        await Assert.SuccessResponseAsync(upgrade);
        var written = await _organizationUserRepository.GetByIdAsync(organizationUser.Id);
        Assert.NotNull(written);
        Assert.Equal(_v2AccountRecoveryKey, written.ResetPasswordKey);
        Assert.Null(written.V2UpgradeToken);
    }

    private string PendingUpgradesUri() =>
        $"/organizations/{_organization.Id}/users/keys/pending-v2-upgrades";

    private string UpgradesUri() => $"/organizations/{_organization.Id}/users/keys/v2-upgrades";

    private static OrganizationUserV2UpgradesRequestModel RequestFor(Guid organizationUserId, string userKeyId,
        string? accountRecoveryKey = _v2AccountRecoveryKey) =>
        new()
        {
            Upgrades =
            [
                new OrganizationUserV2UpgradeRequestModel
                {
                    OrganizationUserId = organizationUserId,
                    UserKeyId = userKeyId,
                    AccountRecoveryKey = accountRecoveryKey
                }
            ]
        };

    private async Task<string> CreateMemberAsync(OrganizationUserType type)
    {
        var email = $"integration-test{Guid.NewGuid()}@bitwarden.com";
        await _factory.LoginWithNewAccount(email);
        await OrganizationTestHelpers.CreateUserAsync(_factory, _organization.Id, email, type);
        return email;
    }

    private async Task<string> CreateCustomMemberAsync(Permissions permissions)
    {
        var email = $"integration-test{Guid.NewGuid()}@bitwarden.com";
        await _factory.LoginWithNewAccount(email);
        await OrganizationTestHelpers.CreateUserAsync(_factory, _organization.Id, email,
            OrganizationUserType.Custom, permissions: permissions);
        return email;
    }

    /// <summary>
    /// Sets up a membership in the state left by a V1 to V2 upgrade rotation: an account recovery key that still
    /// wraps the V1 user key, a V2 upgrade token, and a user row with the new key id.
    /// </summary>
    private async Task<OrganizationUser> GivenAPendingUpgradeAsync(string memberEmail,
        string v2UpgradeToken = _v2UpgradeToken)
    {
        var user = await _userRepository.GetByEmailAsync(memberEmail);
        Assert.NotNull(user);
        user.UserKeyId = _userKeyId;
        await _userRepository.ReplaceAsync(user);

        var organizationUser = await _organizationUserRepository.GetByOrganizationAsync(_organization.Id, user.Id);
        Assert.NotNull(organizationUser);
        organizationUser.ResetPasswordKey = _v1AccountRecoveryKey;
        organizationUser.V2UpgradeToken = v2UpgradeToken;
        await _organizationUserRepository.ReplaceAsync(organizationUser);

        return organizationUser;
    }
}

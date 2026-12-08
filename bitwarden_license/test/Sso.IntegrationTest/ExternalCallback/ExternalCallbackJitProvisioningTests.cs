using System.Net;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Enums;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Repositories;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Repositories;
using Bit.Core.Utilities;
using Bit.Sso.IntegrationTest.Helpers;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Bit.Sso.IntegrationTest.ExternalCallback;

/// <summary>
/// For a new user with no Bitwarden account and no organization user row, <c>/Account/ExternalCallback</c>
/// creates both just in time and accepts the external login.
/// </summary>
public class ExternalCallbackJitProvisioningTests
{
    /*
    * SUCCESS PATH: Test to verify /Account/ExternalCallback succeeds when JIT provisioning
    * a new user (user doesn't exist, gets created automatically).
    */
    [Fact]
    public async Task ExternalCallback_WithJitProvisioning_ReturnsSuccess()
    {
        // Arrange - No user, no org user - JIT provisioning will create both
        var testData = await new SsoTestDataBuilder()
            .WithSsoConfig()
            .BuildAsync();

        var client = testData.Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false // Prevent auto-redirects to capture initial response
        });

        // Act
        var response = await client.GetAsync("/Account/ExternalCallback");

        // Assert - Should succeed and redirect
        Assert.True(
            response.StatusCode == HttpStatusCode.Redirect,
            $"Expected success/redirect but got {response.StatusCode}");

        Assert.NotNull(response.Headers.Location);
    }

    [Fact]
    public async Task ExternalCallback_WithJitProvisioning_FlagOff_CreatesUserLegacyInvitedMembershipAndSsoLink()
    {
        var testData = await new SsoTestDataBuilder()
            .WithSsoConfig()
            .WithSsoJitProvisionValidOrgUserFlag(false)
            .BuildAsync();
        var client = CreateClient(testData);

        var response = await client.GetAsync("/Account/ExternalCallback");

        AssertSignedIn(response);

        var user = await GetUserByClaimedEmailAsync(testData);
        Assert.Equal("TestUser", user.Name);
        Assert.False(user.EmailVerified);

        var orgUser = Assert.Single(await GetOrganizationUsersAsync(testData));
        Assert.Equal(OrganizationUserStatusType.Invited, orgUser.Status);
        Assert.Equal(OrganizationUserType.User, orgUser.Type);
        Assert.Equal(user.Id, orgUser.UserId);
        Assert.Null(orgUser.Email);

        await AssertSsoLinkedAsync(testData, user);
    }

    [Fact]
    public async Task ExternalCallback_WithJitProvisioning_FlagOn_CreatesUserValidInvitedMembershipAndSsoLink()
    {
        var testData = await new SsoTestDataBuilder()
            .WithSsoConfig()
            .WithSsoJitProvisionValidOrgUserFlag()
            .BuildAsync();
        var client = CreateClient(testData);

        var response = await client.GetAsync("/Account/ExternalCallback");

        AssertSignedIn(response);

        var user = await GetUserByClaimedEmailAsync(testData);
        Assert.Equal("TestUser", user.Name);
        Assert.False(user.EmailVerified);

        var orgUser = Assert.Single(await GetOrganizationUsersAsync(testData));
        Assert.Equal(OrganizationUserStatusType.Invited, orgUser.Status);
        Assert.Equal(OrganizationUserType.User, orgUser.Type);
        Assert.Equal(testData.ClaimedEmail, orgUser.Email);
        Assert.Null(orgUser.UserId);
        Assert.Null(orgUser.Key);

        await AssertSsoLinkedAsync(testData, user);
    }

    [Fact]
    public async Task ExternalCallback_WithJitProvisioning_AndVerifiedOrganizationDomain_MarksEmailVerified()
    {
        var testData = await new SsoTestDataBuilder()
            .WithSsoConfig()
            .BuildAsync();
        var domain = new OrganizationDomain
        {
            OrganizationId = testData.Organization!.Id,
            DomainName = CoreHelpers.GetEmailDomain(testData.ClaimedEmail!)!,
            Txt = "bw-test"
        };
        domain.SetVerifiedDate();
        await testData.Factory.Services.GetRequiredService<IOrganizationDomainRepository>().CreateAsync(domain);
        var client = CreateClient(testData);

        var response = await client.GetAsync("/Account/ExternalCallback");

        AssertSignedIn(response);
        var user = await GetUserByClaimedEmailAsync(testData);
        Assert.True(user.EmailVerified);
    }

    [Fact]
    public async Task ExternalCallback_WithJitProvisioning_AndTwoFactorPolicy_EnablesEmailTwoFactor()
    {
        var testData = await new SsoTestDataBuilder()
            .WithSsoConfig()
            .BuildAsync();
        await testData.Factory.Services.GetRequiredService<IPolicyRepository>().CreateAsync(new Policy
        {
            OrganizationId = testData.Organization!.Id,
            Type = PolicyType.TwoFactorAuthentication,
            Enabled = true
        });
        var client = CreateClient(testData);

        var response = await client.GetAsync("/Account/ExternalCallback");

        AssertSignedIn(response);
        var user = await GetUserByClaimedEmailAsync(testData);
        var emailProvider = user.GetTwoFactorProvider(TwoFactorProviderType.Email);
        Assert.NotNull(emailProvider);
        Assert.True(emailProvider.Enabled);
    }

    [Fact]
    public async Task ExternalCallback_WithJitProvisioning_AgainstInvitedOrgUser_LinksNewUserToExistingMembership()
    {
        var testData = await new SsoTestDataBuilder()
            .WithSsoConfig()
            .BuildAsync();
        var invitedOrgUser = await testData.Factory.Services.GetRequiredService<IOrganizationUserRepository>()
            .CreateAsync(OrganizationUser.CreateInvited(
                testData.Organization!.Id, testData.ClaimedEmail!, OrganizationUserType.User));
        var client = CreateClient(testData);

        var response = await client.GetAsync("/Account/ExternalCallback");

        AssertSignedIn(response);
        var user = await GetUserByClaimedEmailAsync(testData);

        var orgUser = Assert.Single(await GetOrganizationUsersAsync(testData));
        Assert.Equal(invitedOrgUser.Id, orgUser.Id);
        Assert.Equal(OrganizationUserStatusType.Invited, orgUser.Status);
        Assert.Equal(user.Id, orgUser.UserId);

        var ssoUser = await testData.Factory.Services.GetRequiredService<ISsoUserRepository>()
            .GetByUserIdOrganizationIdAsync(testData.Organization.Id, user.Id);
        Assert.NotNull(ssoUser);
    }

    [Fact]
    public async Task ExternalCallback_WithJitProvisioning_AgainstInvitedOrgUser_FlagOn_LeavesMembershipInvitedWithoutUserId()
    {
        var testData = await new SsoTestDataBuilder()
            .WithSsoConfig()
            .WithSsoJitProvisionValidOrgUserFlag()
            .BuildAsync();
        var invitedOrgUser = await testData.Factory.Services.GetRequiredService<IOrganizationUserRepository>()
            .CreateAsync(OrganizationUser.CreateInvited(
                testData.Organization!.Id, testData.ClaimedEmail!, OrganizationUserType.User));
        var client = CreateClient(testData);

        var response = await client.GetAsync("/Account/ExternalCallback");

        AssertSignedIn(response);
        var user = await GetUserByClaimedEmailAsync(testData);

        var orgUser = Assert.Single(await GetOrganizationUsersAsync(testData));
        Assert.Equal(invitedOrgUser.Id, orgUser.Id);
        Assert.Equal(OrganizationUserStatusType.Invited, orgUser.Status);
        Assert.Equal(invitedOrgUser.Email, orgUser.Email);
        Assert.Null(orgUser.UserId);
        Assert.Null(orgUser.Key);

        await AssertSsoLinkedAsync(testData, user);
    }

    [Fact]
    public async Task ExternalCallback_WithJitProvisioning_AgainstInvitedOrgUser_FlagOff_SetsUserIdOnInvitedMembership()
    {
        var testData = await new SsoTestDataBuilder()
            .WithSsoConfig()
            .WithSsoJitProvisionValidOrgUserFlag(false)
            .BuildAsync();
        var invitedOrgUser = await testData.Factory.Services.GetRequiredService<IOrganizationUserRepository>()
            .CreateAsync(OrganizationUser.CreateInvited(
                testData.Organization!.Id, testData.ClaimedEmail!, OrganizationUserType.User));
        var client = CreateClient(testData);

        var response = await client.GetAsync("/Account/ExternalCallback");

        AssertSignedIn(response);
        var user = await GetUserByClaimedEmailAsync(testData);

        var orgUser = Assert.Single(await GetOrganizationUsersAsync(testData));
        Assert.Equal(invitedOrgUser.Id, orgUser.Id);
        Assert.Equal(OrganizationUserStatusType.Invited, orgUser.Status);
        Assert.Equal(invitedOrgUser.Email, orgUser.Email);
        Assert.Equal(user.Id, orgUser.UserId);

        await AssertSsoLinkedAsync(testData, user);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExternalCallback_AfterJitProvisioning_SignsInAgainWithoutProvisioningAgain(
        bool ssoJitProvisionValidOrgUserFlagEnabled)
    {
        var testData = await new SsoTestDataBuilder()
            .WithSsoConfig()
            .WithSsoJitProvisionValidOrgUserFlag(ssoJitProvisionValidOrgUserFlagEnabled)
            .BuildAsync();
        var client = CreateClient(testData);
        AssertSignedIn(await client.GetAsync("/Account/ExternalCallback"));
        var user = await GetUserByClaimedEmailAsync(testData);
        var orgUser = Assert.Single(await GetOrganizationUsersAsync(testData));

        var response = await client.GetAsync("/Account/ExternalCallback");

        AssertSignedIn(response);
        Assert.Equal(user.Id, (await GetUserByClaimedEmailAsync(testData)).Id);
        Assert.Equal(orgUser.Id, Assert.Single(await GetOrganizationUsersAsync(testData)).Id);
    }

    private static HttpClient CreateClient(SsoTestData testData) =>
        testData.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static void AssertSignedIn(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/", response.Headers.Location?.ToString());
    }

    private static async Task<User> GetUserByClaimedEmailAsync(SsoTestData testData)
    {
        var user = await testData.Factory.Services.GetRequiredService<IUserRepository>()
            .GetByEmailAsync(testData.ClaimedEmail!);
        Assert.NotNull(user);
        return user;
    }

    private static async Task AssertSsoLinkedAsync(SsoTestData testData, User user)
    {
        var ssoUser = await testData.Factory.Services.GetRequiredService<ISsoUserRepository>()
            .GetByUserIdOrganizationIdAsync(testData.Organization!.Id, user.Id);
        Assert.NotNull(ssoUser);
        Assert.Equal(testData.ProviderUserId, ssoUser.ExternalId);
    }

    private static Task<ICollection<OrganizationUser>> GetOrganizationUsersAsync(SsoTestData testData) =>
        testData.Factory.Services.GetRequiredService<IOrganizationUserRepository>()
            .GetManyByOrganizationAsync(testData.Organization!.Id, null);

    // Note: "User should be found ln 304" appears to be unreachable defensive code.
    // CreateUserAndOrgUserConditionallyAsync always returns a non-null user or throws an exception,
    // so possibleSsoLinkedUser cannot be null when the feature flag check executes.
}

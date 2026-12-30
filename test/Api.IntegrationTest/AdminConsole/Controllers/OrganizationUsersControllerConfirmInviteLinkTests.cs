using System.Net;
using Bit.Api.AdminConsole.Models.Request.Organizations;
using Bit.Api.AdminConsole.Models.Response.Organizations;
using Bit.Api.IntegrationTest.Factories;
using Bit.Api.IntegrationTest.Helpers;
using Bit.Core;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Enums;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.Auth.Entities;
using Bit.Core.Auth.Enums;
using Bit.Core.Billing.Enums;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Repositories;
using Bitwarden.Server.Sdk.Features;
using NSubstitute;
using Xunit;

namespace Bit.Api.IntegrationTest.AdminConsole.Controllers;

public class OrganizationUsersControllerConfirmInviteLinkTests : IClassFixture<ApiApplicationFactory>, IAsyncLifetime
{
    private readonly HttpClient _client;
    private readonly ApiApplicationFactory _factory;
    private readonly LoginHelper _loginHelper;

    private const string _validEncryptedKey =
        "2.AOs41Hd8OQiCPXjyJKCiDA==|O6OHgt2U2hJGBSNGnimJmg==|iD33s8B69C8JhYYhSa4V1tArjvLr8eEaGqOV7BRo5Jk=";

    private Organization _organization = null!;
    private string _ownerEmail = null!;

    public OrganizationUsersControllerConfirmInviteLinkTests(ApiApplicationFactory factory)
    {
        _factory = factory;
        _factory.SubstituteService<IFeatureService>(featureService =>
        {
            featureService
                .IsEnabled(FeatureFlagKeys.InviteLinkAutoConfirm)
                .Returns(true);
        });
        _client = factory.CreateClient();
        _loginHelper = new LoginHelper(_factory, _client);
    }

    public async Task InitializeAsync()
    {
        _ownerEmail = $"integration-test{Guid.NewGuid()}@example.com";
        await _factory.LoginWithNewAccount(_ownerEmail);

        (_organization, _) = await OrganizationTestHelpers.SignUpAsync(
            _factory,
            plan: PlanType.EnterpriseAnnually,
            ownerEmail: _ownerEmail,
            passwordManagerSeats: 10,
            paymentMethod: PaymentMethodType.Card);

        var organizationRepository = _factory.GetService<IOrganizationRepository>();
        _organization.UseInviteLinks = true;
        await organizationRepository.ReplaceAsync(_organization);

        await _loginHelper.LoginAsync(_ownerEmail);
    }

    public Task DisposeAsync()
    {
        _client.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task ConfirmInviteLink_WithValidRequest_ReturnsOkAndConfirmsMembership()
    {
        var code = await CreateInviteLinkAsync();
        var (joinerClient, joinerEmail) = await CreateJoinerClientAsync();

        var response = await joinerClient.PostAsJsonAsync(
            "/organizations/users/invite-link/confirm", BuildConfirmRequest(_organization.Id, code));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var userRepository = _factory.GetService<IUserRepository>();
        var organizationUserRepository = _factory.GetService<IOrganizationUserRepository>();
        var joiner = await userRepository.GetByEmailAsync(joinerEmail);
        Assert.NotNull(joiner);

        var organizationUser = await organizationUserRepository.GetByOrganizationAsync(_organization.Id, joiner.Id);
        Assert.NotNull(organizationUser);
        Assert.Equal(OrganizationUserStatusType.Confirmed, organizationUser.Status);
        Assert.Equal(_validEncryptedKey, organizationUser.Key);
    }

    [Fact]
    public async Task ConfirmInviteLink_WithUnknownCode_ReturnsNotFoundProblem()
    {
        var (joinerClient, _) = await CreateJoinerClientAsync();

        var response = await joinerClient.PostAsJsonAsync(
            "/organizations/users/invite-link/confirm", BuildConfirmRequest(_organization.Id, Guid.NewGuid()));

        await ValidationProblemAssertions.AssertNotFoundProblemAsync(response, "code", "invite_link_not_found");
    }

    [Fact]
    public async Task ConfirmInviteLink_WhenAlreadyConfirmed_ReturnsValidationProblemWithTypedCode()
    {
        var code = await CreateInviteLinkAsync();
        var (joinerClient, _) = await CreateJoinerClientAsync();

        var firstResponse = await joinerClient.PostAsJsonAsync(
            "/organizations/users/invite-link/confirm", BuildConfirmRequest(_organization.Id, code));
        Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);

        var secondResponse = await joinerClient.PostAsJsonAsync(
            "/organizations/users/invite-link/confirm", BuildConfirmRequest(_organization.Id, code));

        await ValidationProblemAssertions.AssertValidationProblemAsync(
            secondResponse, HttpStatusCode.BadRequest, "code", "already_organization_member");
    }

    // The Automatic User Confirmation policy forbids emergency access for members, so confirming a pending
    // email invitation through the link must remove the joiner's existing emergency access grants.
    [Fact]
    public async Task ConfirmInviteLink_WithPendingOwnerInvitation_WhenAutoConfirmPolicyEnabled_RemovesEmergencyAccess()
    {
        await EnableAutoConfirmPolicyAsync();
        var code = await CreateInviteLinkAsync();
        var (joinerClient, joinerEmail) = await CreateJoinerClientAsync();
        var joiner = await GetUserAsync(joinerEmail);
        await CreateTakeoverGrantAsync(joiner);
        await CreatePendingEmailInvitationAsync(joinerEmail, OrganizationUserType.Owner);

        var response = await joinerClient.PostAsJsonAsync(
            "/organizations/users/invite-link/confirm", BuildConfirmRequest(_organization.Id, code));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var organizationUser = await _factory.GetService<IOrganizationUserRepository>()
            .GetByOrganizationAsync(_organization.Id, joiner.Id);
        Assert.NotNull(organizationUser);
        Assert.Equal(OrganizationUserStatusType.Confirmed, organizationUser.Status);
        Assert.Equal(OrganizationUserType.Owner, organizationUser.Type);
        await AssertNoEmergencyAccessGrantsAsync(joiner);
    }

    // Same rule for a joiner with no prior membership: the new confirmed membership must not carry
    // emergency access with it.
    [Fact]
    public async Task ConfirmInviteLink_WithNewMembership_WhenAutoConfirmPolicyEnabled_RemovesEmergencyAccess()
    {
        await EnableAutoConfirmPolicyAsync();
        var code = await CreateInviteLinkAsync();
        var (joinerClient, joinerEmail) = await CreateJoinerClientAsync();
        var joiner = await GetUserAsync(joinerEmail);
        await CreateTakeoverGrantAsync(joiner);

        var response = await joinerClient.PostAsJsonAsync(
            "/organizations/users/invite-link/confirm", BuildConfirmRequest(_organization.Id, code));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var organizationUser = await _factory.GetService<IOrganizationUserRepository>()
            .GetByOrganizationAsync(_organization.Id, joiner.Id);
        Assert.NotNull(organizationUser);
        Assert.Equal(OrganizationUserStatusType.Confirmed, organizationUser.Status);
        await AssertNoEmergencyAccessGrantsAsync(joiner);
    }

    private async Task EnableAutoConfirmPolicyAsync()
    {
        var organizationRepository = _factory.GetService<IOrganizationRepository>();
        _organization.UsePolicies = true;
        _organization.UseAutomaticUserConfirmation = true;
        await organizationRepository.ReplaceAsync(_organization);

        await _factory.GetService<IPolicyRepository>().CreateAsync(new Policy
        {
            OrganizationId = _organization.Id,
            Type = PolicyType.AutomaticUserConfirmation,
            Enabled = true,
        });
    }

    private async Task<User> GetUserAsync(string email)
    {
        var user = await _factory.GetService<IUserRepository>().GetByEmailAsync(email);
        Assert.NotNull(user);
        return user;
    }

    // Seeds a confirmed Takeover grant from the joiner to an outside contact, as if the joiner had set up
    // emergency access before joining the organization.
    private async Task CreateTakeoverGrantAsync(User grantor)
    {
        var granteeEmail = $"integration-test{Guid.NewGuid()}@example.com";
        await _factory.LoginWithNewAccount(granteeEmail);
        var grantee = await GetUserAsync(granteeEmail);

        await _factory.GetService<IEmergencyAccessRepository>().CreateAsync(new EmergencyAccess
        {
            GrantorId = grantor.Id,
            GranteeId = grantee.Id,
            Email = granteeEmail,
            Type = EmergencyAccessType.Takeover,
            Status = EmergencyAccessStatusType.Confirmed,
            WaitTimeDays = 1,
            KeyEncrypted = _validEncryptedKey,
        });

        Assert.Single(await _factory.GetService<IEmergencyAccessRepository>()
            .GetManyDetailsByGrantorIdAsync(grantor.Id));
    }

    // Creates a pending email invitation (Invited, no linked UserId) so the confirm resolves an existing
    // membership and confirms it with the invited role.
    private async Task CreatePendingEmailInvitationAsync(string joinerEmail, OrganizationUserType type)
    {
        await _factory.GetService<IOrganizationUserRepository>().CreateAsync(new OrganizationUser
        {
            OrganizationId = _organization.Id,
            UserId = null,
            Email = joinerEmail,
            Type = type,
            Status = OrganizationUserStatusType.Invited,
        });
    }

    private async Task AssertNoEmergencyAccessGrantsAsync(User grantor)
    {
        var grants = await _factory.GetService<IEmergencyAccessRepository>()
            .GetManyDetailsByGrantorIdAsync(grantor.Id);
        Assert.Empty(grants);
    }

    private async Task<Guid> CreateInviteLinkAsync()
    {
        var createRequest = new CreateOrganizationInviteLinkRequestModel
        {
            AllowedDomains = ["example.com"],
            Invite = _validEncryptedKey,
            SupportsConfirmation = true,
        };
        var createResponse = await _client.PostAsJsonAsync(
            $"/organizations/{_organization.Id}/invite-link", createRequest);
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);

        var created = await createResponse.Content.ReadFromJsonAsync<OrganizationInviteLinkResponseModel>();
        Assert.NotNull(created);
        return created.Code;
    }

    private async Task<(HttpClient Client, string Email)> CreateJoinerClientAsync()
    {
        var joinerEmail = $"integration-test{Guid.NewGuid()}@example.com";
        await _factory.LoginWithNewAccount(joinerEmail);
        var joinerClient = _factory.CreateClient();
        var joinerLoginHelper = new LoginHelper(_factory, joinerClient);
        await joinerLoginHelper.LoginAsync(joinerEmail);
        return (joinerClient, joinerEmail);
    }

    private static ConfirmOrganizationInviteLinkRequestModel BuildConfirmRequest(Guid organizationId, Guid code) =>
        new()
        {
            OrganizationId = organizationId,
            Code = code,
            OrgUserKey = _validEncryptedKey,
            DefaultUserCollectionName = _validEncryptedKey,
        };
}

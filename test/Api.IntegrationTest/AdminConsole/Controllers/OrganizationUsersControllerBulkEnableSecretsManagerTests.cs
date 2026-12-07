using System.Net;
using Bit.Api.AdminConsole.Models.Request.Organizations;
using Bit.Api.AdminConsole.Models.Response.Organizations;
using Bit.Api.IntegrationTest.Factories;
using Bit.Api.IntegrationTest.Helpers;
using Bit.Api.Models.Response;
using Bit.Core;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.BulkEnableSecretsManager;
using Bit.Core.Billing.Enums;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Models.Api;
using Bit.Core.Models.Data;
using Bit.Core.Repositories;
using Bit.Core.Settings;
using Bitwarden.Server.Sdk.Features;
using NSubstitute;
using Xunit;
using V2_UpdateUserCommand = Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.UpdateUser.v2;

namespace Bit.Api.IntegrationTest.AdminConsole.Controllers;

public class OrganizationUsersControllerBulkEnableSecretsManagerTests
    : IClassFixture<ApiApplicationFactory>, IAsyncLifetime
{
    private readonly ApiApplicationFactory _factory;
    private readonly HttpClient _client;
    private readonly LoginHelper _loginHelper;

    private Organization _organization = null!;
    private string _ownerEmail = null!;
    private GlobalSettings _globalSettings = null!;

    private const int _smSeats = 1;

    public OrganizationUsersControllerBulkEnableSecretsManagerTests(ApiApplicationFactory apiFactory)
    {
        _factory = apiFactory;
        _factory.SubstituteService<IFeatureService>(featureService =>
            featureService.IsEnabled(FeatureFlagKeys.MembersTableV2).Returns(true));
        _client = _factory.CreateClient();
        _loginHelper = new LoginHelper(_factory, _client);
    }

    public async Task InitializeAsync()
    {
        _globalSettings = _factory.GetService<GlobalSettings>();
        _globalSettings.SelfHosted = false;
        // The feature service substitute is shared across this class's tests, so a test that turns the flag off
        // would otherwise leave it off for the next one.
        _factory.GetService<IFeatureService>().IsEnabled(FeatureFlagKeys.MembersTableV2).Returns(true);

        _ownerEmail = $"sh-sm-enable-{Guid.NewGuid()}@bitwarden.com";
        await _factory.LoginWithNewAccount(_ownerEmail);

        (_organization, var owner) = await OrganizationTestHelpers.SignUpAsync(_factory,
            plan: PlanType.EnterpriseAnnually, ownerEmail: _ownerEmail, passwordManagerSeats: 5,
            paymentMethod: PaymentMethodType.Card);

        // Single SM seat, occupied by the owner: no headroom for another member.
        var organizationRepository = _factory.GetService<IOrganizationRepository>();
        _organization.UseSecretsManager = true;
        _organization.SmSeats = _smSeats;
        await organizationRepository.ReplaceAsync(_organization);

        var organizationUserRepository = _factory.GetService<IOrganizationUserRepository>();
        owner.AccessSecretsManager = true;
        await organizationUserRepository.ReplaceAsync(owner);
    }

    [Fact]
    public async Task BulkEnableSecretsManager_WhenSelfHostedAndSeatsInsufficient_DoesNotChangeSmSeats()
    {
        var (_, member) = await OrganizationTestHelpers.CreateNewUserWithAccountAsync(_factory, _organization.Id,
            OrganizationUserType.User);

        await _loginHelper.LoginAsync(_ownerEmail);

        _globalSettings.SelfHosted = true;

        var request = new OrganizationUserBulkRequestModel { Ids = [member.Id] };

        var response = await _client.PutAsJsonAsync(
            $"organizations/{_organization.Id}/users/enable-secrets-manager", request);

        // Self-host is rejected up front before any billing call, so seats are untouched.
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var content = await response.Content.ReadAsStringAsync();
        Assert.Contains("Cannot autoscale on a self-hosted instance.", content);

        var organizationRepository = _factory.GetService<IOrganizationRepository>();
        var reloadedOrganization = await organizationRepository.GetByIdAsync(_organization.Id);
        Assert.Equal(_smSeats, reloadedOrganization!.SmSeats);

        var organizationUserRepository = _factory.GetService<IOrganizationUserRepository>();
        var reloadedMember = await organizationUserRepository.GetByIdAsync(member.Id);
        Assert.False(reloadedMember!.AccessSecretsManager);
    }

    [Fact]
    public async Task BulkEnableSecretsManagerVNext_WhenMembersTableV2IsOff_ReturnsNotFound()
    {
        await _loginHelper.LoginAsync(_ownerEmail);

        var member = await CreateMemberAsync();
        _factory.GetService<IFeatureService>().IsEnabled(FeatureFlagKeys.MembersTableV2).Returns(false);

        var response = await PutEnableSecretsManagerVNextAsync(member.Id);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await AssertAccessSecretsManagerAsync(member, false);
    }

    [Fact]
    public async Task BulkEnableSecretsManagerVNext_GrantsAccessToEveryMember()
    {
        await SetSmSeatsAsync(10);
        await _loginHelper.LoginAsync(_ownerEmail);

        var firstMember = await CreateMemberAsync();
        var secondMember = await CreateMemberAsync();

        var response = await PutEnableSecretsManagerVNextAsync(firstMember.Id, secondMember.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var rows = await ReadRowsAsync(response);
        Assert.Equal(2, rows.Count);
        Assert.Equal(string.Empty, rows[firstMember.Id]);
        Assert.Equal(string.Empty, rows[secondMember.Id]);
        await AssertAccessSecretsManagerAsync(firstMember, true);
        await AssertAccessSecretsManagerAsync(secondMember, true);
    }

    [Fact]
    public async Task BulkEnableSecretsManagerVNext_ReturnsARowPerIdAndGrantsOnlyMembersThatCanHaveAccess()
    {
        await SetSmSeatsAsync(10);
        await _loginHelper.LoginAsync(_ownerEmail);

        var member = await CreateMemberAsync();
        var alreadyEnabledMember = await CreateMemberAsync();
        await GrantSecretsManagerAsync(alreadyEnabledMember);
        var revokedMember = await CreateMemberAsync();
        await _factory.GetService<IOrganizationUserRepository>()
            .RevokeAsync(revokedMember.Id, RevocationReason.Manual);
        // A second organization owned by the same account, so the request is authorized for the first one only.
        var (otherOrganization, _) = await OrganizationTestHelpers.SignUpAsync(_factory,
            plan: PlanType.EnterpriseAnnually, ownerEmail: _ownerEmail, passwordManagerSeats: 5,
            paymentMethod: PaymentMethodType.Card);
        var otherOrgMember = await CreateMemberAsync(otherOrganization.Id);
        var unknownId = Guid.NewGuid();

        var response = await PutEnableSecretsManagerVNextAsync(member.Id, alreadyEnabledMember.Id, revokedMember.Id,
            otherOrgMember.Id, unknownId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var rows = await ReadRowsAsync(response);
        Assert.Equal(5, rows.Count);
        Assert.Equal(string.Empty, rows[member.Id]);
        Assert.Equal(new AlreadyHasSecretsManagerAccess().Message, rows[alreadyEnabledMember.Id]);
        Assert.Equal(new CannotGrantSecretsManagerToRevokedUser().Message, rows[revokedMember.Id]);
        Assert.Equal(new OrganizationUserNotFound().Message, rows[otherOrgMember.Id]);
        Assert.Equal(new OrganizationUserNotFound().Message, rows[unknownId]);
        await AssertAccessSecretsManagerAsync(member, true);
        await AssertAccessSecretsManagerAsync(revokedMember, false);
        await AssertAccessSecretsManagerAsync(otherOrgMember, false);
    }

    [Fact]
    public async Task BulkEnableSecretsManagerVNext_WhenSelfHostedAndSeatsInsufficient_ReturnsBadRequestAndDoesNotGrant()
    {
        await _loginHelper.LoginAsync(_ownerEmail);

        var member = await CreateMemberAsync();

        _globalSettings.SelfHosted = true;

        var response = await PutEnableSecretsManagerVNextAsync(member.Id);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ErrorResponseModel>();
        Assert.NotNull(error);
        Assert.Equal(new V2_UpdateUserCommand.CannotAutoscaleSecretsManagerSeatsOnSelfHost().Message, error.Message);
        var reloadedOrganization = await _factory.GetService<IOrganizationRepository>().GetByIdAsync(_organization.Id);
        Assert.Equal(_smSeats, reloadedOrganization!.SmSeats);
        await AssertAccessSecretsManagerAsync(member, false);
    }

    [Theory]
    [InlineData(OrganizationUserType.User)]
    [InlineData(OrganizationUserType.Custom)]
    public async Task BulkEnableSecretsManagerVNext_WithoutManageUsersPermission_ReturnsForbidden(
        OrganizationUserType userType)
    {
        await SetSmSeatsAsync(10);

        var (callerEmail, _) = await OrganizationTestHelpers.CreateNewUserWithAccountAsync(_factory,
            _organization.Id, userType, new Permissions { ManageUsers = false });
        await _loginHelper.LoginAsync(callerEmail);

        var member = await CreateMemberAsync();

        var response = await PutEnableSecretsManagerVNextAsync(member.Id);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await AssertAccessSecretsManagerAsync(member, false);
    }

    public Task DisposeAsync()
    {
        _globalSettings.SelfHosted = false;
        _client.Dispose();
        return Task.CompletedTask;
    }

    private Task<HttpResponseMessage> PutEnableSecretsManagerVNextAsync(params Guid[] organizationUserIds) =>
        _client.PutAsJsonAsync($"organizations/{_organization.Id}/users/enable-secrets-manager/vnext",
            new OrganizationUserBulkRequestModel { Ids = organizationUserIds });

    private static async Task<Dictionary<Guid, string>> ReadRowsAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<ListResponseModel<OrganizationUserBulkResponseModel>>())!
            .Data.ToDictionary(row => row.Id, row => row.Error);

    private async Task<OrganizationUser> CreateMemberAsync(Guid? organizationId = null)
    {
        var email = $"sm-enable-member-{Guid.NewGuid()}@example.com";
        await _factory.LoginWithNewAccount(email);
        return await OrganizationTestHelpers.CreateUserAsync(_factory, organizationId ?? _organization.Id, email,
            OrganizationUserType.User);
    }

    private async Task SetSmSeatsAsync(int? value)
    {
        _organization.SmSeats = value;
        await _factory.GetService<IOrganizationRepository>().ReplaceAsync(_organization);
    }

    private async Task GrantSecretsManagerAsync(OrganizationUser organizationUser)
    {
        organizationUser.AccessSecretsManager = true;
        await _factory.GetService<IOrganizationUserRepository>().ReplaceAsync(organizationUser);
    }

    private async Task AssertAccessSecretsManagerAsync(OrganizationUser organizationUser, bool expected)
    {
        var reloaded = await _factory.GetService<IOrganizationUserRepository>().GetByIdAsync(organizationUser.Id);
        Assert.NotNull(reloaded);
        Assert.Equal(expected, reloaded.AccessSecretsManager);
    }
}

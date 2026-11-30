using System.Net;
using Bit.Api.AdminConsole.Models.Request.Organizations;
using Bit.Api.AdminConsole.Models.Response.Organizations;
using Bit.Api.IntegrationTest.Factories;
using Bit.Api.IntegrationTest.Helpers;
using Bit.Api.Models.Response;
using Bit.Core;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.UpdateUser.v2;
using Bit.Core.Billing.Constants;
using Bit.Core.Billing.Enums;
using Bit.Core.Billing.Pricing;
using Bit.Core.Billing.Services;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Models.Data;
using Bit.Core.Repositories;
using Bit.Core.Settings;
using Bitwarden.Server.Sdk.Environment;
using Bitwarden.Server.Sdk.Features;
using NSubstitute;
using Stripe;
using Xunit;
using V1_RestoreUserCommand = Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.RestoreUser.v1;
using V2_BulkEnablePamCommand = Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.BulkEnablePam.v2;

namespace Bit.Api.IntegrationTest.AdminConsole.Controllers;

public class OrganizationUsersControllerBulkEnablePamTests
    : IClassFixture<ApiApplicationFactory>, IAsyncLifetime
{
    private readonly ApiApplicationFactory _factory;
    private readonly HttpClient _client;
    private readonly LoginHelper _loginHelper;

    private const string _subscriptionId = "sub_integration_test";
    private const string _privilegedControlsSeatItemId = "si_privileged_controls_seats";

    private Organization _organization = null!;
    private string _ownerEmail = null!;
    private GlobalSettings _globalSettings = null!;
    private IStripeAdapter _stripeAdapter = null!;

    public OrganizationUsersControllerBulkEnablePamTests(ApiApplicationFactory apiFactory)
    {
        _factory = apiFactory;
        _factory.SubstituteService<IStripeAdapter>(_ => { });
        _factory.SubstituteService<IFeatureService>(featureService =>
        {
            featureService.IsEnabled(FeatureFlagKeys.PM39883_Pam_Billing_Support).Returns(true);
            featureService.IsEnabled(FeatureFlagKeys.MembersTableV2).Returns(true);
        });
        _factory.SubstituteService<IBitwardenEnvironment>(environment => environment.SelfHosted.Returns(false));
        _client = _factory.CreateClient();
        _loginHelper = new LoginHelper(_factory, _client);
    }

    public async Task InitializeAsync()
    {
        _globalSettings = _factory.GetService<GlobalSettings>();
        // The settings and environment substitute are shared across this class's tests, so a test that switches to
        // self-hosted would otherwise leave it on for the next one.
        SetSelfHosted(false);
        // The feature service substitute is shared across this class's tests, so a test that turns a flag off
        // would otherwise leave it off for the next one.
        _factory.GetService<IFeatureService>().IsEnabled(FeatureFlagKeys.PM39883_Pam_Billing_Support).Returns(true);
        _factory.GetService<IFeatureService>().IsEnabled(FeatureFlagKeys.MembersTableV2).Returns(true);

        _ownerEmail = $"bulk-enable-pam-{Guid.NewGuid()}@bitwarden.com";
        await _factory.LoginWithNewAccount(_ownerEmail);
        (_organization, _) = await OrganizationTestHelpers.SignUpAsync(_factory, plan: PlanType.EnterpriseAnnually,
            ownerEmail: _ownerEmail, passwordManagerSeats: 5, paymentMethod: PaymentMethodType.Card);
        _organization.GatewaySubscriptionId = _subscriptionId;
        await _factory.GetService<IOrganizationRepository>().ReplaceAsync(_organization);

        var plan = await _factory.GetService<IPricingClient>().GetPlanOrThrow(PlanType.EnterpriseAnnually);
        var subscription = BuildSubscriptionWithPrivilegedControlsSeats(plan.PrivilegedControls.StripeSeatPlanId);
        _stripeAdapter = _factory.GetService<IStripeAdapter>();
        _stripeAdapter.ClearReceivedCalls();
        _stripeAdapter.GetSubscriptionAsync(_subscriptionId, Arg.Any<SubscriptionGetOptions>()).Returns(subscription);
        _stripeAdapter.UpdateSubscriptionAsync(_subscriptionId, Arg.Any<SubscriptionUpdateOptions>()).Returns(subscription);
    }

    public Task DisposeAsync()
    {
        SetSelfHosted(false);
        _client.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task BulkEnablePam_GrantsAccessAndLeavesMembersThatAlreadyHaveItUntouched()
    {
        await SetUsePamAsync(true);
        await _loginHelper.LoginAsync(_ownerEmail);

        var member = await CreateMemberAsync();
        var alreadyEnabledMember = await CreateMemberAsync();
        await GrantPamAsync(alreadyEnabledMember);

        var response = await _client.PutAsJsonAsync($"organizations/{_organization.Id}/users/enable-pam",
            new OrganizationUserBulkRequestModel { Ids = [member.Id, alreadyEnabledMember.Id] });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await AssertAccessPamAsync(member, true);
        await AssertAccessPamAsync(alreadyEnabledMember, true);
    }

    [Fact]
    public async Task BulkEnablePam_WhenOrganizationDoesNotUsePam_ReturnsBadRequestAndPersistsNothing()
    {
        await SetUsePamAsync(false);
        await _loginHelper.LoginAsync(_ownerEmail);

        var member = await CreateMemberAsync();

        var response = await _client.PutAsJsonAsync($"organizations/{_organization.Id}/users/enable-pam",
            new OrganizationUserBulkRequestModel { Ids = [member.Id] });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(new PamNotEnabled().Message, await response.Content.ReadAsStringAsync());
        await AssertAccessPamAsync(member, false);
    }

    [Fact]
    public async Task BulkEnablePam_WhenEveryMemberAlreadyHasAccess_ReturnsBadRequest()
    {
        await SetUsePamAsync(true);
        await _loginHelper.LoginAsync(_ownerEmail);

        var member = await CreateMemberAsync();
        await GrantPamAsync(member);

        var response = await _client.PutAsJsonAsync($"organizations/{_organization.Id}/users/enable-pam",
            new OrganizationUserBulkRequestModel { Ids = [member.Id] });

        // The empty-set check runs before the UsePam check, so this is "Users invalid." rather than the PAM error.
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(new V1_RestoreUserCommand.UsersInvalid().Message, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task BulkEnablePam_DoesNotGrantAccessToMembersOfAnotherOrganization()
    {
        await SetUsePamAsync(true);
        await _loginHelper.LoginAsync(_ownerEmail);

        var member = await CreateMemberAsync();

        // A second organization owned by the same account, so the request is authorized for the first one only.
        var (otherOrganization, _) = await OrganizationTestHelpers.SignUpAsync(_factory,
            plan: PlanType.EnterpriseAnnually, ownerEmail: _ownerEmail, passwordManagerSeats: 5,
            paymentMethod: PaymentMethodType.Card);
        var otherOrgMember = await CreateMemberAsync(otherOrganization.Id);

        var response = await _client.PutAsJsonAsync($"organizations/{_organization.Id}/users/enable-pam",
            new OrganizationUserBulkRequestModel { Ids = [member.Id, otherOrgMember.Id] });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await AssertAccessPamAsync(member, true);
        await AssertAccessPamAsync(otherOrgMember, false);
    }

    [Fact]
    public async Task BulkEnablePam_GrantsAccessToInvitedAndRevokedMembers()
    {
        await SetUsePamAsync(true);
        await _loginHelper.LoginAsync(_ownerEmail);

        // The endpoint filters on AccessPam only, so members who cannot currently use the access are still granted it.
        var invitedMember = await CreateMemberAsync(status: OrganizationUserStatusType.Invited);
        var revokedMember = await CreateMemberAsync();
        await _factory.GetService<IOrganizationUserRepository>()
            .RevokeAsync(revokedMember.Id, RevocationReason.Manual);

        var response = await _client.PutAsJsonAsync($"organizations/{_organization.Id}/users/enable-pam",
            new OrganizationUserBulkRequestModel { Ids = [invitedMember.Id, revokedMember.Id] });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await AssertAccessPamAsync(invitedMember, true);
        await AssertAccessPamAsync(revokedMember, true);
    }

    [Fact]
    public async Task BulkEnablePam_WithUnknownIds_ReturnsBadRequest()
    {
        await SetUsePamAsync(true);
        await _loginHelper.LoginAsync(_ownerEmail);

        var response = await _client.PutAsJsonAsync($"organizations/{_organization.Id}/users/enable-pam",
            new OrganizationUserBulkRequestModel { Ids = [Guid.NewGuid()] });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(new V1_RestoreUserCommand.UsersInvalid().Message, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task BulkEnablePam_WithEmptyIds_ReturnsModelStateBadRequest()
    {
        await SetUsePamAsync(true);
        await _loginHelper.LoginAsync(_ownerEmail);

        var response = await _client.PutAsJsonAsync($"organizations/{_organization.Id}/users/enable-pam",
            new OrganizationUserBulkRequestModel { Ids = [] });

        // Ids is [Required, MinLength(1)], so this is rejected by model validation before the endpoint runs.
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("model state is invalid", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task BulkEnablePam_WhenSelfHostedAndSeatsInsufficient_DoesNotGrant()
    {
        await SetPamSeatsAsync(1);
        await SetUsePamAsync(true);
        await _loginHelper.LoginAsync(_ownerEmail);

        var seatHolder = await CreateMemberAsync();
        await GrantPamAsync(seatHolder);
        var member = await CreateMemberAsync();

        SetSelfHosted(true);

        var response = await _client.PutAsJsonAsync($"organizations/{_organization.Id}/users/enable-pam",
            new OrganizationUserBulkRequestModel { Ids = [member.Id] });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Cannot autoscale Privileged Controls seats on a self-hosted instance.",
            await response.Content.ReadAsStringAsync());
        await AssertAccessPamAsync(member, false);
    }

    [Fact]
    public async Task BulkEnablePam_WhenCloudAndSeatsInsufficient_AutoscalesAndGrants()
    {
        await SetPamSeatsAsync(1);
        await SetUsePamAsync(true);
        await _loginHelper.LoginAsync(_ownerEmail);

        var seatHolder = await CreateMemberAsync();
        await GrantPamAsync(seatHolder);
        var member = await CreateMemberAsync();

        SetSelfHosted(false);

        var response = await _client.PutAsJsonAsync($"organizations/{_organization.Id}/users/enable-pam",
            new OrganizationUserBulkRequestModel { Ids = [member.Id] });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await AssertAccessPamAsync(member, true);
        var reloadedOrganization = await _factory.GetService<IOrganizationRepository>().GetByIdAsync(_organization.Id);
        Assert.Equal(2, reloadedOrganization!.PamSeats);
        await _stripeAdapter.Received(1).UpdateSubscriptionAsync(_subscriptionId,
            Arg.Is<SubscriptionUpdateOptions>(options => options.Items.Any(item =>
                item.Id == _privilegedControlsSeatItemId && item.Quantity == 2)));
    }

    [Fact]
    public async Task BulkEnablePam_WhenCloudFlagOffAndSeatsInsufficient_DoesNotGrant()
    {
        await SetPamSeatsAsync(1);
        await SetUsePamAsync(true);
        await _loginHelper.LoginAsync(_ownerEmail);

        var seatHolder = await CreateMemberAsync();
        await GrantPamAsync(seatHolder);
        var member = await CreateMemberAsync();

        SetSelfHosted(false);
        _factory.GetService<IFeatureService>().IsEnabled(FeatureFlagKeys.PM39883_Pam_Billing_Support).Returns(false);

        var response = await _client.PutAsJsonAsync($"organizations/{_organization.Id}/users/enable-pam",
            new OrganizationUserBulkRequestModel { Ids = [member.Id] });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Your organization has no Privileged Controls seats available. Contact sales for more seats.",
            await response.Content.ReadAsStringAsync());
        await AssertAccessPamAsync(member, false);
        await _stripeAdapter.DidNotReceiveWithAnyArgs().UpdateSubscriptionAsync(default!, default!);
    }

    [Theory]
    [InlineData(OrganizationUserType.User)]
    [InlineData(OrganizationUserType.Custom)]
    public async Task BulkEnablePam_WithoutManageUsersPermission_ReturnsForbidden(OrganizationUserType userType)
    {
        await SetUsePamAsync(true);

        var (callerEmail, _) = await OrganizationTestHelpers.CreateNewUserWithAccountAsync(_factory,
            _organization.Id, userType, new Permissions { ManageUsers = false });
        await _loginHelper.LoginAsync(callerEmail);

        var member = await CreateMemberAsync();

        var response = await _client.PutAsJsonAsync($"organizations/{_organization.Id}/users/enable-pam",
            new OrganizationUserBulkRequestModel { Ids = [member.Id] });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await AssertAccessPamAsync(member, false);
    }

    [Fact]
    public async Task BulkEnablePamVNext_WhenMembersTableV2IsOff_ReturnsNotFound()
    {
        await SetUsePamAsync(true);
        await _loginHelper.LoginAsync(_ownerEmail);

        var member = await CreateMemberAsync();
        _factory.GetService<IFeatureService>().IsEnabled(FeatureFlagKeys.MembersTableV2).Returns(false);

        var response = await PutEnablePamVNextAsync(member.Id);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await AssertAccessPamAsync(member, false);
    }

    [Fact]
    public async Task BulkEnablePamVNext_ReturnsARowPerIdAndGrantsOnlyMembersThatCanHaveAccess()
    {
        await SetUsePamAsync(true);
        await _loginHelper.LoginAsync(_ownerEmail);

        var member = await CreateMemberAsync();
        var alreadyEnabledMember = await CreateMemberAsync();
        await GrantPamAsync(alreadyEnabledMember);
        var revokedMember = await CreateMemberAsync();
        await _factory.GetService<IOrganizationUserRepository>()
            .RevokeAsync(revokedMember.Id, RevocationReason.Manual);
        // A second organization owned by the same account, so the request is authorized for the first one only.
        var (otherOrganization, _) = await OrganizationTestHelpers.SignUpAsync(_factory,
            plan: PlanType.EnterpriseAnnually, ownerEmail: _ownerEmail, passwordManagerSeats: 5,
            paymentMethod: PaymentMethodType.Card);
        var otherOrgMember = await CreateMemberAsync(otherOrganization.Id);
        var unknownId = Guid.NewGuid();

        var response = await PutEnablePamVNextAsync(member.Id, alreadyEnabledMember.Id, revokedMember.Id,
            otherOrgMember.Id, unknownId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var rows = await ReadRowsAsync(response);
        Assert.Equal(5, rows.Count);
        Assert.Equal(string.Empty, rows[member.Id]);
        Assert.Equal(new V2_BulkEnablePamCommand.AlreadyHasPamAccess().Message, rows[alreadyEnabledMember.Id]);
        Assert.Equal(new V2_BulkEnablePamCommand.CannotGrantPamToRevokedUser().Message, rows[revokedMember.Id]);
        Assert.Equal(new V2_BulkEnablePamCommand.OrganizationUserNotFound().Message, rows[otherOrgMember.Id]);
        Assert.Equal(new V2_BulkEnablePamCommand.OrganizationUserNotFound().Message, rows[unknownId]);
        await AssertAccessPamAsync(member, true);
        await AssertAccessPamAsync(revokedMember, false);
        await AssertAccessPamAsync(otherOrgMember, false);
    }

    [Fact]
    public async Task BulkEnablePamVNext_WhenOrganizationDoesNotUsePam_ReturnsPamNotEnabledForEveryMemberAndGrantsNobody()
    {
        await SetUsePamAsync(false);
        await _loginHelper.LoginAsync(_ownerEmail);

        var member = await CreateMemberAsync();
        var otherMember = await CreateMemberAsync();

        var response = await PutEnablePamVNextAsync(member.Id, otherMember.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var rows = await ReadRowsAsync(response);
        Assert.Equal(new PamNotEnabled().Message, rows[member.Id]);
        Assert.Equal(new PamNotEnabled().Message, rows[otherMember.Id]);
        await AssertAccessPamAsync(member, false);
        await AssertAccessPamAsync(otherMember, false);
    }

    [Fact]
    public async Task BulkEnablePamVNext_WhenSelfHostedAndSeatsInsufficient_ReturnsBadRequestAndDoesNotGrant()
    {
        await SetPamSeatsAsync(1);
        await SetUsePamAsync(true);
        await _loginHelper.LoginAsync(_ownerEmail);

        var seatHolder = await CreateMemberAsync();
        await GrantPamAsync(seatHolder);
        var member = await CreateMemberAsync();

        SetSelfHosted(true);

        var response = await PutEnablePamVNextAsync(member.Id);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Cannot autoscale Privileged Controls seats on a self-hosted instance.",
            await response.Content.ReadAsStringAsync());
        await AssertAccessPamAsync(member, false);
    }

    [Theory]
    [InlineData(OrganizationUserType.User)]
    [InlineData(OrganizationUserType.Custom)]
    public async Task BulkEnablePamVNext_WithoutManageUsersPermission_ReturnsForbidden(OrganizationUserType userType)
    {
        await SetUsePamAsync(true);

        var (callerEmail, _) = await OrganizationTestHelpers.CreateNewUserWithAccountAsync(_factory,
            _organization.Id, userType, new Permissions { ManageUsers = false });
        await _loginHelper.LoginAsync(callerEmail);

        var member = await CreateMemberAsync();

        var response = await PutEnablePamVNextAsync(member.Id);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await AssertAccessPamAsync(member, false);
    }

    private Task<HttpResponseMessage> PutEnablePamVNextAsync(params Guid[] organizationUserIds) =>
        _client.PutAsJsonAsync($"organizations/{_organization.Id}/users/enable-pam/vnext",
            new OrganizationUserBulkRequestModel { Ids = organizationUserIds });

    private static async Task<Dictionary<Guid, string>> ReadRowsAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<ListResponseModel<OrganizationUserBulkResponseModel>>())!
            .Data.ToDictionary(row => row.Id, row => row.Error);

    /// <summary>
    /// An active, paid subscription that bills one Privileged Controls seat.
    /// </summary>
    private static Subscription BuildSubscriptionWithPrivilegedControlsSeats(string privilegedControlsSeatPriceId) =>
        new()
        {
            Id = _subscriptionId,
            Status = StripeConstants.SubscriptionStatus.Active,
            CollectionMethod = StripeConstants.CollectionMethod.ChargeAutomatically,
            Customer = new Customer { Id = "cus_integration_test" },
            Items = new StripeList<SubscriptionItem>
            {
                Data =
                [
                    new SubscriptionItem
                    {
                        Id = _privilegedControlsSeatItemId,
                        Quantity = 1,
                        Price = new Price
                        {
                            Id = privilegedControlsSeatPriceId,
                            Recurring = new PriceRecurring { Interval = StripeConstants.Intervals.Year },
                            Metadata = new Dictionary<string, string>
                            {
                                [StripeConstants.MetadataKeys.PurchasableReference] =
                                    StripeConstants.PurchasableReferences.PrivilegedControlsSeat
                            }
                        }
                    }
                ]
            }
        };

    private async Task<OrganizationUser> CreateMemberAsync(Guid? organizationId = null,
        OrganizationUserStatusType status = OrganizationUserStatusType.Confirmed)
    {
        var email = $"bulk-enable-pam-member-{Guid.NewGuid()}@bitwarden.com";
        await _factory.LoginWithNewAccount(email);
        return await OrganizationTestHelpers.CreateUserAsync(_factory, organizationId ?? _organization.Id, email,
            OrganizationUserType.User, userStatusType: status);
    }

    // Billing reads self-hosted from the environment and the rest of the server reads it from settings, so the tests
    // switch both together.
    private void SetSelfHosted(bool selfHosted)
    {
        _globalSettings.SelfHosted = selfHosted;
        _factory.GetService<IBitwardenEnvironment>().SelfHosted.Returns(selfHosted);
    }

    private async Task SetUsePamAsync(bool value)
    {
        _organization.UsePam = value;
        await _factory.GetService<IOrganizationRepository>().ReplaceAsync(_organization);
    }

    private async Task SetPamSeatsAsync(int? value)
    {
        _organization.PamSeats = value;
        await _factory.GetService<IOrganizationRepository>().ReplaceAsync(_organization);
    }

    private async Task GrantPamAsync(OrganizationUser organizationUser)
    {
        organizationUser.AccessPam = true;
        await _factory.GetService<IOrganizationUserRepository>().ReplaceAsync(organizationUser);
    }

    private async Task AssertAccessPamAsync(OrganizationUser organizationUser, bool expected)
    {
        var reloaded = await _factory.GetService<IOrganizationUserRepository>().GetByIdAsync(organizationUser.Id);
        Assert.NotNull(reloaded);
        Assert.Equal(expected, reloaded.AccessPam);
    }
}

using System.Net;
using Bit.Api.IntegrationTest.Factories;
using Bit.Api.IntegrationTest.Helpers;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Enums.Provider;
using Bit.Core.Billing.Enums;
using Bit.Core.Enums;
using Bit.Core.Models.Data;
using Bit.Core.Repositories;
using Bit.Test.Common.Helpers;
using Xunit;

namespace Bit.Api.IntegrationTest.KeyManagement;

public class OrganizationKeyIdEndpointTests : IClassFixture<ApiApplicationFactory>, IAsyncLifetime
{
    private const string _organizationKeyId = "0123456789abcdef0123456789abcdef";
    private const string _otherOrganizationKeyId = "fedcba9876543210fedcba9876543210";
    private const string _wrappedOrganizationKey =
        "4.AOs41Hd8OQiCPXjyJKCiDA==";

    private readonly HttpClient _client;
    private readonly ApiApplicationFactory _factory;
    private readonly LoginHelper _loginHelper;
    private readonly IOrganizationRepository _organizationRepository;
    private readonly IOrganizationUserRepository _organizationUserRepository;

    private string _ownerEmail = null!;
    private Organization _organization = null!;

    public OrganizationKeyIdEndpointTests(ApiApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
        _loginHelper = new LoginHelper(_factory, _client);
        _organizationRepository = _factory.GetService<IOrganizationRepository>();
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
    public async Task SetOrganizationKeyId_MalformedKeyId_BadRequest()
    {
        await _loginHelper.LoginAsync(_ownerEmail);

        var response = await _client.PostAsJsonAsync(OrganizationKeyIdUri(),
            RequestFor("not-a-key-id"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertOrganizationKeyIdAsync(null);
    }

    [Theory]
    [InlineData(OrganizationUserType.User)]
    [InlineData(OrganizationUserType.Custom)]
    public async Task SetOrganizationKeyId_NotOwnerOrAdmin_ForbiddenAndKeyIdIsUnchanged(
        OrganizationUserType type)
    {
        var memberEmail = $"integration-test{Guid.NewGuid()}@bitwarden.com";
        await _factory.LoginWithNewAccount(memberEmail);
        await OrganizationTestHelpers.CreateUserAsync(_factory, _organization.Id, memberEmail, type,
            permissions: type == OrganizationUserType.Custom
                ? new Permissions { ManageResetPassword = true, ManageUsers = true }
                : null);
        await _loginHelper.LoginAsync(memberEmail);

        var response = await _client.PostAsJsonAsync(OrganizationKeyIdUri(), RequestFor(_organizationKeyId));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await AssertOrganizationKeyIdAsync(null);
    }

    [Fact]
    public async Task SetOrganizationKeyId_ProviderAdmin_ForbiddenAndKeyIdIsUnchanged()
    {
        var providerAdminEmail = $"integration-test{Guid.NewGuid()}@bitwarden.com";
        await _factory.LoginWithNewAccount(providerAdminEmail);
        var provider = await ProviderTestHelpers.CreateProviderAndLinkToOrganizationAsync(
            _factory, _organization.Id, ProviderType.Msp);
        await ProviderTestHelpers.CreateProviderUserAsync(_factory, provider.Id, providerAdminEmail,
            ProviderUserType.ProviderAdmin);
        await _loginHelper.LoginAsync(providerAdminEmail);

        var response = await _client.PostAsJsonAsync(OrganizationKeyIdUri(), RequestFor(_organizationKeyId));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await AssertOrganizationKeyIdAsync(null);
    }

    [Theory]
    [InlineData(OrganizationUserType.Owner)]
    [InlineData(OrganizationUserType.Admin)]
    public async Task SetOrganizationKeyId_OwnerOrAdmin_StoresTheKeyId(OrganizationUserType type)
    {
        await LoginAsMemberWithOrganizationKeyAsync(type);

        var response = await _client.PostAsJsonAsync(OrganizationKeyIdUri(), RequestFor(_organizationKeyId));

        await Assert.SuccessResponseAsync(response);
        await AssertOrganizationKeyIdAsync(_organizationKeyId);
    }

    [Theory]
    [InlineData(OrganizationUserType.Owner)]
    [InlineData(OrganizationUserType.Admin)]
    public async Task SetOrganizationKeyId_OwnerOrAdmin_SyncReturnsTheKeyId(OrganizationUserType type)
    {
        await LoginAsMemberWithOrganizationKeyAsync(type);

        var syncBefore = await _client.GetAsync("/sync");
        await Assert.SuccessResponseAsync(syncBefore);
        Assert.Contains("\"organizationKeyId\":null", await syncBefore.Content.ReadAsStringAsync());

        var response = await _client.PostAsJsonAsync(OrganizationKeyIdUri(), RequestFor(_organizationKeyId));
        await Assert.SuccessResponseAsync(response);

        var syncAfter = await _client.GetAsync("/sync");
        await Assert.SuccessResponseAsync(syncAfter);
        Assert.Contains($"\"organizationKeyId\":\"{_organizationKeyId}\"",
            await syncAfter.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task SetOrganizationKeyId_AdminWithoutTheOrganizationKey_BadRequestAndKeyIdIsUnchanged()
    {
        var adminEmail = $"integration-test{Guid.NewGuid()}@bitwarden.com";
        await _factory.LoginWithNewAccount(adminEmail);
        var admin = await OrganizationTestHelpers.CreateUserAsync(_factory, _organization.Id, adminEmail,
            OrganizationUserType.Admin);
        admin.Key = null;
        await _organizationUserRepository.ReplaceAsync(admin);
        await _loginHelper.LoginAsync(adminEmail);

        var response = await _client.PostAsJsonAsync(OrganizationKeyIdUri(), RequestFor(_organizationKeyId));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertOrganizationKeyIdAsync(null);
    }

    [Fact]
    public async Task SetOrganizationKeyId_SameKeyIdTwice_SucceedsBothTimes()
    {
        await _loginHelper.LoginAsync(_ownerEmail);

        var first = await _client.PostAsJsonAsync(OrganizationKeyIdUri(), RequestFor(_organizationKeyId));
        var second = await _client.PostAsJsonAsync(OrganizationKeyIdUri(), RequestFor(_organizationKeyId));

        await Assert.SuccessResponseAsync(first);
        await Assert.SuccessResponseAsync(second);
        await AssertOrganizationKeyIdAsync(_organizationKeyId);
    }

    [Fact]
    public async Task SetOrganizationKeyId_DifferentKeyIdAfterBackfill_ConflictAndKeyIdIsUnchanged()
    {
        await _loginHelper.LoginAsync(_ownerEmail);
        var first = await _client.PostAsJsonAsync(OrganizationKeyIdUri(), RequestFor(_organizationKeyId));
        await Assert.SuccessResponseAsync(first);

        var second = await _client.PostAsJsonAsync(OrganizationKeyIdUri(), RequestFor(_otherOrganizationKeyId));

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        await AssertOrganizationKeyIdAsync(_organizationKeyId);
    }

    [Fact]
    public async Task SetOrganizationKeyId_OrganizationIdIsNotAGuid_NotFound()
    {
        await _loginHelper.LoginAsync(_ownerEmail);

        var response = await _client.PostAsJsonAsync("/organizations/not-a-guid/keys/organization-key-id",
            RequestFor(_organizationKeyId));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await AssertOrganizationKeyIdAsync(null);
    }

    private string OrganizationKeyIdUri() =>
        $"/organizations/{_organization.Id}/keys/organization-key-id";

    private static object RequestFor(string organizationKeyId) => new { organizationKeyId };

    private async Task LoginAsMemberWithOrganizationKeyAsync(OrganizationUserType type)
    {
        var email = $"integration-test{Guid.NewGuid()}@bitwarden.com";
        await _factory.LoginWithNewAccount(email);
        var organizationUser = await OrganizationTestHelpers.CreateUserAsync(_factory, _organization.Id, email, type);
        organizationUser.Key = _wrappedOrganizationKey;
        await _organizationUserRepository.ReplaceAsync(organizationUser);
        await _loginHelper.LoginAsync(email);
    }

    private async Task AssertOrganizationKeyIdAsync(string? expected)
    {
        var organization = await _organizationRepository.GetByIdAsync(_organization.Id);
        Assert.NotNull(organization);
        Assert.Equal(expected, organization.OrganizationKeyId);
    }
}

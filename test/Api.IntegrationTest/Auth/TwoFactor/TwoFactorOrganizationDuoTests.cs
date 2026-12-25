using System.Net;
using System.Text.Json;
using Bit.Api.Auth.Models.Request;
using Bit.Api.IntegrationTest.Factories;
using Bit.Api.IntegrationTest.Helpers;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models.Business.Tokenables;
using Bit.Core.Auth.Services;
using Bit.Core.Auth.UserFeatures.TwoFactorAuth;
using Bit.Core.Billing.Enums;
using Bit.Core.Enums;
using Bit.Core.Models.Data;
using Bit.Core.Repositories;
using Bit.Core.Tokens;
using NSubstitute;
using Xunit;
using static Bit.Api.IntegrationTest.Auth.Helpers.TwoFactorTestHelpers;

namespace Bit.Api.IntegrationTest.Auth.TwoFactor;

public class TwoFactorOrganizationDuoTests : IClassFixture<ApiApplicationFactory>, IAsyncLifetime
{
    private readonly HttpClient _client;
    private readonly ApiApplicationFactory _factory;
    private readonly LoginHelper _loginHelper;
    private readonly IUserRepository _userRepository;
    private readonly IOrganizationRepository _organizationRepository;
    private readonly IDataProtectorTokenFactory<TwoFactorUserVerificationTokenable> _userVerificationTokenFactory;

    private string _userEmail = null!;

    public TwoFactorOrganizationDuoTests(ApiApplicationFactory factory)
    {
        _factory = factory;
        SubstituteTwoFactorProviderServices(_factory);
        _factory.SubstituteService<IDeleteTwoFactorWebAuthnCredentialCommand>(svc =>
            svc.DeleteTwoFactorWebAuthnCredentialAsync(default!, default).ReturnsForAnyArgs(true));
        _factory.SubstituteService<ITwoFactorEmailService>(_ => { });
        _client = factory.CreateClient();
        _loginHelper = new LoginHelper(_factory, _client);
        _userRepository = _factory.GetService<IUserRepository>();
        _organizationRepository = _factory.GetService<IOrganizationRepository>();
        _userVerificationTokenFactory = _factory.GetService<IDataProtectorTokenFactory<TwoFactorUserVerificationTokenable>>();
    }

    public async Task InitializeAsync()
    {
        _userEmail = $"two-factor-{Guid.NewGuid()}@bitwarden.com";
        await _factory.LoginWithNewAccount(_userEmail);
        await _loginHelper.LoginAsync(_userEmail);
    }

    public Task DisposeAsync()
    {
        _client.Dispose();
        return Task.CompletedTask;
    }

    /// <summary>
    /// The organization two-factor provider list returns <c>null</c> for the passkey review flag. Organizations can
    /// use only Duo for two-factor authentication, so they have no passkeys to review.
    /// </summary>
    [Fact]
    public async Task GetOrganizationProviders_Duo_WebAuthnKeysNeedReviewNull()
    {
        var (org, _) = await OrganizationTestHelpers.SignUpAsync(_factory,
            plan: PlanType.EnterpriseAnnually, ownerEmail: _userEmail, passwordManagerSeats: 1);
        // Refresh the user's JWT so org-membership claims are present for the organization admin check.
        await _loginHelper.LoginAsync(_userEmail);
        await EnrollOrganizationInDuo(org.Id);

        var response = await _client.GetAsync($"/organizations/{org.Id}/two-factor");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var provider = Assert.Single((await ReadJsonRootAsync(response)).GetProperty("data").EnumerateArray());
        Assert.Equal((int)TwoFactorProviderType.OrganizationDuo, provider.GetProperty("type").GetInt32());
        Assert.True(provider.GetProperty("enabled").GetBoolean());
        Assert.Equal(JsonValueKind.Null, provider.GetProperty("webAuthnKeysNeedReview").ValueKind);
    }

    [Fact]
    public async Task GetOrganizationDuo_ValidSecret_ReturnsTokenUsableForDelete()
    {
        var (org, _) = await OrganizationTestHelpers.SignUpAsync(_factory,
            plan: PlanType.EnterpriseAnnually, ownerEmail: _userEmail, passwordManagerSeats: 1);
        // Refresh the user's JWT so org-membership claims are present for the owner check.
        await _loginHelper.LoginAsync(_userEmail);
        await EnrollOrganizationInDuo(org.Id);

        var getResponse = await _client.PostAsJsonAsync(
            $"/organizations/{org.Id}/two-factor/get-duo",
            new { MasterPasswordHash = MasterPasswordHash });
        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
        var (enabled, uvToken) = await ReadEnabledAndUserVerificationTokenAsync(getResponse, "duo");
        Assert.True(enabled);
        Assert.False(string.IsNullOrEmpty(uvToken));

        var disableResponse = await SendJsonAsync(_client, HttpMethod.Delete,
            $"/organizations/{org.Id}/two-factor/duo",
            new TwoFactorOrganizationDuoDeleteRequestModel { UserVerificationToken = uvToken });
        Assert.Equal(HttpStatusCode.NoContent, disableResponse.StatusCode);

        var refreshedOrg = await _organizationRepository.GetByIdAsync(org.Id);
        Assert.Null(refreshedOrg!.GetTwoFactorProvider(TwoFactorProviderType.OrganizationDuo));
    }

    [Fact]
    public async Task PutOrganizationDuo_ValidToken_UpdatesProvider()
    {
        var (org, _) = await OrganizationTestHelpers.SignUpAsync(_factory,
            plan: PlanType.EnterpriseAnnually, ownerEmail: _userEmail, passwordManagerSeats: 1);
        await _loginHelper.LoginAsync(_userEmail);
        var getResponse = await _client.PostAsJsonAsync(
            $"/organizations/{org.Id}/two-factor/get-duo",
            new { MasterPasswordHash = MasterPasswordHash });
        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
        var (_, uvToken) = await ReadEnabledAndUserVerificationTokenAsync(getResponse, "duo");

        var response = await _client.PutAsJsonAsync(
            $"/organizations/{org.Id}/two-factor/duo",
            new TwoFactorDuoUpdateRequestModel
            {
                ClientId = new string('a', 20),
                ClientSecret = new string('b', 40),
                Host = "api-test.duosecurity.com",
                UserVerificationToken = uvToken,
            });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var refreshedOrg = await _organizationRepository.GetByIdAsync(org.Id);
        Assert.NotNull(refreshedOrg!.GetTwoFactorProvider(TwoFactorProviderType.OrganizationDuo));
    }

    [Fact]
    public async Task DeleteOrganizationDuo_CrossProviderToken_BadRequest()
    {
        // Token-binding check runs before the owner / org-membership check, so an
        // arbitrary org id is fine — the BadRequest fires first.
        var user = (await _userRepository.GetByEmailAsync(_userEmail))!;
        var duoToken = ProtectUserVerificationToken(_userVerificationTokenFactory, user, TwoFactorProviderType.Duo);

        var response = await SendJsonAsync(_client, HttpMethod.Delete,
            $"/organizations/{Guid.NewGuid()}/two-factor/duo",
            new TwoFactorOrganizationDuoDeleteRequestModel { UserVerificationToken = duoToken });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("User verification failed.", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData(OrganizationUserType.Admin, false)]
    [InlineData(OrganizationUserType.Custom, true)]
    public async Task OrganizationDuo_NonOwnerMember_NotFoundAndProvidersUnchanged(
        OrganizationUserType memberType, bool grantManagePolicies)
    {
        var (org, _) = await OrganizationTestHelpers.SignUpAsync(_factory,
            plan: PlanType.EnterpriseAnnually, ownerEmail: _userEmail, passwordManagerSeats: 5);
        var permissions = grantManagePolicies ? new Permissions { ManagePolicies = true } : null;
        var (memberEmail, _) = await OrganizationTestHelpers.CreateNewUserWithAccountAsync(
            _factory, org.Id, memberType, permissions);
        // Sign in before enrolling: once the organization has Duo, password sign-in requires it.
        await _loginHelper.LoginAsync(memberEmail);
        await EnrollOrganizationInDuo(org.Id);
        var providersBefore = (await _organizationRepository.GetByIdAsync(org.Id))!.TwoFactorProviders;
        var member = (await _userRepository.GetByEmailAsync(memberEmail))!;
        var uvToken = ProtectUserVerificationToken(
            _userVerificationTokenFactory, member, TwoFactorProviderType.OrganizationDuo);

        var getResponse = await _client.PostAsJsonAsync(
            $"/organizations/{org.Id}/two-factor/get-duo",
            new { MasterPasswordHash = MasterPasswordHash });
        var putResponse = await _client.PutAsJsonAsync(
            $"/organizations/{org.Id}/two-factor/duo",
            new TwoFactorDuoUpdateRequestModel
            {
                ClientId = new string('a', 20),
                ClientSecret = new string('b', 40),
                Host = "api-test.duosecurity.com",
                UserVerificationToken = uvToken,
            });
        var deleteResponse = await SendJsonAsync(_client, HttpMethod.Delete,
            $"/organizations/{org.Id}/two-factor/duo",
            new TwoFactorOrganizationDuoDeleteRequestModel { UserVerificationToken = uvToken });

        Assert.Equal(HttpStatusCode.NotFound, getResponse.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, putResponse.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, deleteResponse.StatusCode);
        var refreshedOrg = await _organizationRepository.GetByIdAsync(org.Id);
        Assert.Equal(providersBefore, refreshedOrg!.TwoFactorProviders);
        Assert.NotNull(refreshedOrg.GetTwoFactorProvider(TwoFactorProviderType.OrganizationDuo));
    }

    private Task EnrollOrganizationInDuo(Guid organizationId) =>
        SetOrganizationTwoFactorProvidersJsonAsync(
            _organizationRepository, organizationId, BuildOrganizationDuoProvidersJson());
}

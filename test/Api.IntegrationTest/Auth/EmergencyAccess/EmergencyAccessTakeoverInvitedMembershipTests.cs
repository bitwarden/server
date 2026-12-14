using Bit.Api.Auth.Models.Request;
using Bit.Api.IntegrationTest.Factories;
using Bit.Api.IntegrationTest.Helpers;
using Bit.Core;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.Auth.Entities;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Repositories;
using Bit.Core.Billing.Enums;
using Bit.Core.Billing.Services;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.KeyManagement.Models.Api.Request;
using Bit.Core.Platform.Push;
using Bit.Core.Repositories;
using NSubstitute;
using Xunit;
using IFeatureService = Bitwarden.Server.Sdk.Features.IFeatureService;

namespace Bit.Api.IntegrationTest.Auth.EmergencyAccess;

/// <summary>
/// A takeover removes the grantor from every organization they don't own. That includes an Invited member the
/// grantor is linked to through the organization's SSO, which has no UserId yet.
/// </summary>
public class EmergencyAccessTakeoverInvitedMembershipTests : IClassFixture<ApiApplicationFactory>, IAsyncLifetime
{
    private const string _masterKeyWrappedUserKey =
        "2.AOs41Hd8OQiCPXjyJKCiDA==|O6OHgt2U2hJGBSNGnimJmg==|iD33s8B69C8JhYYhSa4V1tArjvLr8eEaGqOV7BRo5Jk=";
    private const string _newMasterPasswordHash = "new_master_password_hash";

    private static readonly KdfRequestModel _kdf = new() { KdfType = KdfType.PBKDF2_SHA256, Iterations = 600_000 };

    private readonly HttpClient _client;
    private readonly ApiApplicationFactory _factory;
    private readonly LoginHelper _loginHelper;
    private readonly IFeatureService _featureService;
    private readonly IUserRepository _userRepository;
    private readonly IOrganizationUserRepository _organizationUserRepository;

    private Organization _organization = null!;
    private User _grantor = null!;
    private string _granteeEmail = null!;
    private Guid _emergencyAccessId;

    public EmergencyAccessTakeoverInvitedMembershipTests(ApiApplicationFactory factory)
    {
        _factory = factory;
        _factory.SubstituteService<IPushNotificationService>(_ => { });
        _factory.SubstituteService<IStripeSyncService>(_ => { });
        _factory.SubstituteService<IFeatureService>(_ => { });
        _client = factory.CreateClient();
        _loginHelper = new LoginHelper(_factory, _client);
        _featureService = _factory.GetService<IFeatureService>();
        _userRepository = _factory.GetService<IUserRepository>();
        _organizationUserRepository = _factory.GetService<IOrganizationUserRepository>();
    }

    public async Task InitializeAsync()
    {
        var suffix = Guid.NewGuid();
        var ownerEmail = $"ea-invited-owner-{suffix}@bitwarden.com";
        var grantorEmail = $"ea-invited-grantor-{suffix}@bitwarden.com";
        _granteeEmail = $"ea-invited-grantee-{suffix}@bitwarden.com";
        await _factory.LoginWithNewAccount(ownerEmail);
        await _factory.LoginWithNewAccount(grantorEmail);
        await _factory.LoginWithNewAccount(_granteeEmail);

        (_organization, _) = await OrganizationTestHelpers.SignUpAsync(_factory,
            plan: PlanType.EnterpriseAnnually, ownerEmail: ownerEmail,
            passwordManagerSeats: 5, paymentMethod: PaymentMethodType.Card);

        _grantor = (await _userRepository.GetByEmailAsync(grantorEmail))!;
        _grantor.Kdf = _kdf.KdfType;
        _grantor.KdfIterations = _kdf.Iterations;
        await _userRepository.ReplaceAsync(_grantor);

        var grantee = (await _userRepository.GetByEmailAsync(_granteeEmail))!;
        var emergencyAccess = await _factory.GetService<IEmergencyAccessRepository>().CreateAsync(
            new Core.Auth.Entities.EmergencyAccess
            {
                GrantorId = _grantor.Id,
                GranteeId = grantee.Id,
                Type = EmergencyAccessType.Takeover,
                Status = EmergencyAccessStatusType.RecoveryApproved,
                WaitTimeDays = 1,
                KeyEncrypted = _masterKeyWrappedUserKey,
            });
        _emergencyAccessId = emergencyAccess.Id;
    }

    public Task DisposeAsync()
    {
        _client.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task PostPassword_V2_InvitedOrgUserFoundBySsoLink_NotOrganizationOwner_RemovedFromOrganization()
    {
        _featureService.IsEnabled(FeatureFlagKeys.SsoJitProvisionValidOrgUser).Returns(true);
        var invitedOrgUser = await OrganizationTestHelpers.CreateUserAsync(_factory, _organization.Id,
            _grantor.Email, OrganizationUserType.User, userStatusType: OrganizationUserStatusType.Invited);
        await _factory.GetService<ISsoUserRepository>().CreateAsync(new SsoUser
        {
            UserId = _grantor.Id,
            OrganizationId = _organization.Id,
            ExternalId = $"external-{_grantor.Id}",
        });

        await _loginHelper.LoginAsync(_granteeEmail);
        var response = await _client.PostAsJsonAsync($"/emergency-access/{_emergencyAccessId}/password",
            new EmergencyAccessPasswordRequestModel
            {
                AuthenticationData = new MasterPasswordAuthenticationDataRequestModel
                {
                    Kdf = _kdf,
                    MasterPasswordAuthenticationHash = _newMasterPasswordHash,
                    Salt = _grantor.Email,
                },
                UnlockData = new MasterPasswordUnlockDataRequestModel
                {
                    Kdf = _kdf,
                    MasterKeyWrappedUserKey = _masterKeyWrappedUserKey,
                    Salt = _grantor.Email,
                },
            });

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        Assert.Null(await _organizationUserRepository.GetByIdAsync(invitedOrgUser.Id));
    }
}

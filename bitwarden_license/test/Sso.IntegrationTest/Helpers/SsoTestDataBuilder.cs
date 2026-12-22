using System.Security.Claims;
using System.Security.Cryptography.X509Certificates;
using Bit.Core;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.InviteUsers;
using Bit.Core.Auth.Entities;
using Bit.Core.Auth.Models.Data;
using Bit.Core.Auth.Repositories;
using Bit.Core.Billing.Enums;
using Bit.Core.Billing.Pricing;
using Bit.Core.Billing.Services;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Platform.Mail.Delivery;
using Bit.Core.Platform.Mail.Mailer;
using Bit.Core.Repositories;
using Bit.Core.Services;
using Bit.Core.Settings;
using Bit.Core.Test.Billing.Mocks;
using Bit.Sso.Models;
using Bitwarden.Server.Sdk.Environment;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using AuthenticationSchemes = Bit.Core.Auth.IdentityServer.AuthenticationSchemes;

namespace Bit.Sso.IntegrationTest.Helpers;

/// <summary>
/// Contains the factory, all entities created by <see cref="SsoTestDataBuilder"/>, and the email and provider user id
/// claimed by the mocked external login, for use in integration tests.
/// </summary>
public record SsoTestData(
    SsoApplicationFactory Factory,
    Organization? Organization,
    User? User,
    OrganizationUser? OrganizationUser,
    SsoConfig? SsoConfig,
    SsoUser? SsoUser,
    string? ClaimedEmail,
    string ProviderUserId);

/// <summary>
/// Builder for creating SSO test data with seeded database entities.
/// </summary>
public class SsoTestDataBuilder
{
    /// <summary>
    /// This UserIdentifier is a mock for the UserIdentifier we get from the External Identity Provider.
    /// </summary>
    private string? _userIdentifier;
    private string? _manualLinkingToken;
    private Action<Organization>? _organizationConfig;
    private Action<User>? _userConfig;
    private Action<OrganizationUser>? _orgUserConfig;
    private OrganizationUserStatusType _orgUserStatus = OrganizationUserStatusType.Confirmed;
    private Action<OrganizationUser>? _stagedOrgUserConfig;
    private Action<SsoConfig>? _ssoConfigConfig;
    private Action<SsoUser>? _ssoUserConfig;
    private readonly Dictionary<string, string?> _configuration = new();

    private bool _includeUser = false;
    private bool _includeSsoUser = false;
    private bool _includeOrganizationUser = false;
    private bool _includeStagedOrganizationUser = false;
    private bool _includeSsoConfig = false;
    private bool _successfulAuth = true;
    private bool _withNullEmail = false;
    private bool _isSelfHosted = false;
    private bool _isSelfHostedEnvironment = false;
    private bool _includeProviderUserId = true;
    private bool _isNativeClient = false;
    private bool _mockAutoscaleSuccess = false;
    private bool _mockAutoscalePartialFailure = false;
    private bool _mockSendOrganizationInvitesCommand = false;
    private bool _mockStripeAdapter = false;
    private bool _mockPricingClient = false;
    private Action<IStripeAdapter>? _stripeAdapterConfig;
    private X509Certificate2? _samlSigningCertificate;
    private bool? _wantAssertionsSignedFlagEnabled;
    private bool? _ssoJitProvisionValidOrgUserFlagEnabled;
    private bool? _rsa15DeprecationFlagEnabled;
    private bool? _enableStrictClaimTypeMatchingFlagEnabled;
    private int _rsa15DeprecationEmailCooldownInDays = 7;
    private bool _mockMailer = false;
    private IMailDeliveryService? _mailDeliveryService;
    private Func<string?, IEnumerable<Claim>>? _externalClaimsFactory;

    public SsoTestDataBuilder WithOrganization(Action<Organization> configure)
    {
        _organizationConfig = configure;
        return this;
    }

    public SsoTestDataBuilder WithUser(Action<User>? configure = null)
    {
        _includeUser = true;
        _userConfig = configure;
        return this;
    }

    public SsoTestDataBuilder WithOrganizationUser(Action<OrganizationUser>? configure = null,
        OrganizationUserStatusType status = OrganizationUserStatusType.Confirmed)
    {
        _includeOrganizationUser = true;
        _orgUserConfig = configure;
        _orgUserStatus = status;
        return this;
    }

    /// <summary>
    /// Seeds an OrganizationUser in <see cref="OrganizationUserStatusType.Staged"/> with
    /// <c>UserId = null</c> and <c>Email</c> matching the SSO-claimed email, mirroring
    /// the directory-import placeholder pattern. Does not seed a BW User — use in
    /// combination with an omitted <see cref="WithUser(Action{User}?)"/> to exercise
    /// the JIT-against-Staged path.
    /// </summary>
    public SsoTestDataBuilder WithStagedOrganizationUser(Action<OrganizationUser>? configure = null)
    {
        _includeStagedOrganizationUser = true;
        _stagedOrgUserConfig = configure;
        return this;
    }

    public SsoTestDataBuilder WithSsoConfig(Action<SsoConfig>? configure = null)
    {
        _includeSsoConfig = true;
        _ssoConfigConfig = configure;
        return this;
    }

    public SsoTestDataBuilder WithSsoUser(Action<SsoUser>? configure = null)
    {
        _includeSsoUser = true;
        _ssoUserConfig = configure;
        return this;
    }

    /// <summary>
    /// Overrides a host configuration entry. The override is applied before the host starts, so it
    /// also reaches values read while services are registered, which <see cref="AsSelfHosted"/>
    /// does not.
    /// </summary>
    /// <param name="key">The fully qualified setting name, using <c>:</c> between sections.</param>
    /// <param name="value">The value of the setting.</param>
    public SsoTestDataBuilder WithConfiguration(string key, string? value)
    {
        _configuration[key] = value;
        return this;
    }

    /// <summary>
    /// Replaces the <c>email</c> claim of the external authentication result with the claims that
    /// <paramref name="buildClaims"/> returns. The function receives the email address of the user that
    /// <see cref="WithUser"/> creates, so a test can put that address in any claim. The result keeps the
    /// subject claim and the name claim, and it adds the returned claims after them in the given order.
    /// </summary>
    public SsoTestDataBuilder WithExternalClaims(Func<string?, IEnumerable<Claim>> buildClaims)
    {
        _externalClaimsFactory = buildClaims;
        return this;
    }

    public SsoTestDataBuilder WithFailedAuthentication()
    {
        _successfulAuth = false;
        return this;
    }

    public SsoTestDataBuilder WithNullEmail()
    {
        _withNullEmail = true;
        return this;
    }

    public SsoTestDataBuilder WithUserIdentifier(string userIdentifier)
    {
        _userIdentifier = userIdentifier;
        return this;
    }

    /// <summary>
    /// Makes the external authentication result carry a manual SSO linking identifier,
    /// <c>{userId},{token}</c>, for the user that <see cref="WithUser"/> creates. The identifier is built
    /// when the request arrives, because the user ID exists only after the user is saved.
    /// </summary>
    public SsoTestDataBuilder WithManualLinkingToken(string token)
    {
        _manualLinkingToken = token;
        return this;
    }

    public SsoTestDataBuilder OmitProviderUserId()
    {
        _includeProviderUserId = false;
        return this;
    }

    public SsoTestDataBuilder AsSelfHosted()
    {
        _isSelfHosted = true;
        return this;
    }

    /// <summary>
    /// Substitutes <see cref="IBitwardenEnvironment"/> so that it reports a self-hosted instance.
    /// Billing commands read self-hosted from <see cref="IBitwardenEnvironment"/>, not from
    /// <see cref="IGlobalSettings"/>, so <see cref="AsSelfHosted"/> alone does not reach them.
    /// </summary>
    public SsoTestDataBuilder WithSelfHostedEnvironment()
    {
        _isSelfHostedEnvironment = true;
        return this;
    }

    /// <summary>
    /// Configures the test to simulate a native client (non-browser) OIDC flow.
    /// Native clients use custom URI schemes (e.g., "bitwarden://callback") instead of http/https.
    /// This causes ExternalCallback to return a View with 200 status instead of a redirect.
    /// </summary>
    public SsoTestDataBuilder AsNativeClient()
    {
        _isNativeClient = true;
        return this;
    }

    /// <summary>
    /// Enables the <see cref="FeatureFlagKeys.PM42982_WantAssertionsSigned"/> feature flag for the test.
    /// The multi-assertion signature verifier (<c>Saml2AssertionSignatureVerifier.EnsureAssertionsSigned</c>)
    /// is gated behind this flag, so tests exercising that path must opt in.
    /// </summary>
    public SsoTestDataBuilder WithPM42982WantAssertionsSignedFlag(bool enabled = true)
    {
        _wantAssertionsSignedFlagEnabled = enabled;
        return this;
    }

    /// <summary>
    /// Sets the <see cref="FeatureFlagKeys.SsoJitProvisionValidOrgUser"/> feature flag for the test.
    /// An unset flag is off.
    /// </summary>
    public SsoTestDataBuilder WithSsoJitProvisionValidOrgUserFlag(bool enabled = true)
    {
        _ssoJitProvisionValidOrgUserFlagEnabled = enabled;
        return this;
    }

    /// <summary>
    /// Sets the <see cref="FeatureFlagKeys.PM42283_Rsa15Deprecation"/> feature flag for the test.
    /// An unset flag is off.
    /// </summary>
    public SsoTestDataBuilder WithPM42283Rsa15DeprecationFlag(bool enabled = true)
    {
        _rsa15DeprecationFlagEnabled = enabled;
        return this;
    }

    /// <summary>
    /// Sets the <see cref="FeatureFlagKeys.PM43656_EnableStrictClaimTypeMatching"/> feature flag for the test.
    /// An unset flag is off, so every claim type matches by letters only. Remove this method with the feature flag.
    /// </summary>
    public SsoTestDataBuilder WithPM43656EnableStrictClaimTypeMatchingFlag(bool enabled = true)
    {
        _enableStrictClaimTypeMatchingFlagEnabled = enabled;
        return this;
    }

    /// <summary>
    /// Sets the minimum number of days between RSA 1.5 deprecation emails to one organization.
    /// A value of 0 or less turns the email off.
    /// </summary>
    public SsoTestDataBuilder WithRsa15DeprecationEmailCooldownInDays(int days)
    {
        _rsa15DeprecationEmailCooldownInDays = days;
        return this;
    }

    /// <summary>
    /// Substitutes <see cref="IMailer"/> so a test can observe the emails that the host sends,
    /// and no email is rendered or delivered. Also substitutes <see cref="IMailDeliveryService"/>
    /// with a service that is not <see cref="NoopMailDeliveryService"/>, unless the test sets
    /// a delivery service with <see cref="WithMailDeliveryService"/>.
    /// </summary>
    public SsoTestDataBuilder WithMockedMailer()
    {
        _mockMailer = true;
        return this;
    }

    /// <summary>
    /// Replaces the host's <see cref="IMailDeliveryService"/> with the given service. The real
    /// <see cref="IMailer"/> still renders each email.
    /// </summary>
    public SsoTestDataBuilder WithMailDeliveryService(IMailDeliveryService deliveryService)
    {
        _mailDeliveryService = deliveryService;
        return this;
    }

    /// <summary>
    /// Substitutes <see cref="ISendOrganizationInvitesCommand"/> so <c>SendInvitesAsync</c>
    /// no-ops instead of exercising the real mail pipeline. Use in tests that want to
    /// assert an invite was (or was not) issued, and to keep integration runs from
    /// touching the real email path.
    /// </summary>
    public SsoTestDataBuilder WithMockedSendOrganizationInvitesCommand()
    {
        _mockSendOrganizationInvitesCommand = true;
        return this;
    }

    /// <summary>
    /// Substitutes <see cref="IPricingClient"/> so that it returns plans from <see cref="MockPlans"/>,
    /// and no test calls the pricing service.
    /// </summary>
    public SsoTestDataBuilder WithMockedPricingClient()
    {
        _mockPricingClient = true;
        return this;
    }

    /// <summary>
    /// Substitutes <see cref="IStripeAdapter"/> so no test calls Stripe. The optional action
    /// configures the substitute, for example to make a subscription lookup throw.
    /// </summary>
    public SsoTestDataBuilder WithMockedStripeAdapter(Action<IStripeAdapter>? configure = null)
    {
        _mockStripeAdapter = true;
        _stripeAdapterConfig = configure;
        return this;
    }

    /// <summary>
    /// Substitutes <see cref="IOrganizationService"/> so <c>AutoAddSeatsAsync</c> succeeds
    /// without hitting the real billing gateway. Use to exercise the "at cap, autoscale
    /// succeeds" branch of the seat-availability check in integration.
    /// </summary>
    public SsoTestDataBuilder WithAutoscaleSucceeds()
    {
        _mockAutoscaleSuccess = true;
        return this;
    }

    /// <summary>
    /// Substitutes <see cref="IOrganizationService"/> so <c>AutoAddSeatsAsync</c> bumps
    /// <c>organization.Seats</c> by one and then throws. Exercises the catch-path
    /// mid-flight rollback branch that calls <c>AdjustSeatsAsync</c> to revert the
    /// partial mutation before rethrowing <c>NoSeatsAvailable</c>.
    /// </summary>
    public SsoTestDataBuilder WithAutoscalePartialFailure()
    {
        _mockAutoscalePartialFailure = true;
        return this;
    }

    /// <summary>
    /// Replaces the host's <see cref="SamlEnvironment"/> object. This method adds the certificate
    /// to <c>ServiceCertificates</c> as one entry with <c>Use = Both</c> and <c>Status = Current</c>.
    /// Without this method, <c>DynamicAuthenticationSchemeProvider.GetSaml2AuthenticationScheme</c>
    /// never adds a Service Provider (SP) certificate. Without this method, the published SP
    /// metadata has no <c>KeyDescriptor</c> elements.
    /// </summary>
    public SsoTestDataBuilder WithSamlSigningCertificate(X509Certificate2 cert)
    {
        _samlSigningCertificate = cert;
        return this;
    }

    public async Task<SsoTestData> BuildAsync()
    {
        // Create factory
        var factory = new SsoApplicationFactory();

        // Pre-generate IDs and values needed for auth mock (before accessing Services)
        var organizationId = Guid.NewGuid();
        var providerUserId = _includeProviderUserId ? Guid.NewGuid().ToString() : "";
        var userEmail = _withNullEmail ? null : $"user_{Guid.NewGuid()}@test.com";
        var userName = "TestUser";

        // The user row is saved after the host starts, so the authentication result reads it per request.
        User? user = null;

        // 1. Configure mocked authentication service BEFORE accessing Services
        factory.SubstituteService<IAuthenticationService>(authService =>
        {
            if (_successfulAuth)
            {
                authService.AuthenticateAsync(
                        Arg.Any<HttpContext>(),
                        AuthenticationSchemes.SsoExternalCookie)
                    .Returns(_ => MockSuccessfulAuthResult.Build(
                        organizationId,
                        providerUserId,
                        _externalClaimsFactory is null ? userEmail : null,
                        userName,
                        acrValue: null,
                        _manualLinkingToken is null ? _userIdentifier : $"{user!.Id},{_manualLinkingToken}",
                        _externalClaimsFactory?.Invoke(userEmail)));
            }
            else
            {
                authService.AuthenticateAsync(
                        Arg.Any<HttpContext>(),
                        AuthenticationSchemes.SsoExternalCookie)
                    .Returns(AuthenticateResult.Fail("simulated external authentication failure"));
            }
        });

        // 1.a Configure GlobalSettings
        factory.SubstituteService<IGlobalSettings>(globalSettings =>
        {
            globalSettings.SelfHosted.Returns(_isSelfHosted);
            globalSettings.Sso.Rsa15DeprecationEmailCooldownInDays = _rsa15DeprecationEmailCooldownInDays;
            globalSettings.Sso.Rsa15DeprecationDate = new GlobalSettings.SsoSettings().Rsa15DeprecationDate;
        });

        // 1.a.i Apply host configuration overrides requested by the test
        foreach (var (key, value) in _configuration)
        {
            factory.UpdateConfiguration(key, value);
        }

        // 1.a.ii Configure IBitwardenEnvironment, if the test requests a self-hosted environment
        if (_isSelfHostedEnvironment)
        {
            factory.SubstituteService<IBitwardenEnvironment>(environment =>
            {
                environment.SelfHosted.Returns(true);
            });
        }

        // 1.b Replace SamlEnvironment with a version that has a test SP signing certificate, if the test requests it
        if (_samlSigningCertificate != null)
        {
            var samlEnvironment = new SamlEnvironment();
            samlEnvironment.ServiceCertificates.Add(_samlSigningCertificate);
            factory.ConfigureServices(services =>
            {
                services.RemoveAll<SamlEnvironment>();
                services.AddSingleton(samlEnvironment);
            });
        }

        // 1.c Configure IIdentityServerInteractionService for native client flow
        if (_isNativeClient)
        {
            factory.SubstituteService<IIdentityServerInteractionService>(interaction =>
            {
                // Native clients have redirect URIs that don't start with http/https
                // e.g., "bitwarden://callback" or "com.bitwarden.app://callback"
                var authorizationRequest = new AuthorizationRequest
                {
                    RedirectUri = "bitwarden://sso-callback"
                };
                interaction.GetAuthorizationContextAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
                    .Returns(authorizationRequest);
            });
        }

        // 1.d Configure ISendOrganizationInvitesCommand for tests that exercise the invite path
        if (_mockSendOrganizationInvitesCommand)
        {
            factory.SubstituteService<ISendOrganizationInvitesCommand>(_ => { });
        }

        // 1.d.i Configure IStripeAdapter, if the test requests it
        if (_mockStripeAdapter)
        {
            factory.SubstituteService<IStripeAdapter>(stripeAdapter => _stripeAdapterConfig?.Invoke(stripeAdapter));
        }

        // 1.d.ii Configure IPricingClient, if the test requests it
        if (_mockPricingClient)
        {
            factory.SubstituteService<IPricingClient>(pricingClient =>
            {
                pricingClient.GetPlan(Arg.Any<PlanType>())
                    .Returns(callInfo => MockPlans.Get(callInfo.Arg<PlanType>()));
                pricingClient.GetPlanOrThrow(Arg.Any<PlanType>())
                    .Returns(callInfo => MockPlans.Get(callInfo.Arg<PlanType>()));
                pricingClient.ListPlans().Returns(MockPlans.Plans);
            });
        }

        // 1.e Configure IOrganizationService for autoscale-branch tests
        if (_mockAutoscaleSuccess)
        {
            factory.SubstituteService<IOrganizationService>(orgService =>
            {
                orgService.AutoAddSeatsAsync(Arg.Any<Organization>(), Arg.Any<int>())
                    .Returns(Task.CompletedTask);
            });
        }
        else if (_mockAutoscalePartialFailure)
        {
            factory.SubstituteService<IOrganizationService>(orgService =>
            {
                orgService
                    .When(x => x.AutoAddSeatsAsync(Arg.Any<Organization>(), Arg.Any<int>()))
                    .Do(callInfo =>
                    {
                        var org = callInfo.Arg<Organization>();
                        org.Seats = org.Seats!.Value + 1;
                        throw new Exception("simulated partial-autoscale failure");
                    });
            });
        }

        // 1.f Configure IFeatureService to reflect the feature flag the test requests. An unset flag is off.
        if (_wantAssertionsSignedFlagEnabled.HasValue
            || _ssoJitProvisionValidOrgUserFlagEnabled.HasValue
            || _rsa15DeprecationFlagEnabled.HasValue
            || _enableStrictClaimTypeMatchingFlagEnabled.HasValue)
        {
            factory.SubstituteService<Bitwarden.Server.Sdk.Features.IFeatureService>(svc =>
            {
                svc.IsEnabled(FeatureFlagKeys.PM42982_WantAssertionsSigned)
                    .Returns(_wantAssertionsSignedFlagEnabled ?? false);
                svc.IsEnabled(FeatureFlagKeys.SsoJitProvisionValidOrgUser)
                    .Returns(_ssoJitProvisionValidOrgUserFlagEnabled ?? false);
                svc.IsEnabled(FeatureFlagKeys.PM42283_Rsa15Deprecation)
                    .Returns(_rsa15DeprecationFlagEnabled ?? false);
                svc.IsEnabled(FeatureFlagKeys.PM43656_EnableStrictClaimTypeMatching)
                    .Returns(_enableStrictClaimTypeMatchingFlagEnabled ?? false);
            });
        }

        // 1.g Configure IMailer or IMailDeliveryService, if the test requests it
        if (_mockMailer)
        {
            factory.SubstituteService<IMailer>(_ => { });
            if (_mailDeliveryService is null)
            {
                factory.SubstituteService<IMailDeliveryService>(_ => { });
            }
        }

        if (_mailDeliveryService is { } mailDeliveryService)
        {
            factory.ConfigureServices(services =>
            {
                services.RemoveAll<IMailDeliveryService>();
                services.AddSingleton(mailDeliveryService);
            });
        }

        if (!_successfulAuth)
        {
            return new SsoTestData(factory, null!, null!, null!, null!, null!, userEmail, providerUserId);
        }

        // 2. Create Organization with defaults (using pre-generated ID)
        var organization = new Organization
        {
            Id = organizationId,
            Name = "Test Organization",
            BillingEmail = "billing@test.com",
            Plan = "Enterprise",
            Enabled = true,
            UseSso = true
        };
        _organizationConfig?.Invoke(organization);

        var orgRepo = factory.Services.GetRequiredService<IOrganizationRepository>();
        organization = await orgRepo.CreateAsync(organization);

        // 3. Create User with defaults (using pre-generated values)
        if (_includeUser)
        {
            user = new User
            {
                Email = userEmail ?? $"email_{Guid.NewGuid()}@test.dev",
                Name = userName,
                ApiKey = Guid.NewGuid().ToString(),
                SecurityStamp = Guid.NewGuid().ToString()
            };
            _userConfig?.Invoke(user);

            var userRepo = factory.Services.GetRequiredService<IUserRepository>();
            user = await userRepo.CreateAsync(user);
        }

        // 4. Create OrganizationUser linking them
        OrganizationUser? orgUser = null;
        if (_includeOrganizationUser)
        {
            orgUser = CreateOrganizationUser(organization.Id, user!, _orgUserStatus);
            _orgUserConfig?.Invoke(orgUser);

            var orgUserRepo = factory.Services.GetRequiredService<IOrganizationUserRepository>();
            orgUser = await orgUserRepo.CreateAsync(orgUser);
        }

        // 4.a Create Staged OrganizationUser (directory-import placeholder shape).
        if (_includeStagedOrganizationUser)
        {
            orgUser = OrganizationUser.CreateStaged(organization.Id, userEmail!, Guid.NewGuid().ToString(),
                OrganizationUserType.User);
            _stagedOrgUserConfig?.Invoke(orgUser);

            var orgUserRepo = factory.Services.GetRequiredService<IOrganizationUserRepository>();
            orgUser = await orgUserRepo.CreateAsync(orgUser);
        }

        // 4.a Create many OrganizationUser to test seat count logic
        if (organization.Seats > 1)
        {
            var orgUserRepo = factory.Services.GetRequiredService<IOrganizationUserRepository>();
            var userRepo = factory.Services.GetRequiredService<IUserRepository>();
            var additionalOrgUsers = new List<OrganizationUser>();
            for (var i = 1; i <= organization.Seats; i++)
            {
                var additionalUser = new User
                {
                    Email = $"additional_user_{i}_{Guid.NewGuid()}@test.dev",
                    Name = $"AdditionalUser{i}",
                    ApiKey = Guid.NewGuid().ToString(),
                    SecurityStamp = Guid.NewGuid().ToString()
                };
                var createdAdditionalUser = await userRepo.CreateAsync(additionalUser);

                additionalOrgUsers.Add(OrganizationUser.CreateConfirmed(organization.Id, createdAdditionalUser.Id,
                    "test-key", OrganizationUserType.User));
            }
            await orgUserRepo.CreateManyAsync(additionalOrgUsers);
        }

        // 5. Create SsoConfig, if ssoConfigConfig is not null
        SsoConfig? ssoConfig = null;
        if (_includeSsoConfig)
        {
            ssoConfig = new SsoConfig
            {
                OrganizationId = organizationId,
                Enabled = true
            };
            ssoConfig.SetData(new SsoConfigurationData());
            _ssoConfigConfig?.Invoke(ssoConfig);

            var ssoConfigRepo = factory.Services.GetRequiredService<ISsoConfigRepository>();
            ssoConfig = await ssoConfigRepo.CreateAsync(ssoConfig);
        }

        // 6. Optionally create SsoUser (using pre-generated providerUserId as ExternalId)
        SsoUser? ssoUser = null;
        if (_includeSsoUser)
        {
            ssoUser = new SsoUser
            {
                OrganizationId = organization.Id,
                UserId = user!.Id,
                ExternalId = providerUserId
            };
            _ssoUserConfig?.Invoke(ssoUser);

            var ssoUserRepo = factory.Services.GetRequiredService<ISsoUserRepository>();
            ssoUser = await ssoUserRepo.CreateAsync(ssoUser);
        }

        return new SsoTestData(factory, organization, user, orgUser, ssoConfig, ssoUser, userEmail, providerUserId);
    }

    private static OrganizationUser CreateOrganizationUser(Guid organizationId, User user,
        OrganizationUserStatusType status)
    {
        switch (status)
        {
            case OrganizationUserStatusType.Invited:
                // SSO JIT provisioning links Invited members by UserId today (PM-34092); the SSO login flow still
                // finds them that way until PM-45130.
                var invited = OrganizationUser.CreateInvited(organizationId, user.Email, OrganizationUserType.User);
                invited.UserId = user.Id;
                return invited;
            case OrganizationUserStatusType.Accepted:
                return OrganizationUser.CreateAccepted(organizationId, user.Id, OrganizationUserType.User);
            case OrganizationUserStatusType.Confirmed:
                return OrganizationUser.CreateConfirmed(organizationId, user.Id, "test-key", OrganizationUserType.User);
            case OrganizationUserStatusType.Revoked:
                var revoked = OrganizationUser.CreateConfirmed(organizationId, user.Id, "test-key",
                    OrganizationUserType.User);
                revoked.Revoke(RevocationReason.Manual);
                return revoked;
            default:
                throw new ArgumentOutOfRangeException(nameof(status), status, null);
        }
    }
}

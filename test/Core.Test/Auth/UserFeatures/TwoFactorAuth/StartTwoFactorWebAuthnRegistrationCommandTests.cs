using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models;
using Bit.Core.Auth.Services;
using Bit.Core.Auth.UserFeatures.TwoFactorAuth.Implementations;
using Bit.Core.Auth.Utilities;
using Bit.Core.Billing.Premium.Queries;
using Bit.Core.Entities;
using Bit.Core.Exceptions;
using Bit.Core.Services;
using Bit.Core.Settings;
using Bit.Core.Test.Auth.Services;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Fido2NetLib;
using Fido2NetLib.Objects;
using NSubstitute;
using Xunit;

namespace Bit.Core.Test.Auth.UserFeatures.TwoFactorAuth;

[SutProviderCustomize]
public class StartTwoFactorWebAuthnRegistrationCommandTests
{
    private static void SetupWebAuthnProvider(User user, int credentialCount)
    {
        var providers = new Dictionary<TwoFactorProviderType, TwoFactorProvider>();
        var metadata = new Dictionary<string, object>();

        // Add credentials as Key1, Key2, Key3, etc.
        for (var i = 1; i <= credentialCount; i++)
        {
            metadata[$"Key{i}"] = new TwoFactorProvider.WebAuthnData
            {
                Name = $"Key {i}",
                Descriptor = new PublicKeyCredentialDescriptor([(byte)i]),
                PublicKey = [(byte)i],
                UserHandle = [(byte)i],
                SignatureCounter = 0,
                CredType = "public-key",
                RegDate = DateTime.UtcNow,
                AaGuid = Guid.NewGuid()
            };
        }

        providers[TwoFactorProviderType.WebAuthn] = new TwoFactorProvider { Enabled = true, MetaData = metadata };

        user.SetTwoFactorProviders(providers);
    }

    [Theory]
    [BitAutoData(true)]
    [BitAutoData(false)]
    public async Task StartWebAuthnRegistrationAsync_BelowLimit_Succeeds(
        bool hasPremium, SutProvider<StartTwoFactorWebAuthnRegistrationCommand> sutProvider, User user)
    {
        // Arrange - User should have 1 available credential, determined by maximum allowed for tested Premium status.
        var maximumAllowedCredentialsGlobalSetting = new Core.Settings.GlobalSettings.WebAuthnSettings
        {
            PremiumMaximumAllowedCredentials = 10,
            NonPremiumMaximumAllowedCredentials = 5
        };

        sutProvider.GetDependency<IGlobalSettings>().WebAuthn = maximumAllowedCredentialsGlobalSetting;

        user.Premium = hasPremium;
        user.Id = Guid.NewGuid();
        user.Email = "test@example.com";

        sutProvider.GetDependency<IHasPremiumAccessQuery>().HasPremiumAccessAsync(user.Id).Returns(hasPremium);

        SetupWebAuthnProvider(user,
            credentialCount: hasPremium
                ? maximumAllowedCredentialsGlobalSetting.PremiumMaximumAllowedCredentials - 1
                : maximumAllowedCredentialsGlobalSetting.NonPremiumMaximumAllowedCredentials - 1);

        var mockFido2 = sutProvider.GetDependency<IFido2>();
        mockFido2.RequestNewCredential(Arg.Any<RequestNewCredentialParams>())
            .Returns(new CredentialCreateOptions
            {
                Challenge = [1, 2, 3],
                Rp = new PublicKeyCredentialRpEntity("example.com", "example.com", ""),
                User = new Fido2User { Id = user.Id.ToByteArray(), Name = user.Email, DisplayName = user.Name },
                PubKeyCredParams = []
            });

        // Act
        var result = await sutProvider.Sut.StartTwoFactorWebAuthnRegistrationAsync(user);

        // Assert
        Assert.NotNull(result);
        await sutProvider.GetDependency<IUserService>().Received(1)
            .UpdateTwoFactorProviderAsync(user, TwoFactorProviderType.WebAuthn, false);
    }

    /// <summary>
    /// "Start" provides the first half of a two-part process for registering a new WebAuthn 2FA credential.
    /// To provide the best (most aggressive) UX possible, "Start" performs boundary validation of the ability to engage
    /// in this flow based on current number of configured credentials. If the user is out of available credential slots,
    /// Start should throw a BadRequestException for the client to handle.
    /// </summary>
    [Theory]
    [BitAutoData(true)]
    [BitAutoData(false)]
    public async Task StartWebAuthnRegistrationAsync_ExceedsLimit_ThrowsBadRequestException(
        bool hasPremium, SutProvider<StartTwoFactorWebAuthnRegistrationCommand> sutProvider, User user)
    {
        // Arrange - User should have 1 available credential, determined by maximum allowed for tested Premium status.
        var maximumAllowedCredentialsGlobalSetting = new Core.Settings.GlobalSettings.WebAuthnSettings
        {
            PremiumMaximumAllowedCredentials = 10,
            NonPremiumMaximumAllowedCredentials = 5
        };

        sutProvider.GetDependency<IGlobalSettings>().WebAuthn = maximumAllowedCredentialsGlobalSetting;

        user.Premium = hasPremium;
        user.Id = Guid.NewGuid();
        user.Email = "test@example.com";

        sutProvider.GetDependency<IHasPremiumAccessQuery>().HasPremiumAccessAsync(user.Id).Returns(hasPremium);

        SetupWebAuthnProvider(user,
            credentialCount: hasPremium
                ? maximumAllowedCredentialsGlobalSetting.PremiumMaximumAllowedCredentials
                : maximumAllowedCredentialsGlobalSetting.NonPremiumMaximumAllowedCredentials);

        var mockFido2 = sutProvider.GetDependency<IFido2>();
        mockFido2.RequestNewCredential(Arg.Any<RequestNewCredentialParams>())
            .Returns(new CredentialCreateOptions
            {
                Challenge = [1, 2, 3],
                Rp = new PublicKeyCredentialRpEntity("example.com", "example.com", ""),
                User = new Fido2User { Id = user.Id.ToByteArray(), Name = user.Email, DisplayName = user.Name },
                PubKeyCredParams = []
            });

        // Act & Assert
        var exception = await Assert.ThrowsAsync<BadRequestException>(async () =>
            await sutProvider.Sut.StartTwoFactorWebAuthnRegistrationAsync(user));
        Assert.Equal(WebAuthnRegistrationErrorMessages.MaximumCredentialCountExceeded, exception.Message);
    }

    /// <summary>
    /// With an allowlist that leaves out EdDSA, the registration options keep the preference order and leave out every other
    /// algorithm, so the authenticator cannot select EdDSA.
    /// </summary>
    [Theory, BitAutoData]
    public async Task StartWebAuthnRegistrationAsync_AlgorithmAllowlist_AdvertisesOnlyAllowedAlgorithms(
        SutProvider<StartTwoFactorWebAuthnRegistrationCommand> sutProvider, User user)
    {
        // Arrange
        sutProvider.SetDependency<IWebAuthnAlgorithmPolicy>(
                WebAuthnAlgorithmPolicyTestHelpers.Create(WebAuthnAlgorithmPolicyTestHelpers.RestrictedAllowlist),
                WebAuthnAlgorithmPolicyTestHelpers.ParameterName)
            .Create();
        sutProvider.GetDependency<IGlobalSettings>().WebAuthn = new Core.Settings.GlobalSettings.WebAuthnSettings
        {
            PremiumMaximumAllowedCredentials = 10,
            NonPremiumMaximumAllowedCredentials = 5
        };
        user.Id = Guid.NewGuid();
        user.Email = "test@example.com";
        sutProvider.GetDependency<IHasPremiumAccessQuery>().HasPremiumAccessAsync(user.Id).Returns(false);
        SetupWebAuthnProvider(user, credentialCount: 0);
        sutProvider.GetDependency<IFido2>().RequestNewCredential(Arg.Any<RequestNewCredentialParams>())
            .Returns(new CredentialCreateOptions
            {
                Challenge = [1, 2, 3],
                Rp = new PublicKeyCredentialRpEntity("example.com", "example.com", ""),
                User = new Fido2User { Id = user.Id.ToByteArray(), Name = user.Email, DisplayName = user.Name },
                PubKeyCredParams = []
            });

        // Act
        await sutProvider.Sut.StartTwoFactorWebAuthnRegistrationAsync(user);

        // Assert
        sutProvider.GetDependency<IFido2>()
            .Received(1)
            .RequestNewCredential(Arg.Is<RequestNewCredentialParams>(p =>
                p.PubKeyCredParams.Select(c => c.Alg).SequenceEqual(WebAuthnAlgorithmPolicyTestHelpers.RestrictedPreferenceOrder())));
    }

    /// <summary>
    /// The registration options list the server's accepted key algorithms in preference order, so the authenticator
    /// creates the key with the first one it supports.
    /// </summary>
    [Theory, BitAutoData]
    public async Task StartWebAuthnRegistrationAsync_RequestsAlgorithmsInPreferenceOrder(
        SutProvider<StartTwoFactorWebAuthnRegistrationCommand> sutProvider, User user)
    {
        // Arrange - without an allowlist, the policy offers the whole preference order.
        sutProvider.SetDependency<IWebAuthnAlgorithmPolicy>(WebAuthnAlgorithmPolicyTestHelpers.Create(null),
            WebAuthnAlgorithmPolicyTestHelpers.ParameterName).Create();
        user.TwoFactorProviders = null;
        sutProvider.GetDependency<IGlobalSettings>().WebAuthn = new Core.Settings.GlobalSettings.WebAuthnSettings();
        var mockFido2 = sutProvider.GetDependency<IFido2>();
        mockFido2.RequestNewCredential(Arg.Any<RequestNewCredentialParams>())
            .Returns(new CredentialCreateOptions
            {
                Challenge = [1, 2, 3],
                Rp = new PublicKeyCredentialRpEntity("example.com", "example.com", ""),
                User = new Fido2User { Id = user.Id.ToByteArray(), Name = user.Email, DisplayName = user.Name },
                PubKeyCredParams = WebAuthnCredentialAlgorithms.PreferenceOrder
            });

        // Act
        await sutProvider.Sut.StartTwoFactorWebAuthnRegistrationAsync(user);

        // Assert
        mockFido2.Received(1).RequestNewCredential(Arg.Is<RequestNewCredentialParams>(p =>
            p.PubKeyCredParams.SequenceEqual(WebAuthnCredentialAlgorithms.PreferenceOrder)));
    }
}

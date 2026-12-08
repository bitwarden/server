using AutoFixture;
using Bit.Core.Auth.Entities;
using Bit.Core.Auth.Repositories;
using Bit.Core.Auth.UserFeatures.WebAuthnLogin.Implementations;
using Bit.Core.Auth.Utilities;
using Bit.Core.Entities;
using Bit.Core.Settings;
using Bit.Core.Utilities;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Bit.Test.Common.Fakes;
using Fido2NetLib;
using Fido2NetLib.Objects;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Bit.Core.Test.Auth.UserFeatures.WebAuthnLogin;

[SutProviderCustomize]
public class CreateWebAuthnLoginCredentialCommandTests
{
    [Theory, BitAutoData]
    internal async Task ExceedsExistingCredentialsLimit_ReturnsFalse(SutProvider<CreateWebAuthnLoginCredentialCommand> sutProvider, User user, CredentialCreateOptions options, AuthenticatorAttestationRawResponse response, Generator<WebAuthnCredential> credentialGenerator)
    {
        // Arrange
        var existingCredentials = credentialGenerator.Take(CreateWebAuthnLoginCredentialCommand.MaxCredentialsPerUser).ToList();
        sutProvider.GetDependency<IWebAuthnCredentialRepository>().GetManyByUserIdAsync(user.Id).Returns(existingCredentials);

        // Act
        var result = await sutProvider.Sut.CreateWebAuthnLoginCredentialAsync(user, "name", options, response, false, null, null, null);

        // Assert
        Assert.Null(result);
        await sutProvider.GetDependency<IWebAuthnCredentialRepository>().DidNotReceive().CreateAsync(Arg.Any<WebAuthnCredential>());
    }

    [Theory, BitAutoData]
    internal async Task DoesNotExceedExistingCredentialsLimit_CreatesCredential(SutProvider<CreateWebAuthnLoginCredentialCommand> sutProvider, User user, CredentialCreateOptions options, AuthenticatorAttestationRawResponse response, Generator<WebAuthnCredential> credentialGenerator)
    {
        // Arrange
        sutProvider.GetDependency<IGlobalSettings>().WebAuthn = new Core.Settings.GlobalSettings.WebAuthnSettings();
        var existingCredentials = credentialGenerator.Take(CreateWebAuthnLoginCredentialCommand.MaxCredentialsPerUser - 1).ToList();
        sutProvider.GetDependency<IWebAuthnCredentialRepository>().GetManyByUserIdAsync(user.Id).Returns(existingCredentials);
        sutProvider.GetDependency<IFido2>().MakeNewCredentialAsync(
            Arg.Any<MakeNewCredentialParams>(), Arg.Any<CancellationToken>()
        ).Returns(MakeCredentialResult());

        // Act
        var result = await sutProvider.Sut.CreateWebAuthnLoginCredentialAsync(user, "name", options, response, false, null, null, null);

        // Assert
        Assert.NotNull(result);
        await sutProvider.GetDependency<IWebAuthnCredentialRepository>().Received().CreateAsync(Arg.Any<WebAuthnCredential>());
    }

    [Theory, BitAutoData]
    internal async Task MakeNewCredentialAsyncThrows_ReturnsNull(SutProvider<CreateWebAuthnLoginCredentialCommand> sutProvider, User user, CredentialCreateOptions options, AuthenticatorAttestationRawResponse response, Generator<WebAuthnCredential> credentialGenerator)
    {
        // Arrange
        sutProvider.GetDependency<IGlobalSettings>().WebAuthn = new Core.Settings.GlobalSettings.WebAuthnSettings();
        var existingCredentials = credentialGenerator.Take(CreateWebAuthnLoginCredentialCommand.MaxCredentialsPerUser - 1).ToList();
        sutProvider.GetDependency<IWebAuthnCredentialRepository>().GetManyByUserIdAsync(user.Id).Returns(existingCredentials);
        sutProvider.GetDependency<IFido2>().MakeNewCredentialAsync(
            Arg.Any<MakeNewCredentialParams>(), Arg.Any<CancellationToken>()
        ).ThrowsAsync<Fido2VerificationException>();

        // Act
        var result = await sutProvider.Sut.CreateWebAuthnLoginCredentialAsync(user, "name", options, response, false, null, null, null);

        // Assert
        Assert.Null(result);
        await sutProvider.GetDependency<IWebAuthnCredentialRepository>().DidNotReceive().CreateAsync(Arg.Any<WebAuthnCredential>());
    }

    [Theory, BitAutoData]
    internal async Task ExcludedAlgorithm_RemovedFromOfferedAlgorithmsBeforeVerification(
        SutProvider<CreateWebAuthnLoginCredentialCommand> sutProvider, User user, CredentialCreateOptions options,
        AuthenticatorAttestationRawResponse response)
    {
        // Arrange
        sutProvider.GetDependency<IGlobalSettings>().WebAuthn = new Core.Settings.GlobalSettings.WebAuthnSettings
        {
            ExcludedRegistrationAlgorithms = ["ES256"],
        };
        options.PubKeyCredParams = [PubKeyCredParam.ES384, PubKeyCredParam.ES256];
        sutProvider.GetDependency<IWebAuthnCredentialRepository>().GetManyByUserIdAsync(user.Id).Returns([]);
        sutProvider.GetDependency<IFido2>().MakeNewCredentialAsync(
            Arg.Any<MakeNewCredentialParams>(), Arg.Any<CancellationToken>()
        ).Returns(MakeCredentialResult());

        // Act
        await sutProvider.Sut.CreateWebAuthnLoginCredentialAsync(user, "name", options, response, false, null, null, null);

        // Assert
        await sutProvider.GetDependency<IFido2>().Received(1).MakeNewCredentialAsync(
            Arg.Is<MakeNewCredentialParams>(p =>
                p.OriginalOptions.PubKeyCredParams.SequenceEqual(new[] { PubKeyCredParam.ES384 })),
            Arg.Any<CancellationToken>());
    }

    /// <summary>
    /// A registration that started before an algorithm was excluded cannot complete with a key of that algorithm.
    /// The real Fido2NetLib verifier checks a real attestation, so this shows that removing the algorithm from the
    /// stored options is enough to reject the key, also when no offered algorithm is left. Excluding a different
    /// algorithm does not affect the registration.
    /// </summary>
    [Theory]
    [BitAutoData("", false)]
    [BitAutoData("ES384", false)]
    [BitAutoData("ES256", true)]
    [BitAutoData("ES512,ES384,PS512,PS384,PS256,RS512,RS384,RS256,EdDSA,ES256", true)]
    internal async Task RegistrationStartedBeforeSettingsChange_RejectsKeyOnlyWhenAlgorithmExcluded(
        string excludedAlgorithms, bool rejected, User user)
    {
        // Arrange
        const string origin = "https://localhost:8080";
        var fido2 = new Fido2(new Fido2Configuration
        {
            ServerDomain = "localhost",
            ServerName = "Bitwarden",
            Origins = new HashSet<string> { origin },
        });
        var options = fido2.RequestNewCredential(new RequestNewCredentialParams
        {
            User = new Fido2User { Id = user.Id.ToByteArray(), Name = "user", DisplayName = "user" },
            ExcludeCredentials = [],
            AuthenticatorSelection = AuthenticatorSelection.Default,
            AttestationPreference = AttestationConveyancePreference.None,
            PubKeyCredParams = WebAuthnCredentialAlgorithms.PreferenceOrder,
        });
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.ES256);
        var attestation = authenticator.MakeAttestation(options.Challenge, "localhost", origin);

        var globalSettings = Substitute.For<IGlobalSettings>();
        globalSettings.WebAuthn = new Core.Settings.GlobalSettings.WebAuthnSettings
        {
            ExcludedRegistrationAlgorithms = excludedAlgorithms.Split(',', StringSplitOptions.RemoveEmptyEntries),
        };
        var repository = Substitute.For<IWebAuthnCredentialRepository>();
        repository.GetManyByUserIdAsync(user.Id).Returns([]);
        var sut = new CreateWebAuthnLoginCredentialCommand(fido2, globalSettings, repository);

        // Act
        var result = await sut.CreateWebAuthnLoginCredentialAsync(user, "name", options, attestation, false);

        // Assert
        if (rejected)
        {
            Assert.Null(result);
            await repository.DidNotReceiveWithAnyArgs().CreateAsync(default!);
        }
        else
        {
            Assert.NotNull(result);
            Assert.Equal(CoreHelpers.Base64UrlEncode(authenticator.GetCosePublicKey()), result.PublicKey);
        }
    }

    private RegisteredPublicKeyCredential MakeCredentialResult()
    {
        return new RegisteredPublicKeyCredential
        {
            AaGuid = new Guid(),
            SignCount = 0,
            Id = new Guid().ToByteArray(),
            AttestationFormat = "public-key",
            PublicKey = new byte[0],
            User = new Fido2User(),
        };
    }
}

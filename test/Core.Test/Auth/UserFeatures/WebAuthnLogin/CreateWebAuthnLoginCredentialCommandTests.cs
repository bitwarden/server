using AutoFixture;
using Bit.Core.Auth.Entities;
using Bit.Core.Auth.Repositories;
using Bit.Core.Auth.Services;
using Bit.Core.Auth.UserFeatures.WebAuthnLogin.Implementations;
using Bit.Core.Auth.Utilities;
using Bit.Core.Entities;
using Bit.Core.Exceptions;
using Bit.Core.Test.Auth.Services;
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
    internal async Task ExceedsExistingCredentialsLimit_ThrowsBadRequestException(SutProvider<CreateWebAuthnLoginCredentialCommand> sutProvider, User user, CredentialCreateOptions options, AuthenticatorAttestationRawResponse response, Generator<WebAuthnCredential> credentialGenerator)
    {
        // Arrange
        var existingCredentials = credentialGenerator.Take(CreateWebAuthnLoginCredentialCommand.MaxCredentialsPerUser).ToList();
        sutProvider.GetDependency<IWebAuthnCredentialRepository>().GetManyByUserIdAsync(user.Id).Returns(existingCredentials);

        // Act
        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.CreateWebAuthnLoginCredentialAsync(user, "name", options, response, false, null, null, null));

        // Assert
        Assert.Equal(WebAuthnRegistrationErrorMessages.MaximumCredentialCountExceeded, exception.Message);
        sutProvider.GetDependency<IWebAuthnAlgorithmPolicy>().DidNotReceiveWithAnyArgs().IsAttestationAllowed(default!);
        await sutProvider.GetDependency<IFido2>().DidNotReceiveWithAnyArgs()
            .MakeNewCredentialAsync(default!, default);
        await sutProvider.GetDependency<IWebAuthnCredentialRepository>().DidNotReceive().CreateAsync(Arg.Any<WebAuthnCredential>());
    }

    [Theory, BitAutoData]
    internal async Task DoesNotExceedExistingCredentialsLimit_CreatesCredential(SutProvider<CreateWebAuthnLoginCredentialCommand> sutProvider, User user, CredentialCreateOptions options, AuthenticatorAttestationRawResponse response, Generator<WebAuthnCredential> credentialGenerator)
    {
        // Arrange
        var existingCredentials = credentialGenerator.Take(CreateWebAuthnLoginCredentialCommand.MaxCredentialsPerUser - 1).ToList();
        sutProvider.GetDependency<IWebAuthnCredentialRepository>().GetManyByUserIdAsync(user.Id).Returns(existingCredentials);
        sutProvider.GetDependency<IWebAuthnAlgorithmPolicy>().IsAttestationAllowed(response).Returns(true);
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
    internal async Task MakeNewCredentialAsyncThrows_ThrowsBadRequestException(SutProvider<CreateWebAuthnLoginCredentialCommand> sutProvider, User user, CredentialCreateOptions options, AuthenticatorAttestationRawResponse response, Generator<WebAuthnCredential> credentialGenerator)
    {
        // Arrange
        var existingCredentials = credentialGenerator.Take(CreateWebAuthnLoginCredentialCommand.MaxCredentialsPerUser - 1).ToList();
        sutProvider.GetDependency<IWebAuthnCredentialRepository>().GetManyByUserIdAsync(user.Id).Returns(existingCredentials);
        sutProvider.GetDependency<IWebAuthnAlgorithmPolicy>().IsAttestationAllowed(response).Returns(true);
        sutProvider.GetDependency<IFido2>().MakeNewCredentialAsync(
            Arg.Any<MakeNewCredentialParams>(), Arg.Any<CancellationToken>()
        ).ThrowsAsync<Fido2VerificationException>();

        // Act
        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.CreateWebAuthnLoginCredentialAsync(user, "name", options, response, false, null, null, null));

        // Assert
        Assert.Equal(WebAuthnRegistrationErrorMessages.VerificationFailed, exception.Message);
        await sutProvider.GetDependency<IWebAuthnCredentialRepository>().DidNotReceive().CreateAsync(Arg.Any<WebAuthnCredential>());
    }

    [Theory, BitAutoData]
    internal async Task AlgorithmNotAllowed_ThrowsBadRequestException(SutProvider<CreateWebAuthnLoginCredentialCommand> sutProvider, User user, CredentialCreateOptions options, AuthenticatorAttestationRawResponse response, Generator<WebAuthnCredential> credentialGenerator)
    {
        // Arrange
        var existingCredentials = credentialGenerator.Take(CreateWebAuthnLoginCredentialCommand.MaxCredentialsPerUser - 1).ToList();
        sutProvider.GetDependency<IWebAuthnCredentialRepository>().GetManyByUserIdAsync(user.Id).Returns(existingCredentials);
        sutProvider.GetDependency<IWebAuthnAlgorithmPolicy>().IsAttestationAllowed(response).Returns(false);

        // Act
        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.CreateWebAuthnLoginCredentialAsync(user, "name", options, response, false, null, null, null));

        // Assert
        Assert.Equal(WebAuthnRegistrationErrorMessages.AlgorithmNotAllowed, exception.Message);
        await sutProvider.GetDependency<IFido2>().DidNotReceiveWithAnyArgs()
            .MakeNewCredentialAsync(default!, default);
        await sutProvider.GetDependency<IWebAuthnCredentialRepository>().DidNotReceive().CreateAsync(Arg.Any<WebAuthnCredential>());
    }

    /// <summary>
    /// Uses the real algorithm policy with a real attestation. A disallowed algorithm is rejected before
    /// fido2-net-lib parses the attestation.
    /// </summary>
    [Theory]
    [BitAutoData((string?)null, COSE.Algorithm.EdDSA, true)]
    [BitAutoData(WebAuthnAlgorithmPolicyTestHelpers.RestrictedAllowlist, COSE.Algorithm.ES256, true)]
    [BitAutoData(WebAuthnAlgorithmPolicyTestHelpers.RestrictedAllowlist, COSE.Algorithm.EdDSA, false)]
    internal async Task AlgorithmAllowlist_SendsOnlyAllowedAttestationToFido2(string? allowedAlgorithms,
        COSE.Algorithm algorithm, bool expectAllowed, SutProvider<CreateWebAuthnLoginCredentialCommand> sutProvider,
        User user, CredentialCreateOptions options)
    {
        // Arrange
        sutProvider.SetDependency<IWebAuthnAlgorithmPolicy>(WebAuthnAlgorithmPolicyTestHelpers.Create(allowedAlgorithms), WebAuthnAlgorithmPolicyTestHelpers.ParameterName)
            .Create();
        sutProvider.GetDependency<IWebAuthnCredentialRepository>().GetManyByUserIdAsync(user.Id)
            .Returns(new List<WebAuthnCredential>());
        sutProvider.GetDependency<IFido2>().MakeNewCredentialAsync(
            Arg.Any<MakeNewCredentialParams>(), Arg.Any<CancellationToken>()
        ).Returns(MakeCredentialResult());
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: algorithm);
        var attestation = authenticator.MakeAttestation(options.Challenge,
            WebAuthnAlgorithmPolicyTestHelpers.RpId, WebAuthnAlgorithmPolicyTestHelpers.Origin);

        // Act
        var exception = await Record.ExceptionAsync(() =>
            sutProvider.Sut.CreateWebAuthnLoginCredentialAsync(user, "name", options, attestation, false));

        // Assert
        if (expectAllowed)
        {
            Assert.Null(exception);
            await sutProvider.GetDependency<IFido2>().Received(1)
                .MakeNewCredentialAsync(Arg.Any<MakeNewCredentialParams>(), Arg.Any<CancellationToken>());
        }
        else
        {
            var badRequest = Assert.IsType<BadRequestException>(exception);
            Assert.Equal(WebAuthnRegistrationErrorMessages.AlgorithmNotAllowed, badRequest.Message);
            await sutProvider.GetDependency<IFido2>().DidNotReceiveWithAnyArgs()
                .MakeNewCredentialAsync(default!, default);
            await sutProvider.GetDependency<IWebAuthnCredentialRepository>().DidNotReceive()
                .CreateAsync(Arg.Any<WebAuthnCredential>());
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

using System.Buffers.Binary;
using System.Text;
using Bit.Core.Auth.Entities;
using Bit.Core.Auth.Repositories;
using Bit.Core.Auth.Services;
using Bit.Core.Auth.UserFeatures.WebAuthnLogin;
using Bit.Core.Auth.UserFeatures.WebAuthnLogin.Implementations;
using Bit.Core.Entities;
using Bit.Core.Exceptions;
using Bit.Core.Repositories;
using Bit.Core.Test.Auth.Services;
using Bit.Core.Utilities;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Bit.Test.Common.Fakes;
using Fido2NetLib;
using Fido2NetLib.Objects;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NSubstitute.ReturnsExtensions;
using Xunit;

namespace Bit.Core.Test.Auth.UserFeatures.WebAuthnLogin;

[SutProviderCustomize]
public class AssertWebAuthnLoginCredentialCommandTests
{
    [Theory, BitAutoData]
    internal async Task ChallengeNotCacheable_ThrowsBadRequestException(SutProvider<AssertWebAuthnLoginCredentialCommand> sutProvider, AssertionOptions options, AuthenticatorAssertionRawResponse response)
    {
        // Arrange
        sutProvider.GetDependency<IWebAuthnChallengeCacheProvider>()
            .TryMarkChallengeAsUsedAsync(options.Challenge)
            .Returns(false);

        // Act
        var result = async () => await sutProvider.Sut.AssertWebAuthnLoginCredential(options, response);

        // Assert
        await Assert.ThrowsAsync<BadRequestException>(result);
    }

    [Theory, BitAutoData]
    internal async Task InvalidUserHandle_ThrowsBadRequestException(SutProvider<AssertWebAuthnLoginCredentialCommand> sutProvider, AssertionOptions options, AuthenticatorAssertionRawResponse response)
    {
        // Arrange
        sutProvider.GetDependency<IWebAuthnChallengeCacheProvider>()
            .TryMarkChallengeAsUsedAsync(options.Challenge).Returns(true);
        response = WithUserHandle(response, Encoding.UTF8.GetBytes("invalid-user-handle"));

        // Act
        var result = async () => await sutProvider.Sut.AssertWebAuthnLoginCredential(options, response);

        // Assert
        await Assert.ThrowsAsync<BadRequestException>(result);
    }

    [Theory, BitAutoData]
    internal async Task UserNotFound_ThrowsBadRequestException(SutProvider<AssertWebAuthnLoginCredentialCommand> sutProvider, User user, AssertionOptions options, AuthenticatorAssertionRawResponse response)
    {
        // Arrange
        sutProvider.GetDependency<IWebAuthnChallengeCacheProvider>()
            .TryMarkChallengeAsUsedAsync(options.Challenge).Returns(true);
        response = WithUserHandle(response, user.Id.ToByteArray());
        sutProvider.GetDependency<IUserRepository>().GetByIdAsync(user.Id).ReturnsNull();

        // Act
        var result = async () => await sutProvider.Sut.AssertWebAuthnLoginCredential(options, response);

        // Assert
        await Assert.ThrowsAsync<BadRequestException>(result);
    }

    [Theory, BitAutoData]
    internal async Task NoMatchingCredentialExists_ThrowsBadRequestException(SutProvider<AssertWebAuthnLoginCredentialCommand> sutProvider, User user, AssertionOptions options, AuthenticatorAssertionRawResponse response)
    {
        // Arrange
        sutProvider.GetDependency<IWebAuthnChallengeCacheProvider>()
            .TryMarkChallengeAsUsedAsync(options.Challenge).Returns(true);
        response = WithUserHandle(response, user.Id.ToByteArray());
        sutProvider.GetDependency<IUserRepository>().GetByIdAsync(user.Id).Returns(user);
        sutProvider.GetDependency<IWebAuthnCredentialRepository>().GetManyByUserIdAsync(user.Id).Returns(new WebAuthnCredential[] { });

        // Act
        var result = async () => await sutProvider.Sut.AssertWebAuthnLoginCredential(options, response);

        // Assert
        await Assert.ThrowsAsync<BadRequestException>(result);
    }

    [Theory, BitAutoData]
    internal async Task AssertionFails_ThrowsBadRequestException(SutProvider<AssertWebAuthnLoginCredentialCommand> sutProvider, User user, AssertionOptions options, AuthenticatorAssertionRawResponse response, WebAuthnCredential credential)
    {
        // Arrange
        sutProvider.GetDependency<IWebAuthnChallengeCacheProvider>()
            .TryMarkChallengeAsUsedAsync(options.Challenge).Returns(true);
        var credentialId = Guid.NewGuid().ToByteArray();
        credential.CredentialId = CoreHelpers.Base64UrlEncode(credentialId);
        credential.PublicKey = CoreHelpers.Base64UrlEncode(Guid.NewGuid().ToByteArray());
        response = WithIdAndUserHandle(response, CoreHelpers.Base64UrlEncode(credentialId), user.Id.ToByteArray());
        sutProvider.GetDependency<IUserRepository>().GetByIdAsync(user.Id).Returns(user);
        sutProvider.GetDependency<IWebAuthnCredentialRepository>().GetManyByUserIdAsync(user.Id).Returns(new WebAuthnCredential[] { credential });
        sutProvider.GetDependency<IWebAuthnAlgorithmPolicy>().IsCredentialPublicKeyAllowed(Arg.Any<byte[]?>()).Returns(true);
        sutProvider.GetDependency<IWebAuthnAlgorithmPolicy>().IsAssertionAllowed(Arg.Any<AuthenticatorAssertionRawResponse>()).Returns(true);
        sutProvider.GetDependency<IFido2>().MakeAssertionAsync(Arg.Any<MakeAssertionParams>(), Arg.Any<CancellationToken>())
            .ThrowsAsync<Fido2VerificationException>();

        // Act
        var result = async () => await sutProvider.Sut.AssertWebAuthnLoginCredential(options, response);

        // Assert
        await Assert.ThrowsAsync<BadRequestException>(result);
    }

    [Theory, BitAutoData]
    internal async Task AssertionSucceeds_ReturnsUserAndCredential(SutProvider<AssertWebAuthnLoginCredentialCommand> sutProvider, User user, AssertionOptions options, AuthenticatorAssertionRawResponse response, WebAuthnCredential credential)
    {
        // Arrange
        sutProvider.GetDependency<IWebAuthnChallengeCacheProvider>()
            .TryMarkChallengeAsUsedAsync(options.Challenge).Returns(true);
        var credentialId = Guid.NewGuid().ToByteArray();
        credential.CredentialId = CoreHelpers.Base64UrlEncode(credentialId);
        credential.PublicKey = CoreHelpers.Base64UrlEncode(Guid.NewGuid().ToByteArray());
        response = WithIdAndUserHandle(response, CoreHelpers.Base64UrlEncode(credentialId), user.Id.ToByteArray());
        sutProvider.GetDependency<IUserRepository>().GetByIdAsync(user.Id).Returns(user);
        sutProvider.GetDependency<IWebAuthnCredentialRepository>().GetManyByUserIdAsync(user.Id).Returns(new WebAuthnCredential[] { credential });
        sutProvider.GetDependency<IWebAuthnAlgorithmPolicy>().IsCredentialPublicKeyAllowed(Arg.Any<byte[]?>()).Returns(true);
        sutProvider.GetDependency<IWebAuthnAlgorithmPolicy>().IsAssertionAllowed(Arg.Any<AuthenticatorAssertionRawResponse>()).Returns(true);
        sutProvider.GetDependency<IFido2>().MakeAssertionAsync(Arg.Any<MakeAssertionParams>(), Arg.Any<CancellationToken>())
            .Returns(new VerifyAssertionResult { CredentialId = credentialId, SignCount = 1 });

        // Act
        var result = await sutProvider.Sut.AssertWebAuthnLoginCredential(options, response);

        // Assert
        var (userResult, credentialResult) = result;
        Assert.Equal(user, userResult);
        Assert.Equal(credential, credentialResult);
    }

    /// <summary>
    /// Uses the real algorithm policy with a real stored key. A disallowed algorithm is rejected before
    /// fido2-net-lib imports the stored key to verify the signature.
    /// </summary>
    [Theory]
    [BitAutoData((string?)null, COSE.Algorithm.EdDSA, true)]
    [BitAutoData(WebAuthnAlgorithmPolicyTestHelpers.RestrictedAllowlist, COSE.Algorithm.ES256, true)]
    [BitAutoData(WebAuthnAlgorithmPolicyTestHelpers.RestrictedAllowlist, COSE.Algorithm.EdDSA, false)]
    internal async Task AlgorithmAllowlist_SendsOnlyAllowedStoredKeyToFido2(string? allowedAlgorithms,
        COSE.Algorithm algorithm, bool expectAllowed, SutProvider<AssertWebAuthnLoginCredentialCommand> sutProvider,
        User user, AssertionOptions options, WebAuthnCredential credential)
    {
        // Arrange
        sutProvider.SetDependency<IWebAuthnAlgorithmPolicy>(WebAuthnAlgorithmPolicyTestHelpers.Create(allowedAlgorithms), WebAuthnAlgorithmPolicyTestHelpers.ParameterName)
            .Create();
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: algorithm);
        sutProvider.GetDependency<IWebAuthnChallengeCacheProvider>()
            .TryMarkChallengeAsUsedAsync(options.Challenge).Returns(true);
        credential.CredentialId = CoreHelpers.Base64UrlEncode(authenticator.CredentialId);
        credential.PublicKey = CoreHelpers.Base64UrlEncode(authenticator.GetCosePublicKey());
        var response = authenticator.MakeAssertion(options.Challenge, WebAuthnAlgorithmPolicyTestHelpers.RpId,
            WebAuthnAlgorithmPolicyTestHelpers.Origin, user.Id.ToByteArray());
        sutProvider.GetDependency<IUserRepository>().GetByIdAsync(user.Id).Returns(user);
        sutProvider.GetDependency<IWebAuthnCredentialRepository>().GetManyByUserIdAsync(user.Id)
            .Returns(new WebAuthnCredential[] { credential });
        sutProvider.GetDependency<IFido2>().MakeAssertionAsync(Arg.Any<MakeAssertionParams>(), Arg.Any<CancellationToken>())
            .Returns(new VerifyAssertionResult { CredentialId = authenticator.CredentialId, SignCount = 1 });

        // Act
        var act = async () => await sutProvider.Sut.AssertWebAuthnLoginCredential(options, response);

        // Assert
        if (expectAllowed)
        {
            var (userResult, _) = await act();
            Assert.Equal(user, userResult);
            await sutProvider.GetDependency<IFido2>().Received(1)
                .MakeAssertionAsync(Arg.Any<MakeAssertionParams>(), Arg.Any<CancellationToken>());
        }
        else
        {
            await Assert.ThrowsAsync<BadRequestException>(act);
            await sutProvider.GetDependency<IFido2>().DidNotReceiveWithAnyArgs().MakeAssertionAsync(default!, default);
            await sutProvider.GetDependency<IWebAuthnCredentialRepository>().DidNotReceive()
                .ReplaceAsync(Arg.Any<WebAuthnCredential>());
        }
    }

    /// <summary>
    /// Uses the real algorithm policy. fido2-net-lib imports the key in the attested credential data of an
    /// assertion while it parses the assertion, so an assertion that contains attested credential data is
    /// rejected before it reaches fido2-net-lib, also when the stored key is allowed.
    /// </summary>
    [Theory, BitAutoData]
    internal async Task AlgorithmAllowlist_AssertionWithAttestedCredentialData_DoesNotCallFido2(
        SutProvider<AssertWebAuthnLoginCredentialCommand> sutProvider, User user, AssertionOptions options,
        WebAuthnCredential credential)
    {
        // Arrange
        sutProvider.SetDependency<IWebAuthnAlgorithmPolicy>(
                WebAuthnAlgorithmPolicyTestHelpers.Create(WebAuthnAlgorithmPolicyTestHelpers.RestrictedAllowlist),
                WebAuthnAlgorithmPolicyTestHelpers.ParameterName)
            .Create();
        using var authenticator = new FakeWebAuthnAuthenticator();
        using var eddsaAuthenticator = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.EdDSA);
        sutProvider.GetDependency<IWebAuthnChallengeCacheProvider>()
            .TryMarkChallengeAsUsedAsync(options.Challenge).Returns(true);
        credential.CredentialId = CoreHelpers.Base64UrlEncode(authenticator.CredentialId);
        credential.PublicKey = CoreHelpers.Base64UrlEncode(authenticator.GetCosePublicKey());
        var response = WithAttestedCredentialData(
            authenticator.MakeAssertion(options.Challenge, WebAuthnAlgorithmPolicyTestHelpers.RpId,
                WebAuthnAlgorithmPolicyTestHelpers.Origin, user.Id.ToByteArray()),
            eddsaAuthenticator.CredentialId, eddsaAuthenticator.GetCosePublicKey());
        sutProvider.GetDependency<IUserRepository>().GetByIdAsync(user.Id).Returns(user);
        sutProvider.GetDependency<IWebAuthnCredentialRepository>().GetManyByUserIdAsync(user.Id)
            .Returns(new WebAuthnCredential[] { credential });

        // Act
        var act = async () => await sutProvider.Sut.AssertWebAuthnLoginCredential(options, response);

        // Assert
        await Assert.ThrowsAsync<BadRequestException>(act);
        await sutProvider.GetDependency<IFido2>().DidNotReceiveWithAnyArgs().MakeAssertionAsync(default!, default);
        await sutProvider.GetDependency<IWebAuthnCredentialRepository>().DidNotReceive()
            .ReplaceAsync(Arg.Any<WebAuthnCredential>());
    }

    /// <summary>
    /// Sets the AT flag and appends attested credential data to the authenticator data:
    /// AAGUID (16) || credentialIdLength (2) || credentialId || coseKey.
    /// </summary>
    private static AuthenticatorAssertionRawResponse WithAttestedCredentialData(
        AuthenticatorAssertionRawResponse response, byte[] credentialId, byte[] coseKey)
    {
        var authenticatorData = response.Response.AuthenticatorData.ToArray();
        authenticatorData[32] |= 0x40;
        var credentialIdLength = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(credentialIdLength, (ushort)credentialId.Length);

        return new AuthenticatorAssertionRawResponse
        {
            Id = response.Id,
            RawId = response.RawId,
            Type = response.Type,
            ClientExtensionResults = response.ClientExtensionResults,
            Response = new AuthenticatorAssertionRawResponse.AssertionResponse
            {
                AuthenticatorData = [.. authenticatorData, .. new byte[16], .. credentialIdLength, .. credentialId, .. coseKey],
                Signature = response.Response.Signature,
                ClientDataJson = response.Response.ClientDataJson,
                UserHandle = response.Response.UserHandle,
            }
        };
    }

    // AuthenticatorAssertionRawResponse.Id and .Response.UserHandle are init-only in Fido2.AspNet v4,
    // so overriding them on an AutoFixture-generated instance requires rebuilding the object.
    private static AuthenticatorAssertionRawResponse WithUserHandle(AuthenticatorAssertionRawResponse response, byte[] userHandle)
        => WithIdAndUserHandle(response, response.Id, userHandle);

    private static AuthenticatorAssertionRawResponse WithIdAndUserHandle(AuthenticatorAssertionRawResponse response, string id, byte[] userHandle)
    {
        return new AuthenticatorAssertionRawResponse
        {
            Id = id,
            RawId = response.RawId,
            Type = response.Type,
            ClientExtensionResults = response.ClientExtensionResults,
            Response = new AuthenticatorAssertionRawResponse.AssertionResponse
            {
                AuthenticatorData = response.Response.AuthenticatorData,
                Signature = response.Response.Signature,
                ClientDataJson = response.Response.ClientDataJson,
                UserHandle = userHandle,
            }
        };
    }
}

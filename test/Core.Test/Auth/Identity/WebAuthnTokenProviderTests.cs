using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Nodes;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Identity.TokenProviders;
using Bit.Core.Auth.Models;
using Bit.Core.Auth.Services;
using Bit.Core.Entities;
using Bit.Core.Services;
using Bit.Core.Test.Auth.Services;
using Bit.Core.Utilities;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Bit.Test.Common.Fakes;
using Fido2NetLib;
using Fido2NetLib.Objects;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Bit.Core.Test.Auth.Identity;

[SutProviderCustomize]
public class WebAuthnTokenProviderTests
{
    [Theory, BitAutoData]
    public async Task CanGenerateTwoFactorTokenAsync_NoProvider_ReturnsFalse(
        User user, SutProvider<WebAuthnTokenProvider> sutProvider)
    {
        user.SetTwoFactorProviders(new Dictionary<TwoFactorProviderType, TwoFactorProvider>());

        var result = await sutProvider.Sut.CanGenerateTwoFactorTokenAsync(SubstituteUserManager(), user);

        Assert.False(result);
    }

    [Theory, BitAutoData]
    public async Task CanGenerateTwoFactorTokenAsync_EmptyMetaData_ReturnsFalse(
        User user, SutProvider<WebAuthnTokenProvider> sutProvider)
    {
        SetupProvider(user, enabled: true, metaData: new Dictionary<string, object>());

        var result = await sutProvider.Sut.CanGenerateTwoFactorTokenAsync(SubstituteUserManager(), user);

        Assert.False(result);
    }

    [Theory]
    [BitAutoData(true)]
    [BitAutoData(false)]
    public async Task CanGenerateTwoFactorTokenAsync_HasMetaData_ReturnsProviderEnabledState(bool enabled,
        User user, SutProvider<WebAuthnTokenProvider> sutProvider)
    {
        SetupProvider(user, enabled, metaData: new Dictionary<string, object>
        {
            ["Key1"] = CreateCredential([1, 2, 3])
        });

        var result = await sutProvider.Sut.CanGenerateTwoFactorTokenAsync(SubstituteUserManager(), user);

        Assert.Equal(enabled, result);
    }

    [Theory, BitAutoData]
    public async Task GenerateAsync_NoExistingCredentials_ReturnsNull(
        User user, SutProvider<WebAuthnTokenProvider> sutProvider)
    {
        SetupUserService(sutProvider);
        SetupProvider(user, enabled: true, metaData: new Dictionary<string, object>());

        var token = await sutProvider.Sut.GenerateAsync("purpose", SubstituteUserManager(), user);

        Assert.Null(token);
    }

    [Theory, BitAutoData]
    public async Task GenerateAsync_WithExistingCredentials_ReturnsOptionsAndUpdatesProvider(
        User user, SutProvider<WebAuthnTokenProvider> sutProvider, AssertionOptions assertionOptions)
    {
        var userService = SetupUserService(sutProvider);
        SetupProvider(user, enabled: true, metaData: new Dictionary<string, object>
        {
            ["Key1"] = CreateCredential([1, 2, 3])
        });

        AllowAllAlgorithms(sutProvider);
        sutProvider.GetDependency<IFido2>()
            .GetAssertionOptions(Arg.Any<GetAssertionOptionsParams>())
            .Returns(assertionOptions);

        var token = await sutProvider.Sut.GenerateAsync("purpose", SubstituteUserManager(), user);

        var tokenNode = JsonNode.Parse(token)!.AsObject();
        var expectedAppId = CoreHelpers.U2fAppIdUrl(sutProvider.GetDependency<Bit.Core.Settings.GlobalSettings>());
        Assert.Equal(expectedAppId, (string?)tokenNode["extensions"]!["appid"]);
        tokenNode["extensions"]!.AsObject().Remove("appid");
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(assertionOptions.ToJson()), tokenNode));
        var provider = user.GetTwoFactorProvider(TwoFactorProviderType.WebAuthn);
        Assert.True(provider.MetaData.ContainsKey("login"));
        await userService.Received(1)
            .UpdateTwoFactorProviderAsync(user, TwoFactorProviderType.WebAuthn, setEnabled: true, logEvent: false);
    }

    [Theory, BitAutoData]
    public async Task ValidateAsync_EmptyToken_ReturnsFalse(
        User user, SutProvider<WebAuthnTokenProvider> sutProvider)
    {
        SetupUserService(sutProvider);

        var result = await sutProvider.Sut.ValidateAsync("purpose", "   ", SubstituteUserManager(), user);

        Assert.False(result);
    }

    [Theory, BitAutoData]
    public async Task ValidateAsync_NoLoginMetaData_ReturnsFalse(
        User user, SutProvider<WebAuthnTokenProvider> sutProvider, AuthenticatorAssertionRawResponse response)
    {
        SetupUserService(sutProvider);
        SetupProvider(user, enabled: true, metaData: new Dictionary<string, object>
        {
            ["Key1"] = CreateCredential(response.RawId)
        });

        var result = await sutProvider.Sut.ValidateAsync("purpose", JsonSerializer.Serialize(response),
            SubstituteUserManager(), user);

        Assert.False(result);
    }

    [Theory, BitAutoData]
    public async Task ValidateAsync_NoMatchingCredential_ReturnsFalse(
        User user, SutProvider<WebAuthnTokenProvider> sutProvider, AuthenticatorAssertionRawResponse response,
        AssertionOptions options)
    {
        SetupUserService(sutProvider);
        SetupProvider(user, enabled: true, metaData: new Dictionary<string, object>
        {
            ["Key1"] = CreateCredential([9, 9, 9]),
            ["login"] = options.ToJson()
        });

        var result = await sutProvider.Sut.ValidateAsync("purpose", JsonSerializer.Serialize(response),
            SubstituteUserManager(), user);

        Assert.False(result);
    }

    [Theory, BitAutoData]
    public async Task ValidateAsync_AssertionSucceeds_ReturnsTrueAndUpdatesCredential(
        User user, SutProvider<WebAuthnTokenProvider> sutProvider, AuthenticatorAssertionRawResponse response,
        AssertionOptions options)
    {
        var userService = SetupUserService(sutProvider);
        var credential = CreateCredential(response.RawId);
        SetupProvider(user, enabled: true, metaData: new Dictionary<string, object>
        {
            ["Key1"] = credential,
            ["login"] = options.ToJson()
        });

        AllowAllAlgorithms(sutProvider);
        sutProvider.GetDependency<IFido2>()
            .MakeAssertionAsync(Arg.Any<MakeAssertionParams>(), Arg.Any<CancellationToken>())
            .Returns(new VerifyAssertionResult { CredentialId = response.RawId, SignCount = 42 });

        var result = await sutProvider.Sut.ValidateAsync("purpose", JsonSerializer.Serialize(response),
            SubstituteUserManager(), user);

        Assert.True(result);
        var provider = user.GetTwoFactorProvider(TwoFactorProviderType.WebAuthn);
        Assert.False(provider.MetaData.ContainsKey("login"));
        // ValidateAsync rebuilds the credential via LoadKeys rather than mutating the original instance,
        // so the updated counter must be read back from metadata rather than from `credential`.
        var updatedCredential = Assert.IsType<TwoFactorProvider.WebAuthnData>(provider.MetaData["Key1"]);
        Assert.Equal(42u, updatedCredential.SignatureCounter);
        await userService.Received(1)
            .UpdateTwoFactorProviderAsync(user, TwoFactorProviderType.WebAuthn, setEnabled: true, logEvent: false);
    }

    [Theory, BitAutoData]
    public async Task ValidateAsync_AssertionThrowsFido2VerificationException_ReturnsFalse(
        User user, SutProvider<WebAuthnTokenProvider> sutProvider, AuthenticatorAssertionRawResponse response,
        AssertionOptions options)
    {
        SetupUserService(sutProvider);
        SetupProvider(user, enabled: true, metaData: new Dictionary<string, object>
        {
            ["Key1"] = CreateCredential(response.RawId),
            ["login"] = options.ToJson()
        });

        AllowAllAlgorithms(sutProvider);
        sutProvider.GetDependency<IFido2>()
            .MakeAssertionAsync(Arg.Any<MakeAssertionParams>(), Arg.Any<CancellationToken>())
            .ThrowsAsync<Fido2VerificationException>();

        var result = await sutProvider.Sut.ValidateAsync("purpose", JsonSerializer.Serialize(response),
            SubstituteUserManager(), user);

        Assert.False(result);
    }

    [Theory, BitAutoData]
    public async Task GenerateAsync_DisallowedAlgorithm_DoesNotOfferCredential(
        User user, SutProvider<WebAuthnTokenProvider> sutProvider, AssertionOptions assertionOptions)
    {
        sutProvider.SetDependency<IWebAuthnAlgorithmPolicy>(
            WebAuthnAlgorithmPolicyTestHelpers.Create(WebAuthnAlgorithmPolicyTestHelpers.RestrictedAllowlist), WebAuthnAlgorithmPolicyTestHelpers.ParameterName).Create();
        SetupUserService(sutProvider);
        using var allowedAuthenticator = new FakeWebAuthnAuthenticator();
        using var disallowedAuthenticator = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.EdDSA);
        SetupProvider(user, enabled: true, metaData: new Dictionary<string, object>
        {
            ["Key1"] = CreateCredential(allowedAuthenticator),
            ["Key2"] = CreateCredential(disallowedAuthenticator)
        });
        sutProvider.GetDependency<IFido2>()
            .GetAssertionOptions(Arg.Any<GetAssertionOptionsParams>())
            .Returns(assertionOptions);

        await sutProvider.Sut.GenerateAsync("purpose", SubstituteUserManager(), user);

        sutProvider.GetDependency<IFido2>().Received(1).GetAssertionOptions(Arg.Is<GetAssertionOptionsParams>(p =>
            p.AllowedCredentials.Count == 1 &&
            p.AllowedCredentials[0].Id.SequenceEqual(allowedAuthenticator.CredentialId)));
    }

    [Theory, BitAutoData]
    public async Task GenerateAsync_OnlyDisallowedAlgorithms_ReturnsNull(
        User user, SutProvider<WebAuthnTokenProvider> sutProvider)
    {
        sutProvider.SetDependency<IWebAuthnAlgorithmPolicy>(
            WebAuthnAlgorithmPolicyTestHelpers.Create(WebAuthnAlgorithmPolicyTestHelpers.RestrictedAllowlist), WebAuthnAlgorithmPolicyTestHelpers.ParameterName).Create();
        SetupUserService(sutProvider);
        using var disallowedAuthenticator = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.EdDSA);
        SetupProvider(user, enabled: true, metaData: new Dictionary<string, object>
        {
            ["Key1"] = CreateCredential(disallowedAuthenticator)
        });

        var token = await sutProvider.Sut.GenerateAsync("purpose", SubstituteUserManager(), user);

        Assert.Null(token);
        sutProvider.GetDependency<IFido2>().DidNotReceiveWithAnyArgs().GetAssertionOptions(default!);
    }

    /// <summary>
    /// Uses the real algorithm policy with a real stored key. A disallowed algorithm is rejected before
    /// fido2-net-lib imports the stored key to verify the signature.
    /// </summary>
    [Theory]
    [BitAutoData((string?)null, COSE.Algorithm.EdDSA, true)]
    [BitAutoData(WebAuthnAlgorithmPolicyTestHelpers.RestrictedAllowlist, COSE.Algorithm.ES256, true)]
    [BitAutoData(WebAuthnAlgorithmPolicyTestHelpers.RestrictedAllowlist, COSE.Algorithm.EdDSA, false)]
    public async Task ValidateAsync_AlgorithmAllowlist_SendsOnlyAllowedStoredKeyToFido2(string? allowedAlgorithms,
        COSE.Algorithm algorithm, bool expectAllowed, User user, SutProvider<WebAuthnTokenProvider> sutProvider,
        AssertionOptions options)
    {
        sutProvider.SetDependency<IWebAuthnAlgorithmPolicy>(WebAuthnAlgorithmPolicyTestHelpers.Create(allowedAlgorithms), WebAuthnAlgorithmPolicyTestHelpers.ParameterName)
            .Create();
        SetupUserService(sutProvider);
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: algorithm);
        SetupProvider(user, enabled: true, metaData: new Dictionary<string, object>
        {
            ["Key1"] = CreateCredential(authenticator),
            ["login"] = options.ToJson()
        });
        sutProvider.GetDependency<IFido2>()
            .MakeAssertionAsync(Arg.Any<MakeAssertionParams>(), Arg.Any<CancellationToken>())
            .Returns(new VerifyAssertionResult { CredentialId = authenticator.CredentialId, SignCount = 1 });
        var assertion = authenticator.MakeAssertion(options.Challenge,
            WebAuthnAlgorithmPolicyTestHelpers.RpId, WebAuthnAlgorithmPolicyTestHelpers.Origin, userHandle: null);

        var result = await sutProvider.Sut.ValidateAsync("purpose", JsonSerializer.Serialize(assertion),
            SubstituteUserManager(), user);

        Assert.Equal(expectAllowed, result);
        if (expectAllowed)
        {
            await sutProvider.GetDependency<IFido2>().Received(1)
                .MakeAssertionAsync(Arg.Any<MakeAssertionParams>(), Arg.Any<CancellationToken>());
        }
        else
        {
            await sutProvider.GetDependency<IFido2>().DidNotReceiveWithAnyArgs().MakeAssertionAsync(default!, default);
        }
    }

    /// <summary>
    /// Uses the real algorithm policy. fido2-net-lib imports the key in the attested credential data of an
    /// assertion while it parses the assertion, so an assertion that contains attested credential data is
    /// rejected before it reaches fido2-net-lib, also when the stored key is allowed.
    /// </summary>
    [Theory, BitAutoData]
    public async Task ValidateAsync_AlgorithmAllowlist_AssertionWithAttestedCredentialData_ReturnsFalse(
        User user, SutProvider<WebAuthnTokenProvider> sutProvider, AssertionOptions options)
    {
        sutProvider.SetDependency<IWebAuthnAlgorithmPolicy>(
                WebAuthnAlgorithmPolicyTestHelpers.Create(WebAuthnAlgorithmPolicyTestHelpers.RestrictedAllowlist),
                WebAuthnAlgorithmPolicyTestHelpers.ParameterName)
            .Create();
        var userService = SetupUserService(sutProvider);
        using var authenticator = new FakeWebAuthnAuthenticator();
        using var eddsaAuthenticator = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.EdDSA);
        SetupProvider(user, enabled: true, metaData: new Dictionary<string, object>
        {
            ["Key1"] = CreateCredential(authenticator),
            ["login"] = options.ToJson()
        });
        var assertion = WithAttestedCredentialData(
            authenticator.MakeAssertion(options.Challenge, WebAuthnAlgorithmPolicyTestHelpers.RpId,
                WebAuthnAlgorithmPolicyTestHelpers.Origin, userHandle: null),
            eddsaAuthenticator.CredentialId, eddsaAuthenticator.GetCosePublicKey());

        var result = await sutProvider.Sut.ValidateAsync("purpose", JsonSerializer.Serialize(assertion),
            SubstituteUserManager(), user);

        Assert.False(result);
        await sutProvider.GetDependency<IFido2>().DidNotReceiveWithAnyArgs().MakeAssertionAsync(default!, default);
        await userService.DidNotReceiveWithAnyArgs()
            .UpdateTwoFactorProviderAsync(default!, default, default);
    }

    private static void AllowAllAlgorithms(SutProvider<WebAuthnTokenProvider> sutProvider)
    {
        sutProvider.GetDependency<IWebAuthnAlgorithmPolicy>()
            .IsCredentialPublicKeyAllowed(Arg.Any<byte[]?>())
            .Returns(true);
        sutProvider.GetDependency<IWebAuthnAlgorithmPolicy>()
            .IsCredentialPublicKeyAllowedForChallenge(Arg.Any<byte[]?>())
            .Returns(true);
        sutProvider.GetDependency<IWebAuthnAlgorithmPolicy>()
            .IsAssertionAllowed(Arg.Any<AuthenticatorAssertionRawResponse>())
            .Returns(true);
    }

    private static AuthenticatorAssertionRawResponse WithAttestedCredentialData(
        AuthenticatorAssertionRawResponse response, byte[] credentialId, byte[] coseKey)
    {
        // Sets the AT flag and appends AAGUID (16) || credentialIdLength (2) || credentialId || coseKey.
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

    private static TwoFactorProvider.WebAuthnData CreateCredential(FakeWebAuthnAuthenticator authenticator)
    {
        var credential = CreateCredential(authenticator.CredentialId);
        credential.PublicKey = authenticator.GetCosePublicKey();
        return credential;
    }

    private static IUserService SetupUserService(SutProvider<WebAuthnTokenProvider> sutProvider)
    {
        var userService = Substitute.For<IUserService>();
        sutProvider.GetDependency<IServiceProvider>()
            .GetService(typeof(IUserService))
            .Returns(userService);
        return userService;
    }

    private static void SetupProvider(User user, bool enabled, Dictionary<string, object> metaData)
    {
        var provider = new TwoFactorProvider { Enabled = enabled, MetaData = metaData };
        user.SetTwoFactorProviders(new Dictionary<TwoFactorProviderType, TwoFactorProvider>
        {
            [TwoFactorProviderType.WebAuthn] = provider
        });
    }

    private static TwoFactorProvider.WebAuthnData CreateCredential(byte[] credentialId)
    {
        return new TwoFactorProvider.WebAuthnData
        {
            Name = "Key1",
            Descriptor = new PublicKeyCredentialDescriptor(credentialId),
            PublicKey = [4, 5, 6],
            UserHandle = [7, 8, 9],
            SignatureCounter = 0,
            CredType = "public-key",
            RegDate = DateTime.UtcNow,
            AaGuid = Guid.NewGuid()
        };
    }

    private static UserManager<User> SubstituteUserManager()
    {
        return new UserManager<User>(Substitute.For<IUserStore<User>>(),
            Substitute.For<IOptions<IdentityOptions>>(),
            Substitute.For<IPasswordHasher<User>>(),
            Enumerable.Empty<IUserValidator<User>>(),
            Enumerable.Empty<IPasswordValidator<User>>(),
            Substitute.For<ILookupNormalizer>(),
            Substitute.For<IdentityErrorDescriber>(),
            Substitute.For<IServiceProvider>(),
            Substitute.For<ILogger<UserManager<User>>>());
    }
}

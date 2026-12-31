using System.Buffers.Binary;
using System.Formats.Cbor;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Bit.Core.Auth.Services;
using Bit.Core.Auth.Utilities;
using Bit.Core.Settings;
using Bit.Test.Common.Fakes;
using Fido2NetLib;
using Fido2NetLib.Objects;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace Bit.Core.Test.Auth.Services;

public class WebAuthnAlgorithmPolicyTests
{
    /// <summary>
    /// A self-signed X.509 certificate with an Ed25519 public key, made with
    /// <c>openssl req -x509 -newkey ed25519 -days 36500 -outform DER</c>. .NET cannot create Ed25519 certificates.
    /// </summary>
    private const string _ed25519CertificateBase64 =
        "MIIBXTCCAQ+gAwIBAgIUAN1o3pAf3k7Yd1BqlSaMESP9ttAwBQYDK2VwMCMxITAfBgNVBAMMGEVkMjU1MTkgYXR0ZXN0YXRpb24gdGVzdDAgFw0y" +
        "NjEyMDEyMDE5NDFaGA8yMTI2MTEwNzIwMTk0MVowIzEhMB8GA1UEAwwYRWQyNTUxOSBhdHRlc3RhdGlvbiB0ZXN0MCowBQYDK2VwAyEAJqSnN9fH" +
        "eby6eG/e3TKYZc1qemMibE5m5b5WbFLqV+ujUzBRMB0GA1UdDgQWBBR1QOlKLmsSM9AjvDtHbUCHT/1E+jAfBgNVHSMEGDAWgBR1QOlKLmsSM9Aj" +
        "vDtHbUCHT/1E+jAPBgNVHRMBAf8EBTADAQH/MAUGAytlcANBANdt29DmkXDvqZLpAfyl6N0Rp3aSGn1PdHvCUBtc9V/8mc5E/CFQFfppCUnyYxA2" +
        "BvqhcYxJmCFMkMU4H5P3sQ0=";

    private const string _rpId = "localhost";
    private const string _origin = "https://localhost:8080";

    private static readonly string[] _restrictedAllowlist = ["ES256", "RS256"];

    [Fact]
    public void ParseAllowedAlgorithms_NotConfigured_ReturnsNull()
    {
        Assert.Null(WebAuthnAlgorithmPolicy.ParseAllowedAlgorithms(null));
        Assert.Null(WebAuthnAlgorithmPolicy.ParseAllowedAlgorithms([]));
    }

    [Fact]
    public void ParseAllowedAlgorithms_OneName_ReturnsThatAlgorithm()
    {
        var result = WebAuthnAlgorithmPolicy.ParseAllowedAlgorithms(["ES256"]);

        Assert.NotNull(result);
        Assert.Equal(new HashSet<COSE.Algorithm> { COSE.Algorithm.ES256 }, result);
    }

    [Fact]
    public void ParseAllowedAlgorithms_KnownNames_IgnoresCaseAndSpaces()
    {
        var result = WebAuthnAlgorithmPolicy.ParseAllowedAlgorithms(["es256", " RS256 ", "EdDSA"]);

        Assert.NotNull(result);
        Assert.Equal(
            new HashSet<COSE.Algorithm> { COSE.Algorithm.ES256, COSE.Algorithm.RS256, COSE.Algorithm.EdDSA },
            result);
    }

    [Theory]
    [InlineData("Ed25519")]
    [InlineData("-7")]
    [InlineData("")]
    [InlineData("RS1")]
    [InlineData("ES256K")]
    public void ParseAllowedAlgorithms_UnknownName_Throws(string unknownName)
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => WebAuthnAlgorithmPolicy.ParseAllowedAlgorithms(["ES256", unknownName]));

        Assert.Contains($"\"{unknownName}\"", exception.Message);
    }

    [Fact]
    public void ParseAllowedAlgorithms_NullName_Throws()
    {
        Assert.Throws<InvalidOperationException>(
            () => WebAuthnAlgorithmPolicy.ParseAllowedAlgorithms(["ES256", null]));
    }

    [Theory]
    [InlineData("ES256,RS256")]
    [InlineData("ES256")]
    [InlineData(" ES256 ")]
    public void ThrowIfAllowedAlgorithmsNotIndexed_OneValue_Throws(string value)
    {
        var configuration = BuildGlobalSettingsSection(new() { ["globalSettings:fido2:allowedAlgorithms"] = value });

        var exception = Assert.Throws<InvalidOperationException>(
            () => WebAuthnAlgorithmPolicy.ThrowIfAllowedAlgorithmsNotIndexed(configuration));

        Assert.Contains("globalSettings:fido2:allowedAlgorithms is malformed: the values are not indexed", exception.Message);
        Assert.Contains("globalSettings__fido2__allowedAlgorithms__0=ES256", exception.Message);
    }

    [Fact]
    public void ThrowIfAllowedAlgorithmsNotIndexed_OneValueAndIndexedValues_Throws()
    {
        var configuration = BuildGlobalSettingsSection(new()
        {
            ["globalSettings:fido2:allowedAlgorithms"] = "ES256",
            ["globalSettings:fido2:allowedAlgorithms:0"] = "RS256",
        });

        Assert.Throws<InvalidOperationException>(
            () => WebAuthnAlgorithmPolicy.ThrowIfAllowedAlgorithmsNotIndexed(configuration));
    }

    [Theory]
    [InlineData("ES256")]
    [InlineData("ES256", "RS256")]
    [InlineData("ES512", "PS256", "RS256")]
    public void ThrowIfAllowedAlgorithmsNotIndexed_IndexedValues_DoesNotThrow(params string[] algorithms)
    {
        var configuration = BuildGlobalSettingsSection(algorithms
            .Select((algorithm, index) => (algorithm, index))
            .ToDictionary(e => $"globalSettings:fido2:allowedAlgorithms:{e.index}", e => (string?)e.algorithm));

        WebAuthnAlgorithmPolicy.ThrowIfAllowedAlgorithmsNotIndexed(configuration);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void ThrowIfAllowedAlgorithmsNotIndexed_NotSetOrBlank_DoesNotThrow(string? value)
    {
        var configuration = BuildGlobalSettingsSection(new() { ["globalSettings:fido2:allowedAlgorithms"] = value });

        WebAuthnAlgorithmPolicy.ThrowIfAllowedAlgorithmsNotIndexed(configuration);
    }

    [Fact]
    public void ThrowIfAllowedAlgorithmsNotIndexed_JsonEmptyArray_DoesNotThrow()
    {
        using var json = new MemoryStream(
            Encoding.UTF8.GetBytes("""{ "globalSettings": { "fido2": { "allowedAlgorithms": [] } } }"""));
        var configuration = new ConfigurationBuilder().AddJsonStream(json).Build().GetSection("globalSettings");

        WebAuthnAlgorithmPolicy.ThrowIfAllowedAlgorithmsNotIndexed(configuration);
    }

    [Fact]
    public void Constructor_UnknownName_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => CreatePolicy(["ES256", "Ed25519"]));
    }

    [Fact]
    public void Constructor_NotConfigured_LogsThatAllAlgorithmsAreAllowed()
    {
        var logger = Substitute.For<ILogger<WebAuthnAlgorithmPolicy>>();

        CreatePolicy(null, logger);

        logger.Received(1).Log(LogLevel.Information, Arg.Any<EventId>(),
            Arg.Is<object>(state => state.ToString()!.Contains("is not set")),
            null, Arg.Any<Func<object, Exception?, string>>());
    }

    [Fact]
    public void Constructor_Configured_LogsTheAllowedAlgorithms()
    {
        var logger = Substitute.For<ILogger<WebAuthnAlgorithmPolicy>>();

        CreatePolicy(_restrictedAllowlist, logger);

        // The log lists the allowed algorithms in the order of WebAuthnCredentialAlgorithms.PreferenceOrder.
        logger.Received(1).Log(LogLevel.Information, Arg.Any<EventId>(),
            Arg.Is<object>(state => state.ToString()!.Contains("RS256, ES256")),
            null, Arg.Any<Func<object, Exception?, string>>());
    }

    [Fact]
    public void NotConfigured_PubKeyCredParams_ArePreferenceOrder()
    {
        var policy = CreatePolicy(null);

        Assert.Equal(WebAuthnCredentialAlgorithms.PreferenceOrder, policy.PubKeyCredParams);
    }

    [Fact]
    public void NotConfigured_AllowsAnyAttestationAndKey_WithoutParsing()
    {
        var policy = CreatePolicy([]);
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.EdDSA);

        Assert.True(policy.IsAttestationAllowed(authenticator.MakeAttestation(new byte[16], _rpId, _origin)));
        Assert.True(policy.IsAttestationAllowed(CreateAttestationResponse([0xff, 0x00])));
        Assert.True(policy.IsCredentialPublicKeyAllowed(authenticator.GetCosePublicKey()));
        Assert.True(policy.IsCredentialPublicKeyAllowed(null));
        Assert.True(policy.IsAssertionAllowed(CreateAssertionResponse(AuthenticatorData(authenticator.GetCosePublicKey()))));
        Assert.True(policy.IsAssertionAllowed(CreateAssertionResponse(null)));
    }

    [Fact]
    public void Configured_PubKeyCredParams_KeepPreferenceOrder()
    {
        // The configured order does not matter. The policy keeps the order of PreferenceOrder.
        var policy = CreatePolicy(["ES256", "PS256", "RS256"]);

        Assert.Equal(
            WebAuthnCredentialAlgorithms.PreferenceOrder
                .Where(p => p.Alg is COSE.Algorithm.ES256 or COSE.Algorithm.PS256 or COSE.Algorithm.RS256)
                .Select(p => p.Alg),
            policy.PubKeyCredParams.Select(p => p.Alg));
        Assert.All(policy.PubKeyCredParams, p => Assert.Equal(PublicKeyCredentialType.PublicKey, p.Type));
    }

    [Fact]
    public void IsCredentialPublicKeyAllowed_AllowedAlgorithm_ReturnsTrue()
    {
        var policy = CreatePolicy(_restrictedAllowlist);
        using var authenticator = new FakeWebAuthnAuthenticator();

        Assert.True(policy.IsCredentialPublicKeyAllowed(authenticator.GetCosePublicKey()));
    }

    [Fact]
    public void IsCredentialPublicKeyAllowed_DisallowedAlgorithm_ReturnsFalseAndLogsWarning()
    {
        var logger = Substitute.For<ILogger<WebAuthnAlgorithmPolicy>>();
        var policy = CreatePolicy(_restrictedAllowlist, logger);
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.EdDSA);

        Assert.False(policy.IsCredentialPublicKeyAllowed(authenticator.GetCosePublicKey()));
        logger.Received(1).Log(LogLevel.Warning, Arg.Any<EventId>(),
            Arg.Is<object>(state => state.ToString()!.Contains("EdDSA")),
            null, Arg.Any<Func<object, Exception?, string>>());
    }

    [Fact]
    public void IsCredentialPublicKeyAllowed_AllowedAlgorithmWithOkpKeyType_ReturnsFalse()
    {
        // fido2-net-lib selects the key import from the key type, so an OKP key that claims ES256
        // still reaches libsodium.
        var policy = CreatePolicy(_restrictedAllowlist);

        Assert.False(policy.IsCredentialPublicKeyAllowed(CoseKey(keyType: 1, algorithm: -7)));
    }

    [Fact]
    public void IsCredentialPublicKeyAllowed_DisallowedAlgorithmEnabled_ReturnsTrue()
    {
        var policy = CreatePolicy(["EdDSA"]);
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.EdDSA);

        Assert.True(policy.IsCredentialPublicKeyAllowed(authenticator.GetCosePublicKey()));
    }

    [Theory]
    [MemberData(nameof(MalformedCoseKeys))]
    public void IsCredentialPublicKeyAllowed_MalformedKey_ReturnsFalse(byte[]? coseKey)
    {
        var policy = CreatePolicy(_restrictedAllowlist);

        Assert.False(policy.IsCredentialPublicKeyAllowed(coseKey));
    }

    public static TheoryData<byte[]?> MalformedCoseKeys() => new()
    {
        null,
        Array.Empty<byte>(),
        new byte[] { 0xff, 0x00, 0x01 },
        CborText("not a map"),
        CoseKey(keyType: 2, algorithm: null),
        CoseKey(keyType: null, algorithm: -7),
    };

    [Fact]
    public void IsCredentialPublicKeyAllowedForChallenge_NotConfigured_ReturnsTrue()
    {
        var policy = CreatePolicy(null);
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.EdDSA);

        Assert.True(policy.IsCredentialPublicKeyAllowedForChallenge(authenticator.GetCosePublicKey()));
        Assert.True(policy.IsCredentialPublicKeyAllowedForChallenge(null));
    }

    [Fact]
    public void IsCredentialPublicKeyAllowedForChallenge_AllowedAlgorithm_ReturnsTrue()
    {
        var policy = CreatePolicy(_restrictedAllowlist);
        using var authenticator = new FakeWebAuthnAuthenticator();

        Assert.True(policy.IsCredentialPublicKeyAllowedForChallenge(authenticator.GetCosePublicKey()));
    }

    [Fact]
    public void IsCredentialPublicKeyAllowedForChallenge_DisallowedAlgorithm_ReturnsFalseAndLogsInformationOnly()
    {
        var logger = Substitute.For<ILogger<WebAuthnAlgorithmPolicy>>();
        var policy = CreatePolicy(_restrictedAllowlist, logger);
        logger.ClearReceivedCalls();
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.EdDSA);

        Assert.False(policy.IsCredentialPublicKeyAllowedForChallenge(authenticator.GetCosePublicKey()));
        logger.Received(1).Log(LogLevel.Information, Arg.Any<EventId>(),
            Arg.Is<object>(state => state.ToString()!.Contains("two-factor challenge") &&
                                    state.ToString()!.Contains("EdDSA")),
            null, Arg.Any<Func<object, Exception?, string>>());
        logger.DidNotReceive().Log(LogLevel.Warning, Arg.Any<EventId>(), Arg.Any<object>(),
            Arg.Any<Exception?>(), Arg.Any<Func<object, Exception?, string>>());
    }

    [Fact]
    public void IsCredentialPublicKeyAllowedForChallenge_AllowedAlgorithmWithOkpKeyType_ReturnsFalse()
    {
        var policy = CreatePolicy(_restrictedAllowlist);

        Assert.False(policy.IsCredentialPublicKeyAllowedForChallenge(CoseKey(keyType: 1, algorithm: -7)));
    }

    [Theory]
    [MemberData(nameof(MalformedCoseKeys))]
    public void IsCredentialPublicKeyAllowedForChallenge_MalformedKey_ReturnsFalse(byte[]? coseKey)
    {
        var policy = CreatePolicy(_restrictedAllowlist);

        Assert.False(policy.IsCredentialPublicKeyAllowedForChallenge(coseKey));
    }

    [Fact]
    public void IsAssertionAllowed_NoAttestedCredentialData_ReturnsTrue()
    {
        var policy = CreatePolicy(_restrictedAllowlist);
        using var authenticator = new FakeWebAuthnAuthenticator();

        Assert.True(policy.IsAssertionAllowed(
            authenticator.MakeAssertion(new byte[16], _rpId, _origin, userHandle: null)));
    }

    /// <summary>
    /// A PRF passkey login sets the ED flag and puts an <c>hmac-secret</c> output after the signature counter.
    /// The policy checks only the AT flag, so the extension data does not cause a rejection.
    /// </summary>
    [Fact]
    public void IsAssertionAllowed_ExtensionData_ReturnsTrue()
    {
        var policy = CreatePolicy(_restrictedAllowlist);
        using var authenticator = new FakeWebAuthnAuthenticator();

        var assertion = authenticator.MakeAssertion(new byte[16], _rpId, _origin, userHandle: null,
            withPrfExtension: true);

        Assert.True(policy.IsAssertionAllowed(assertion));
    }

    [Fact]
    public void IsAssertionAllowed_AttestedCredentialDataWithDisallowedKey_ReturnsFalseAndLogsWarning()
    {
        // fido2-net-lib imports the key in the attested credential data of an assertion before it verifies the
        // signature, so an EdDSA key there reaches libsodium even when the stored key is ES256.
        var logger = Substitute.For<ILogger<WebAuthnAlgorithmPolicy>>();
        var policy = CreatePolicy(_restrictedAllowlist, logger);
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.EdDSA);

        Assert.False(policy.IsAssertionAllowed(CreateAssertionResponse(AuthenticatorData(authenticator.GetCosePublicKey()))));
        logger.Received(1).Log(LogLevel.Warning, Arg.Any<EventId>(),
            Arg.Is<object>(state => state.ToString()!.Contains("attested credential data")),
            null, Arg.Any<Func<object, Exception?, string>>());
    }

    [Fact]
    public void IsAssertionAllowed_AttestedCredentialDataWithAllowedKey_ReturnsFalse()
    {
        // Authenticators never send attested credential data in an assertion, so the policy rejects it for any key.
        var policy = CreatePolicy(_restrictedAllowlist);
        using var authenticator = new FakeWebAuthnAuthenticator();

        Assert.False(policy.IsAssertionAllowed(CreateAssertionResponse(AuthenticatorData(authenticator.GetCosePublicKey()))));
    }

    [Theory]
    [MemberData(nameof(MalformedAssertionAuthenticatorData))]
    public void IsAssertionAllowed_MalformedAuthenticatorData_ReturnsFalse(byte[]? authenticatorData)
    {
        var policy = CreatePolicy(_restrictedAllowlist);

        Assert.False(policy.IsAssertionAllowed(CreateAssertionResponse(authenticatorData)));
    }

    public static TheoryData<byte[]?> MalformedAssertionAuthenticatorData() => new()
    {
        null,
        Array.Empty<byte>(),
        // Shorter than rpIdHash (32) || flags (1) || signCount (4).
        new byte[36],
    };

    [Fact]
    public void IsAssertionAllowed_NullResponse_ReturnsFalse()
    {
        var policy = CreatePolicy(_restrictedAllowlist);

        Assert.False(policy.IsAssertionAllowed(null!));
    }

    [Fact]
    public void IsAttestationAllowed_AllowedAlgorithm_ReturnsTrue()
    {
        var policy = CreatePolicy(_restrictedAllowlist);
        using var authenticator = new FakeWebAuthnAuthenticator();

        Assert.True(policy.IsAttestationAllowed(authenticator.MakeAttestation(new byte[16], _rpId, _origin)));
    }

    [Fact]
    public void IsAttestationAllowed_DisallowedAlgorithm_ReturnsFalse()
    {
        var policy = CreatePolicy(_restrictedAllowlist);
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.EdDSA);

        Assert.False(policy.IsAttestationAllowed(authenticator.MakeAttestation(new byte[16], _rpId, _origin)));
    }

    /// <summary>
    /// A PRF passkey registration sets the ED flag and puts a <c>credProtect</c> and <c>hmac-secret</c> map after the
    /// credential public key. The policy reads only the first CBOR item, as fido2-net-lib does, so it accepts this
    /// data. A strict decoder that rejects trailing data would make this test fail.
    /// </summary>
    [Fact]
    public void IsAttestationAllowed_ExtensionDataAfterPublicKey_AllowedAlgorithm_ReturnsTrue()
    {
        var policy = CreatePolicy(_restrictedAllowlist);
        using var authenticator = new FakeWebAuthnAuthenticator();

        var attestation = authenticator.MakeAttestation(new byte[16], _rpId, _origin, withPrfExtension: true);

        Assert.True(policy.IsAttestationAllowed(attestation));
    }

    /// <summary>
    /// The extension map after the credential public key does not hide the key algorithm from the policy.
    /// </summary>
    [Fact]
    public void IsAttestationAllowed_ExtensionDataAfterPublicKey_DisallowedAlgorithm_ReturnsFalse()
    {
        var policy = CreatePolicy(_restrictedAllowlist);
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.EdDSA);

        var attestation = authenticator.MakeAttestation(new byte[16], _rpId, _origin, withPrfExtension: true);

        Assert.False(policy.IsAttestationAllowed(attestation));
    }

    [Fact]
    public void IsAttestationAllowed_AttestationStatementWithDisallowedAlgorithm_ReturnsFalse()
    {
        var policy = CreatePolicy(_restrictedAllowlist);
        using var authenticator = new FakeWebAuthnAuthenticator();

        var attestation = AttestationObject(
            AuthenticatorData(authenticator.GetCosePublicKey()),
            statementAlgorithm: (int)COSE.Algorithm.EdDSA);

        Assert.False(policy.IsAttestationAllowed(CreateAttestationResponse(attestation)));
    }

    [Fact]
    public void IsAttestationAllowed_EcdsaAttestationCertificate_ReturnsTrue()
    {
        var policy = CreatePolicy(_restrictedAllowlist);
        using var authenticator = new FakeWebAuthnAuthenticator();

        var attestation = AttestationObject(
            AuthenticatorData(authenticator.GetCosePublicKey()),
            statementAlgorithm: (int)COSE.Algorithm.ES256,
            certificates: [CreateEcdsaCertificate()]);

        Assert.True(policy.IsAttestationAllowed(CreateAttestationResponse(attestation)));
    }

    [Fact]
    public void IsAttestationAllowed_Ed25519AttestationCertificate_ReturnsFalse()
    {
        // The packed, tpm, and apple formats import the x5c certificate key through fido2-net-lib,
        // so an Ed25519 certificate reaches libsodium even when the credential key is ES256.
        var policy = CreatePolicy(_restrictedAllowlist);
        using var authenticator = new FakeWebAuthnAuthenticator();

        var attestation = AttestationObject(
            AuthenticatorData(authenticator.GetCosePublicKey()),
            statementAlgorithm: (int)COSE.Algorithm.ES256,
            certificates: [Convert.FromBase64String(_ed25519CertificateBase64)]);

        Assert.False(policy.IsAttestationAllowed(CreateAttestationResponse(attestation)));
    }

    [Fact]
    public void IsAttestationAllowed_MalformedAttestationCertificate_ReturnsFalse()
    {
        var policy = CreatePolicy(_restrictedAllowlist);
        using var authenticator = new FakeWebAuthnAuthenticator();

        var attestation = AttestationObject(
            AuthenticatorData(authenticator.GetCosePublicKey()),
            statementAlgorithm: (int)COSE.Algorithm.ES256,
            certificates: [[0x30, 0x03, 0x02, 0x01, 0x00]]);

        Assert.False(policy.IsAttestationAllowed(CreateAttestationResponse(attestation)));
    }

    [Fact]
    public void IsAttestationAllowed_NoAttestedCredentialData_ReturnsFalse()
    {
        var policy = CreatePolicy(_restrictedAllowlist);
        using var authenticator = new FakeWebAuthnAuthenticator();

        var attestation = AttestationObject(
            AuthenticatorData(authenticator.GetCosePublicKey(), includeAttestedCredentialDataFlag: false));

        Assert.False(policy.IsAttestationAllowed(CreateAttestationResponse(attestation)));
    }

    [Theory]
    [MemberData(nameof(MalformedAttestationObjects))]
    public void IsAttestationAllowed_MalformedAttestationObject_ReturnsFalse(byte[]? attestationObject)
    {
        var policy = CreatePolicy(_restrictedAllowlist);

        Assert.False(policy.IsAttestationAllowed(CreateAttestationResponse(attestationObject)));
    }

    public static TheoryData<byte[]?> MalformedAttestationObjects() => new()
    {
        null,
        Array.Empty<byte>(),
        new byte[] { 0xff, 0x00, 0x01 },
        CborText("not a map"),
        // authData is shorter than the fixed header.
        AttestationObject(new byte[10]),
        // The credential ID length points past the end of authData.
        AttestationObject(AuthenticatorData(coseKey: [], credentialIdLength: 500)),
    };

    [Fact]
    public void IsAttestationAllowed_NullResponse_ReturnsFalse()
    {
        var policy = CreatePolicy(_restrictedAllowlist);

        Assert.False(policy.IsAttestationAllowed(null!));
    }

    private static IConfigurationSection BuildGlobalSettingsSection(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build().GetSection("globalSettings");

    private static WebAuthnAlgorithmPolicy CreatePolicy(
        string[]? allowedAlgorithms,
        ILogger<WebAuthnAlgorithmPolicy>? logger = null)
    {
        var globalSettings = new GlobalSettings
        {
            Fido2 = new GlobalSettings.Fido2Settings { AllowedAlgorithms = allowedAlgorithms?.ToList() },
        };
        return new WebAuthnAlgorithmPolicy(globalSettings, logger ?? Substitute.For<ILogger<WebAuthnAlgorithmPolicy>>());
    }

    private static AuthenticatorAttestationRawResponse CreateAttestationResponse(byte[]? attestationObject) => new()
    {
        Id = "credential",
        RawId = [1, 2, 3],
        Type = PublicKeyCredentialType.PublicKey,
        ClientExtensionResults = new AuthenticationExtensionsClientOutputs(),
        Response = new AuthenticatorAttestationRawResponse.AttestationResponse
        {
            AttestationObject = attestationObject!,
            ClientDataJson = [],
            Transports = [],
        },
    };

    private static AuthenticatorAssertionRawResponse CreateAssertionResponse(byte[]? authenticatorData) => new()
    {
        Id = "credential",
        RawId = [1, 2, 3],
        Type = PublicKeyCredentialType.PublicKey,
        ClientExtensionResults = new AuthenticationExtensionsClientOutputs(),
        Response = new AuthenticatorAssertionRawResponse.AssertionResponse
        {
            AuthenticatorData = authenticatorData!,
            Signature = [],
            ClientDataJson = [],
        },
    };

    private static byte[] CoseKey(int? keyType, int? algorithm)
    {
        var writer = new CborWriter(CborConformanceMode.Lax);
        writer.WriteStartMap(null);
        if (keyType is not null)
        {
            writer.WriteInt32(1);
            writer.WriteInt32(keyType.Value);
        }
        if (algorithm is not null)
        {
            writer.WriteInt32(3);
            writer.WriteInt32(algorithm.Value);
        }
        writer.WriteInt32(-2);
        writer.WriteByteString(new byte[32]);
        writer.WriteEndMap();
        return writer.Encode();
    }

    private static byte[] CborText(string value)
    {
        var writer = new CborWriter();
        writer.WriteTextString(value);
        return writer.Encode();
    }

    /// <summary>
    /// rpIdHash (32) || flags (1) || signCount (4) || AAGUID (16) || credentialIdLength (2) || credentialId || coseKey
    /// </summary>
    private static byte[] AuthenticatorData(
        byte[] coseKey,
        bool includeAttestedCredentialDataFlag = true,
        ushort? credentialIdLength = null)
    {
        var credentialId = RandomNumberGenerator.GetBytes(16);
        var header = new byte[32 + 1 + 4 + 16 + 2];
        header[32] = (byte)(includeAttestedCredentialDataFlag ? 0x45 : 0x05);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(32 + 1 + 4 + 16),
            credentialIdLength ?? (ushort)credentialId.Length);
        return [.. header, .. credentialId, .. coseKey];
    }

    private static byte[] AttestationObject(
        byte[] authenticatorData,
        int? statementAlgorithm = null,
        byte[][]? certificates = null)
    {
        var writer = new CborWriter(CborConformanceMode.Lax);
        writer.WriteStartMap(3);
        writer.WriteTextString("fmt");
        writer.WriteTextString(certificates is null && statementAlgorithm is null ? "none" : "packed");
        writer.WriteTextString("attStmt");
        writer.WriteStartMap(null);
        if (statementAlgorithm is not null)
        {
            writer.WriteTextString("alg");
            writer.WriteInt32(statementAlgorithm.Value);
        }
        if (certificates is not null)
        {
            writer.WriteTextString("x5c");
            writer.WriteStartArray(certificates.Length);
            foreach (var certificate in certificates)
            {
                writer.WriteByteString(certificate);
            }
            writer.WriteEndArray();
        }
        writer.WriteEndMap();
        writer.WriteTextString("authData");
        writer.WriteByteString(authenticatorData);
        writer.WriteEndMap();
        return writer.Encode();
    }

    private static byte[] CreateEcdsaCertificate()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=ECDSA attestation test", key, HashAlgorithmName.SHA256);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        return certificate.RawData;
    }
}

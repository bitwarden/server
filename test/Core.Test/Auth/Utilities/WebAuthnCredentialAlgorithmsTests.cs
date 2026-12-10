using System.Formats.Cbor;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models;
using Bit.Core.Auth.Utilities;
using Bit.Core.Entities;
using Bit.Core.Settings;
using Bit.Core.Utilities;
using Bit.Test.Common.Fakes;
using Bit.Test.Common.Helpers;
using Fido2NetLib.Objects;
using Xunit;

namespace Bit.Core.Test.Auth.Utilities;

public class WebAuthnCredentialAlgorithmsTests
{
    private static readonly GlobalSettings.WebAuthnSettings _rs256NeedsReview = new()
    {
        AlgorithmsNeedingReview = ["RS256"],
    };

    private static readonly GlobalSettings.WebAuthnSettings _everyAlgorithmNeedsReview = new()
    {
        AlgorithmsNeedingReview = Enum.GetNames<COSE.Algorithm>(),
    };

    /// <summary>
    /// An authenticator uses the first algorithm in the list that it supports, so the list decides the key type for
    /// every authenticator that supports more than one. The order is:
    /// <list type="number">
    /// <item>ES512 and ES384, the elliptic-curve algorithms with a security level above 128 bits.</item>
    /// <item>RSA, with PS (RSA-PSS padding) ahead of RS (PKCS#1 v1.5 padding), because PSS is the more robust
    /// padding scheme.</item>
    /// <item>Ed25519 and ES256 last, the elliptic-curve algorithms with a 128-bit security level.</item>
    /// </list>
    /// Inside each group, a larger size comes first.
    /// </summary>
    [Fact]
    public void PreferenceOrder_IsExpectedOrder()
    {
        COSE.Algorithm[] expected =
        [
            COSE.Algorithm.ES512,
            COSE.Algorithm.ES384,
            COSE.Algorithm.PS512,
            COSE.Algorithm.PS384,
            COSE.Algorithm.PS256,
            COSE.Algorithm.RS512,
            COSE.Algorithm.RS384,
            COSE.Algorithm.RS256,
            COSE.Algorithm.EdDSA,
            COSE.Algorithm.ES256,
        ];

        Assert.Equal(expected, WebAuthnCredentialAlgorithms.PreferenceOrder.Select(p => p.Alg));
    }

    /// <summary>
    /// The list keeps every algorithm the server accepted before, so no authenticator that could register before is
    /// now rejected. ES256 is the only algorithm that many authenticators support.
    /// </summary>
    [Theory]
    [InlineData(COSE.Algorithm.EdDSA)]
    [InlineData(COSE.Algorithm.ES256)]
    [InlineData(COSE.Algorithm.RS256)]
    [InlineData(COSE.Algorithm.PS256)]
    [InlineData(COSE.Algorithm.ES384)]
    [InlineData(COSE.Algorithm.RS384)]
    [InlineData(COSE.Algorithm.PS384)]
    [InlineData(COSE.Algorithm.ES512)]
    [InlineData(COSE.Algorithm.RS512)]
    [InlineData(COSE.Algorithm.PS512)]
    public void PreferenceOrder_IncludesPreviouslyAcceptedAlgorithm(COSE.Algorithm algorithm)
    {
        Assert.Contains(WebAuthnCredentialAlgorithms.PreferenceOrder, p => p.Alg == algorithm);
    }

    [Theory]
    [MemberData(nameof(WebAuthnCredentialAlgorithmTestCases.AcceptedAlgorithms),
        MemberType = typeof(WebAuthnCredentialAlgorithmTestCases))]
    public void GetAlgorithm_KeyOfAcceptedAlgorithm_ReturnsAlgorithm(COSE.Algorithm algorithm)
    {
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: algorithm);

        Assert.Equal(algorithm, WebAuthnCredentialAlgorithms.GetAlgorithm(authenticator.GetCosePublicKey()));
    }

    /// <summary>
    /// A 2FA passkey that was converted from a FIDO U2F key has an ES256 public key.
    /// </summary>
    [Fact]
    public void GetAlgorithm_MigratedU2fKey_ReturnsES256()
    {
        using var authenticator = new FakeWebAuthnAuthenticator();

        Assert.Equal(COSE.Algorithm.ES256,
            WebAuthnCredentialAlgorithms.GetAlgorithm(authenticator.GetMigratedU2fCosePublicKey()));
    }

    /// <summary>
    /// A key whose bytes stop before the end is not a complete COSE_Key, so it gives no algorithm.
    /// </summary>
    [Fact]
    public void GetAlgorithm_IncompleteKey_ReturnsNull()
    {
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.RS256);
        var key = authenticator.GetCosePublicKey();

        Assert.Null(WebAuthnCredentialAlgorithms.GetAlgorithm(key.AsMemory(0, key.Length / 2)));
    }

    /// <summary>
    /// Every incomplete copy of a key gives <c>null</c> and does not throw.
    /// </summary>
    [Theory]
    [MemberData(nameof(WebAuthnCredentialAlgorithmTestCases.AcceptedAlgorithms),
        MemberType = typeof(WebAuthnCredentialAlgorithmTestCases))]
    public void GetAlgorithm_EachIncompleteKey_ReturnsNull(COSE.Algorithm algorithm)
    {
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: algorithm);
        var key = authenticator.GetCosePublicKey();

        for (var length = 0; length < key.Length; length++)
        {
            Assert.True(WebAuthnCredentialAlgorithms.GetAlgorithm(key.AsMemory(0, length)) is null,
                $"Length {length} gave an algorithm.");
        }
    }

    /// <summary>
    /// A label that is not an integer comes before the algorithm. The method skips it and still finds the algorithm.
    /// </summary>
    [Fact]
    public void GetAlgorithm_TextLabelBeforeAlgorithm_ReturnsAlgorithm()
    {
        var writer = new CborWriter(CborConformanceMode.Lax);
        writer.WriteStartMap(2);
        writer.WriteTextString("label");
        writer.WriteTextString("value");
        writer.WriteInt32((int)COSE.KeyCommonParameter.Alg);
        writer.WriteInt32((int)COSE.Algorithm.ES384);
        writer.WriteEndMap();

        Assert.Equal(COSE.Algorithm.ES384, WebAuthnCredentialAlgorithms.GetAlgorithm(writer.Encode()));
    }

    public static TheoryData<byte[]> KeysWithoutReadableAlgorithm()
    {
        // A map with a key type and no algorithm.
        var noAlgorithm = new CborWriter(CborConformanceMode.Lax);
        noAlgorithm.WriteStartMap(1);
        noAlgorithm.WriteInt32((int)COSE.KeyCommonParameter.KeyType);
        noAlgorithm.WriteInt32((int)COSE.KeyType.EC2);
        noAlgorithm.WriteEndMap();

        // A map whose algorithm value is text.
        var textAlgorithm = new CborWriter(CborConformanceMode.Lax);
        textAlgorithm.WriteStartMap(1);
        textAlgorithm.WriteInt32((int)COSE.KeyCommonParameter.Alg);
        textAlgorithm.WriteTextString(nameof(COSE.Algorithm.ES256));
        textAlgorithm.WriteEndMap();

        // A tagged CBOR value, a data type that the key decoder does not support.
        var tagged = new CborWriter(CborConformanceMode.Lax);
        tagged.WriteTag(CborTag.DateTimeString);
        tagged.WriteTextString("2026-12-07T00:00:00Z");

        // A CBOR value that is not a map.
        var notAMap = new CborWriter(CborConformanceMode.Lax);
        notAMap.WriteInt32((int)COSE.Algorithm.ES256);

        return new TheoryData<byte[]>
        {
            Array.Empty<byte>(),
            // Bytes that are not valid CBOR.
            new byte[] { 0xFF, 0x00, 0x13 },
            noAlgorithm.Encode(),
            textAlgorithm.Encode(),
            notAMap.Encode(),
            tagged.Encode(),
        };
    }

    [Theory]
    [MemberData(nameof(WebAuthnCredentialAlgorithmTestCases.AcceptedAlgorithms),
        MemberType = typeof(WebAuthnCredentialAlgorithmTestCases))]
    public void GetAlgorithm_Base64UrlKeyOfAcceptedAlgorithm_ReturnsAlgorithm(COSE.Algorithm algorithm)
    {
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: algorithm);

        Assert.Equal(algorithm,
            WebAuthnCredentialAlgorithms.GetAlgorithm(CoreHelpers.Base64UrlEncode(authenticator.GetCosePublicKey())));
    }

    /// <summary>
    /// A stored value that is not a base64url-encoded key gives <c>null</c> and does not throw.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("A")] // A length that no base64url value can have.
    [InlineData("PublicKey3f2b8c1e-6d4a-4f0e-9b7c-2a1d5e8f9c3b")] // 45 characters, also an impossible length.
    [InlineData("ab*d")] // A valid length with a character that base64url does not use.
    public void GetAlgorithm_ValueThatIsNotBase64Url_ReturnsNull(string? value)
    {
        Assert.Null(WebAuthnCredentialAlgorithms.GetAlgorithm(value));
    }

    [Theory]
    [MemberData(nameof(KeysWithoutReadableAlgorithm))]
    public void GetAlgorithm_KeyWithoutReadableAlgorithm_ReturnsNull(byte[] key)
    {
        Assert.Null(WebAuthnCredentialAlgorithms.GetAlgorithm(key));
    }

    /// <summary>
    /// A key with its algorithm after the other fields gives the same algorithm as the key in its stored order.
    /// </summary>
    [Theory]
    [MemberData(nameof(WebAuthnCredentialAlgorithmTestCases.AcceptedAlgorithms),
        MemberType = typeof(WebAuthnCredentialAlgorithmTestCases))]
    public void GetAlgorithm_AlgorithmAfterOtherFields_ReturnsAlgorithm(COSE.Algorithm algorithm)
    {
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: algorithm);

        var key = MoveAlgorithmToEnd(authenticator.GetCosePublicKey());

        Assert.NotEqual(authenticator.GetCosePublicKey(), key);
        Assert.Equal(algorithm, WebAuthnCredentialAlgorithms.GetAlgorithm(key));
    }

    [Theory]
    [InlineData(COSE.Algorithm.RS256)]
    [InlineData(COSE.Algorithm.ES384)]
    public void NeedsReview_AlgorithmInSettings_ReturnsTrue(COSE.Algorithm algorithm)
    {
        var settings = new GlobalSettings.WebAuthnSettings { AlgorithmsNeedingReview = ["RS256", "ES384"] };

        Assert.True(WebAuthnCredentialAlgorithms.NeedsReview(algorithm, settings));
    }

    [Theory]
    [MemberData(nameof(WebAuthnCredentialAlgorithmTestCases.AcceptedAlgorithms),
        MemberType = typeof(WebAuthnCredentialAlgorithmTestCases))]
    public void NeedsReview_SettingsEmpty_ReturnsFalse(COSE.Algorithm algorithm)
    {
        Assert.False(WebAuthnCredentialAlgorithms.NeedsReview(algorithm, new GlobalSettings.WebAuthnSettings()));
    }

    [Fact]
    public void NeedsReview_AlgorithmNotInSettings_ReturnsFalse()
    {
        var settings = new GlobalSettings.WebAuthnSettings { AlgorithmsNeedingReview = ["RS256"] };

        Assert.False(WebAuthnCredentialAlgorithms.NeedsReview(COSE.Algorithm.ES384, settings));
    }

    /// <summary>
    /// A credential without a readable algorithm does not need review, also when the settings list every algorithm.
    /// </summary>
    [Fact]
    public void NeedsReview_NoAlgorithm_ReturnsFalse()
    {
        var settings = new GlobalSettings.WebAuthnSettings
        {
            AlgorithmsNeedingReview = Enum.GetNames<COSE.Algorithm>(),
        };

        Assert.False(WebAuthnCredentialAlgorithms.NeedsReview(null, settings));
    }

    [Theory]
    [InlineData(COSE.Algorithm.RS256, true)]
    [InlineData(COSE.Algorithm.ES384, false)]
    public void AnyTwoFactorKeyNeedsReview_OneStoredKey_MatchesSettings(COSE.Algorithm algorithm, bool expected)
    {
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: algorithm);
        var provider = StoredTwoFactorProvider(("Key1", TwoFactorKey(authenticator.GetCosePublicKey())));

        Assert.Equal(expected, WebAuthnCredentialAlgorithms.AnyTwoFactorKeyNeedsReview(provider, _rs256NeedsReview));
    }

    /// <summary>
    /// The check reads keys both as they are stored and as they are held in memory after a change, so the result
    /// does not depend on whether the user was just loaded or just changed.
    /// </summary>
    [Fact]
    public void AnyTwoFactorKeyNeedsReview_KeyHeldInMemory_MatchesSettings()
    {
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.RS256);
        var provider = new TwoFactorProvider
        {
            Enabled = true,
            MetaData = new Dictionary<string, object> { ["Key1"] = TwoFactorKey(authenticator.GetCosePublicKey()) },
        };

        Assert.True(WebAuthnCredentialAlgorithms.AnyTwoFactorKeyNeedsReview(provider, _rs256NeedsReview));
    }

    [Fact]
    public void AnyTwoFactorKeyNeedsReview_OneOfManyKeysListed_ReturnsTrue()
    {
        using var notListed = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.ES384);
        using var listed = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.RS256);
        var provider = StoredTwoFactorProvider(
            ("Key1", TwoFactorKey(notListed.GetCosePublicKey())),
            ("Key2", TwoFactorKey(listed.GetCosePublicKey())));

        Assert.True(WebAuthnCredentialAlgorithms.AnyTwoFactorKeyNeedsReview(provider, _rs256NeedsReview));
    }

    [Fact]
    public void AnyTwoFactorKeyNeedsReview_SettingsEmpty_ReturnsFalse()
    {
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.RS256);
        var provider = StoredTwoFactorProvider(("Key1", TwoFactorKey(authenticator.GetCosePublicKey())));

        Assert.False(WebAuthnCredentialAlgorithms.AnyTwoFactorKeyNeedsReview(provider,
            new GlobalSettings.WebAuthnSettings()));
    }

    [Fact]
    public void AnyTwoFactorKeyNeedsReview_NoProvider_ReturnsFalse()
    {
        Assert.False(WebAuthnCredentialAlgorithms.AnyTwoFactorKeyNeedsReview(null, _everyAlgorithmNeedsReview));
    }

    [Fact]
    public void AnyTwoFactorKeyNeedsReview_NoMetaData_ReturnsFalse()
    {
        var provider = new TwoFactorProvider { Enabled = true, MetaData = null! };

        Assert.False(WebAuthnCredentialAlgorithms.AnyTwoFactorKeyNeedsReview(provider, _everyAlgorithmNeedsReview));
    }

    /// <summary>
    /// While the user registers a 2FA passkey, the provider holds the registration options next to the keys. The
    /// check reads only the keys.
    /// </summary>
    [Fact]
    public void AnyTwoFactorKeyNeedsReview_OnlyPendingRegistration_ReturnsFalse()
    {
        var provider = StoredTwoFactorProvider(("pending", "{\"challenge\":\"AAAA\"}"));

        Assert.False(WebAuthnCredentialAlgorithms.AnyTwoFactorKeyNeedsReview(provider, _everyAlgorithmNeedsReview));
    }

    /// <summary>
    /// A stored key that cannot be read does not need review and does not hide a readable key that does.
    /// </summary>
    [Fact]
    public void AnyTwoFactorKeyNeedsReview_UnreadableKeyBeforeListedKey_ReturnsTrue()
    {
        using var listed = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.RS256);
        var provider = StoredTwoFactorProvider(
            ("Key1", "not a key"),
            ("Key2", TwoFactorKey(listed.GetCosePublicKey())));

        Assert.True(WebAuthnCredentialAlgorithms.AnyTwoFactorKeyNeedsReview(provider, _rs256NeedsReview));
    }

    /// <summary>
    /// A stored value that is not a key object does not need review, and the check does not throw.
    /// </summary>
    [Fact]
    public void AnyTwoFactorKeyNeedsReview_ValueThatIsNotKey_ReturnsFalse()
    {
        var provider = StoredTwoFactorProvider(("Key1", "not a key"));

        Assert.False(WebAuthnCredentialAlgorithms.AnyTwoFactorKeyNeedsReview(provider, _everyAlgorithmNeedsReview));
    }

    [Fact]
    public void AnyTwoFactorKeyNeedsReview_KeyWithoutPublicKey_ReturnsFalse()
    {
        var provider = StoredTwoFactorProvider(("Key1", TwoFactorKey(null)));

        Assert.False(WebAuthnCredentialAlgorithms.AnyTwoFactorKeyNeedsReview(provider, _everyAlgorithmNeedsReview));
    }

    [Fact]
    public void AnyTwoFactorKeyNeedsReview_KeyWithPublicKeyThatIsNotCoseKey_ReturnsFalse()
    {
        // Three zero bytes are not a COSE_Key.
        var provider = StoredTwoFactorProvider(("Key1", TwoFactorKey([0, 0, 0])));

        Assert.False(WebAuthnCredentialAlgorithms.AnyTwoFactorKeyNeedsReview(provider, _everyAlgorithmNeedsReview));
    }

    /// <summary>
    /// Returns the WebAuthn provider as the server reads it from a stored user, after a round trip through the
    /// serializer that passkey registration uses.
    /// </summary>
    private static TwoFactorProvider StoredTwoFactorProvider(params (string Id, object Value)[] metaData)
    {
        var writer = new User();
        writer.SetTwoFactorProviders(new Dictionary<TwoFactorProviderType, TwoFactorProvider>
        {
            [TwoFactorProviderType.WebAuthn] = new()
            {
                Enabled = true,
                MetaData = metaData.ToDictionary(m => m.Id, m => m.Value),
            },
        });

        var storedUser = new User { TwoFactorProviders = writer.TwoFactorProviders };
        return storedUser.GetTwoFactorProvider(TwoFactorProviderType.WebAuthn)!;
    }

    private static TwoFactorProvider.WebAuthnData TwoFactorKey(byte[]? publicKey) => new()
    {
        Name = "Key",
        Descriptor = new PublicKeyCredentialDescriptor([0]),
        PublicKey = publicKey!,
        RegDate = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc),
    };

    /// <summary>
    /// Returns the COSE_Key with the same fields and the algorithm field moved to the end of the map.
    /// </summary>
    private static byte[] MoveAlgorithmToEnd(byte[] cosePublicKey)
    {
        var reader = new CborReader(cosePublicKey, CborConformanceMode.Lax);
        var fieldCount = reader.ReadStartMap()!.Value;
        var fields = new List<(int Label, byte[] Value)>();
        for (var i = 0; i < fieldCount; i++)
        {
            fields.Add((reader.ReadInt32(), reader.ReadEncodedValue().ToArray()));
        }

        const int algorithmLabel = (int)COSE.KeyCommonParameter.Alg;
        var algorithmField = fields.Single(f => f.Label == algorithmLabel);
        var reorderedFields = fields.Where(f => f.Label != algorithmLabel).Append(algorithmField);

        var writer = new CborWriter(CborConformanceMode.Lax);
        writer.WriteStartMap(fieldCount);
        foreach (var (label, value) in reorderedFields)
        {
            writer.WriteInt32(label);
            writer.WriteEncodedValue(value);
        }

        writer.WriteEndMap();
        return writer.Encode();
    }
}

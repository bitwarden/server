using System.Formats.Cbor;
using Bit.AgentAccessRelay;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;
using Xunit;

namespace AgentAccessRelay.Test;

public class RelayIdentityTests
{
    public static TheoryData<string> Algorithms => new() { "Ed25519", "MlDsa65" };

    [Theory]
    [MemberData(nameof(Algorithms))]
    public void Verify_RustResponse_ReturnsFingerprint(string algorithm)
    {
        var fixtures = Fixtures(algorithm);
        var response = AuthResponse(fixtures);

        var fingerprint = RelayIdentity.Verify(response.CoseKey, response.CoseSign1, fixtures.Challenge);

        Assert.Equal(fixtures.FingerprintHex, fingerprint);
    }

    [Theory]
    [MemberData(nameof(Algorithms))]
    public void Verify_OtherChallenge_ReturnsNull(string algorithm)
    {
        var fixtures = Fixtures(algorithm);
        var response = AuthResponse(fixtures);

        Assert.Null(RelayIdentity.Verify(response.CoseKey, response.CoseSign1, fixtures.OtherChallenge));
    }

    [Theory]
    [MemberData(nameof(Algorithms))]
    public void Verify_TamperedSignature_ReturnsNull(string algorithm)
    {
        var fixtures = Fixtures(algorithm);
        var response = AuthResponse(fixtures);
        var sign1 = response.CoseSign1.ToArray();
        sign1[^1] ^= 0x01;

        Assert.Null(RelayIdentity.Verify(response.CoseKey, sign1, fixtures.Challenge));
    }

    [Fact]
    public void Verify_KeyOfOneAlgorithmWithSignatureOfTheOther_ReturnsNull()
    {
        var ed25519 = AuthResponse(RustFixtures.Ed25519);
        var mlDsa = AuthResponse(RustFixtures.MlDsa65);

        Assert.Null(RelayIdentity.Verify(ed25519.CoseKey, mlDsa.CoseSign1, RustFixtures.MlDsa65.Challenge));
        Assert.Null(RelayIdentity.Verify(mlDsa.CoseKey, ed25519.CoseSign1, RustFixtures.Ed25519.Challenge));
    }

    [Fact]
    public void Verify_SignatureFromAnotherKey_ReturnsNull()
    {
        var response = AuthResponse(RustFixtures.Ed25519);
        var (_, otherPublicKey) = NewEd25519Key();

        Assert.Null(RelayIdentity.Verify(Ed25519CoseKey(otherPublicKey), response.CoseSign1,
            RustFixtures.Ed25519.Challenge));
    }

    [Fact]
    public void Verify_Ed25519ResponseSignedHere_ReturnsFingerprintOfThatKey()
    {
        var (privateKey, publicKey) = NewEd25519Key();
        var challenge = RustFixtures.Ed25519.OtherChallenge;

        var fingerprint = RelayIdentity.Verify(Ed25519CoseKey(publicKey),
            CoseSign1(-8, Sign(new Ed25519Signer(), privateKey, challenge), challenge), challenge);

        Assert.Equal(RelayIdentity.Fingerprint(publicKey), fingerprint);
    }

    [Fact]
    public void Verify_MlDsa65ResponseSignedHere_ReturnsFingerprintOfThatKey()
    {
        var generator = new MLDsaKeyPairGenerator();
        generator.Init(new MLDsaKeyGenerationParameters(new SecureRandom(), MLDsaParameters.ml_dsa_65));
        var pair = generator.GenerateKeyPair();
        var publicKey = ((MLDsaPublicKeyParameters)pair.Public).GetEncoded();
        var challenge = RustFixtures.MlDsa65.OtherChallenge;
        var signature = Sign(new MLDsaSigner(MLDsaParameters.ml_dsa_65, deterministic: true), pair.Private, challenge);

        var fingerprint = RelayIdentity.Verify(MlDsa65CoseKey(publicKey), CoseSign1(-49, signature, challenge),
            challenge);

        Assert.Equal(RelayIdentity.Fingerprint(publicKey), fingerprint);
    }

    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 0xff })]
    [InlineData(new byte[] { 0xa0 })]
    [InlineData(new byte[] { 0x84, 0x40, 0xa0, 0xf6, 0x40 })]
    public void Verify_MalformedCose_ReturnsNull(byte[] garbage)
    {
        var response = AuthResponse(RustFixtures.Ed25519);

        Assert.Null(RelayIdentity.Verify(garbage, response.CoseSign1, RustFixtures.Ed25519.Challenge));
        Assert.Null(RelayIdentity.Verify(response.CoseKey, garbage, RustFixtures.Ed25519.Challenge));
    }

    private static RustFixtures Fixtures(string algorithm) =>
        algorithm == "Ed25519" ? RustFixtures.Ed25519 : RustFixtures.MlDsa65;

    private static AuthResponse AuthResponse(RustFixtures fixtures) =>
        Assert.IsType<AuthResponse>(RelayMessageCodec.Parse(fixtures.Message("authResponse")));

    private static (AsymmetricKeyParameter PrivateKey, byte[] PublicKey) NewEd25519Key()
    {
        var privateKey = new Ed25519PrivateKeyParameters(new SecureRandom());
        return (privateKey, privateKey.GeneratePublicKey().GetEncoded());
    }

    private static byte[] Sign(ISigner signer, ICipherParameters privateKey, byte[] message)
    {
        signer.Init(true, privateKey);
        signer.BlockUpdate(message, 0, message.Length);
        return signer.GenerateSignature();
    }

    /// <summary>
    /// Encodes an Ed25519 public key the way the Rust client does, including its <c>crv</c> value of -8.
    /// </summary>
    private static byte[] Ed25519CoseKey(byte[] publicKey) =>
        CoseMap((1, 1), (3, -8), (-1, -8), (-2, publicKey));

    private static byte[] MlDsa65CoseKey(byte[] publicKey) =>
        CoseMap((1, 7), (3, -49), (-1, publicKey));

    private static byte[] CoseSign1(int algorithm, byte[] signature, byte[] challenge)
    {
        var writer = new CborWriter();
        writer.WriteStartArray(4);
        writer.WriteByteString(CoseMap((1, algorithm)));
        writer.WriteStartMap(0);
        writer.WriteEndMap();
        writer.WriteByteString(challenge);
        writer.WriteByteString(signature);
        writer.WriteEndArray();
        return writer.Encode();
    }

    private static byte[] CoseMap(params (int Label, object Value)[] entries)
    {
        var writer = new CborWriter();
        writer.WriteStartMap(entries.Length);
        foreach (var (label, value) in entries)
        {
            writer.WriteInt32(label);
            if (value is byte[] bytes)
            {
                writer.WriteByteString(bytes);
            }
            else
            {
                writer.WriteInt32((int)value);
            }
        }
        writer.WriteEndMap();
        return writer.Encode();
    }
}

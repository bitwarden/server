using System.Formats.Cbor;
using System.Security.Cryptography;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;

namespace Bit.AgentAccessRelay;

/// <summary>
/// Verifies the challenge response that proves a client holds its identity key, as <c>ap-relay-protocol</c> defines
/// it: the identity is a COSE key, the response a COSE_Sign1 whose payload is the challenge.
/// </summary>
/// <remarks>
/// Ed25519 and ML-DSA-65 keys are accepted; the Rust clients use ML-DSA-65 by default. They sign the raw challenge
/// bytes, not the COSE Sig_structure, so that is what is verified here.
/// </remarks>
internal static class RelayIdentity
{
    private const CborTag CoseSign1Tag = (CborTag)18;
    private const int HeaderAlgorithmLabel = 1;
    private const int KeyTypeLabel = 1;
    private const int KeyAlgorithmLabel = 3;
    private const int AkpPublicKeyLabel = -1;
    private const int OkpPublicKeyLabel = -2;
    private const int KeyTypeOkp = 1;
    private const int KeyTypeAkp = 7;
    private const int AlgorithmEdDsa = -8;
    private const int AlgorithmMlDsa65 = -49;

    /// <summary>
    /// Returns the identity's fingerprint, the lowercase hex SHA-256 of its public key, when the response is a valid
    /// signature over the challenge by that key; otherwise <see langword="null"/>.
    /// </summary>
    public static string? Verify(byte[] coseKey, byte[] coseSign1, byte[] challenge)
    {
        try
        {
            if (ReadPublicKey(coseKey) is not var (algorithm, publicKey)
                || !TryReadSign1(coseSign1, out var signatureAlgorithm, out var payload, out var signature)
                || signatureAlgorithm != algorithm
                || !challenge.AsSpan().SequenceEqual(payload))
            {
                return null;
            }

            var signer = CreateVerifier(algorithm, publicKey);
            signer.BlockUpdate(challenge, 0, challenge.Length);
            return signer.VerifySignature(signature) ? Fingerprint(publicKey) : null;
        }
        catch (Exception e) when (e is CborContentException or InvalidOperationException or FormatException
                                      or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// The relay address of an identity: the lowercase hex SHA-256 of its raw public key.
    /// </summary>
    public static string Fingerprint(ReadOnlySpan<byte> publicKey) =>
        Convert.ToHexStringLower(SHA256.HashData(publicKey));

    private static ISigner CreateVerifier(int algorithm, byte[] publicKey)
    {
        ISigner signer;
        ICipherParameters key;
        if (algorithm == AlgorithmEdDsa)
        {
            signer = new Ed25519Signer();
            key = new Ed25519PublicKeyParameters(publicKey);
        }
        else
        {
            signer = new MLDsaSigner(MLDsaParameters.ml_dsa_65, deterministic: true);
            key = MLDsaPublicKeyParameters.FromEncoding(MLDsaParameters.ml_dsa_65, publicKey);
        }

        signer.Init(false, key);
        return signer;
    }

    private static (int Algorithm, byte[] PublicKey)? ReadPublicKey(byte[] coseKey)
    {
        var parameters = ReadIntegerLabelMap(coseKey);
        var keyType = parameters.GetValueOrDefault(KeyTypeLabel) as int?;
        var algorithm = parameters.GetValueOrDefault(KeyAlgorithmLabel) as int?;

        return (keyType, algorithm) switch
        {
            (KeyTypeOkp, AlgorithmEdDsa) when parameters.GetValueOrDefault(OkpPublicKeyLabel) is byte[] { Length: 32 } x
                => (AlgorithmEdDsa, x),
            (KeyTypeAkp, AlgorithmMlDsa65) when parameters.GetValueOrDefault(AkpPublicKeyLabel) is byte[] { Length: 1952 } pub
                => (AlgorithmMlDsa65, pub),
            _ => null,
        };
    }

    private static bool TryReadSign1(byte[] coseSign1, out int? algorithm, out byte[] payload, out byte[] signature)
    {
        algorithm = null;
        payload = [];
        signature = [];

        var reader = new CborReader(coseSign1, CborConformanceMode.Lax);
        if (reader.PeekState() == CborReaderState.Tag && reader.ReadTag() != CoseSign1Tag)
        {
            return false;
        }

        if (reader.ReadStartArray() != 4)
        {
            return false;
        }

        algorithm = ReadIntegerLabelMap(reader.ReadByteString()).GetValueOrDefault(HeaderAlgorithmLabel) as int?;
        reader.SkipValue(); // unprotected header
        if (reader.PeekState() != CborReaderState.ByteString)
        {
            return false; // the protocol never detaches the payload
        }

        payload = reader.ReadByteString();
        signature = reader.ReadByteString();
        reader.ReadEndArray();
        return true;
    }

    /// <summary>
    /// Reads a CBOR map, keeping the entries with integer labels and integer or byte string values.
    /// </summary>
    private static Dictionary<int, object> ReadIntegerLabelMap(byte[] encoded)
    {
        var reader = new CborReader(encoded, CborConformanceMode.Lax);
        var entries = new Dictionary<int, object>();
        reader.ReadStartMap();
        while (reader.PeekState() != CborReaderState.EndMap)
        {
            if (reader.PeekState() is not (CborReaderState.UnsignedInteger or CborReaderState.NegativeInteger))
            {
                reader.SkipValue();
                reader.SkipValue();
                continue;
            }

            var label = reader.ReadInt32();
            switch (reader.PeekState())
            {
                case CborReaderState.UnsignedInteger or CborReaderState.NegativeInteger:
                    entries[label] = reader.ReadInt32();
                    break;
                case CborReaderState.ByteString:
                    entries[label] = reader.ReadByteString();
                    break;
                default:
                    reader.SkipValue();
                    break;
            }
        }

        reader.ReadEndMap();
        return entries;
    }
}

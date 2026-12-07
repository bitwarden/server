using System.Formats.Cbor;
using Bit.Core.Utilities;
using Fido2NetLib;
using Fido2NetLib.Objects;

namespace Bit.Core.Auth.Utilities;

/// <summary>
/// The key algorithms of WebAuthn credentials: the algorithms that the server accepts when a user registers a
/// credential, and the algorithm of a stored credential public key.
/// </summary>
public static class WebAuthnCredentialAlgorithms
{
    /// <summary>
    /// The accepted algorithms, from most to least preferred. An authenticator creates the credential with the first
    /// algorithm in this list that it supports, and the server rejects a credential whose algorithm is not in the list.
    /// </summary>
    public static IReadOnlyList<PubKeyCredParam> PreferenceOrder { get; } =
    [
        PubKeyCredParam.ES512,
        PubKeyCredParam.ES384,
        PubKeyCredParam.PS512,
        PubKeyCredParam.PS384,
        PubKeyCredParam.PS256,
        PubKeyCredParam.RS512,
        PubKeyCredParam.RS384,
        PubKeyCredParam.RS256,
        PubKeyCredParam.Ed25519,
        PubKeyCredParam.ES256,
    ];

    /// <summary>
    /// Reads the algorithm of a credential public key that is stored as a base64url-encoded COSE_Key.
    /// </summary>
    /// <param name="base64UrlCosePublicKey">The base64url-encoded COSE_Key.</param>
    /// <returns>
    /// The algorithm, or <c>null</c> when the value is not valid base64url or the key has no readable algorithm.
    /// </returns>
    public static COSE.Algorithm? GetAlgorithm(string? base64UrlCosePublicKey)
    {
        if (string.IsNullOrEmpty(base64UrlCosePublicKey))
        {
            return null;
        }

        byte[] cosePublicKey;
        try
        {
            cosePublicKey = CoreHelpers.Base64UrlDecode(base64UrlCosePublicKey);
        }
        catch (Exception e) when (e is FormatException or InvalidOperationException)
        {
            return null;
        }

        return GetAlgorithm(cosePublicKey);
    }

    /// <summary>
    /// Reads the algorithm of a credential public key that is encoded as a COSE_Key.
    /// </summary>
    /// <param name="cosePublicKey">The COSE_Key bytes.</param>
    /// <returns>The algorithm, or <c>null</c> when the key has no readable algorithm.</returns>
    /// <remarks>
    /// The method reads the map entries only until it finds the algorithm, so the rest of the key can be incomplete.
    /// </remarks>
    public static COSE.Algorithm? GetAlgorithm(ReadOnlyMemory<byte> cosePublicKey)
    {
        try
        {
            var reader = new CborReader(cosePublicKey, CborConformanceMode.Lax);
            reader.ReadStartMap();
            while (reader.PeekState() != CborReaderState.EndMap)
            {
                long? label = null;
                if (IsInteger(reader.PeekState()))
                {
                    label = reader.ReadInt64();
                }
                else
                {
                    reader.SkipValue();
                }

                if (label == (long)COSE.KeyCommonParameter.Alg)
                {
                    return IsInteger(reader.PeekState()) ? (COSE.Algorithm)reader.ReadInt32() : null;
                }

                reader.SkipValue();
            }
        }
        catch (Exception e) when (e is CborContentException or InvalidOperationException or OverflowException)
        {
            return null;
        }

        return null;
    }

    private static bool IsInteger(CborReaderState state) =>
        state is CborReaderState.UnsignedInteger or CborReaderState.NegativeInteger;
}

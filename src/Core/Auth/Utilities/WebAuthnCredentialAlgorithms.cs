using Bit.Core.Auth.Models;
using Bit.Core.Settings;
using Bit.Core.Utilities;
using Fido2NetLib;
using Fido2NetLib.Cbor;
using Fido2NetLib.Objects;

namespace Bit.Core.Auth.Utilities;

/// <summary>
/// The key algorithms of WebAuthn credentials: the algorithms that the server accepts when a user registers a
/// credential, and the algorithm of a stored credential public key.
/// </summary>
public static class WebAuthnCredentialAlgorithms
{
    private const long AlgorithmLabel = (long)COSE.KeyCommonParameter.Alg;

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
    /// Reads the algorithm of a credential public key that is encoded as a COSE_Key. The key is decoded with the same
    /// decoder that verifies the credential's signatures.
    /// </summary>
    /// <param name="cosePublicKey">The COSE_Key bytes.</param>
    /// <returns>
    /// The algorithm, or <c>null</c> when the bytes are empty or are not a COSE_Key with an integer algorithm.
    /// </returns>
    public static COSE.Algorithm? GetAlgorithm(ReadOnlyMemory<byte> cosePublicKey)
    {
        if (cosePublicKey.IsEmpty)
        {
            return null;
        }

        try
        {
            if (CborObject.Decode(cosePublicKey) is not CborMap key)
            {
                return null;
            }

            var algorithm = key.GetValue(AlgorithmLabel);
            if (algorithm.Type != CborType.Integer)
            {
                return null;
            }

            return (COSE.Algorithm)(int)algorithm;
        }
        // The decoder throws the base Exception type for CBOR data types that it does not support, and GetValue
        // throws when the key has no algorithm, so no narrower filter covers every unreadable key.
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// Returns whether the user should review a credential with <paramref name="algorithm"/>: the algorithm is in
    /// <see cref="GlobalSettings.WebAuthnSettings.CoseAlgorithmsNeedingReview"/>. A credential without a readable
    /// algorithm does not need review.
    /// </summary>
    public static bool NeedsReview(COSE.Algorithm? algorithm, GlobalSettings.WebAuthnSettings settings)
    {
        return algorithm.HasValue && settings.CoseAlgorithmsNeedingReview.Contains(algorithm.Value);
    }

    /// <summary>
    /// Returns whether the user should review one or more of the keys of a WebAuthn 2FA provider. A stored key
    /// that cannot be read does not need review.
    /// </summary>
    /// <param name="provider">The user's WebAuthn 2FA provider, or <c>null</c> when the user has none.</param>
    public static bool AnyTwoFactorKeyNeedsReview(TwoFactorProvider? provider,
        GlobalSettings.WebAuthnSettings settings)
    {
        if (provider?.MetaData is null)
        {
            return false;
        }

        return provider.MetaData
            .Where(k => k.Key.StartsWith("Key"))
            .Any(k => TwoFactorKeyNeedsReview(k.Value, settings));
    }

    private static bool TwoFactorKeyNeedsReview(object storedKey, GlobalSettings.WebAuthnSettings settings)
    {
        try
        {
            var key = new TwoFactorProvider.WebAuthnData((dynamic)storedKey);
            return NeedsReview(GetAlgorithm(key.PublicKey), settings);
        }
        // Callers check every stored key of the user, so one stored key that cannot be read must not fail them.
        catch (Exception)
        {
            return false;
        }
    }
}

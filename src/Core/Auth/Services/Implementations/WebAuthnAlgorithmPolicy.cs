using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Bit.Core.Auth.Utilities;
using Bit.Core.Settings;
using Fido2NetLib;
using Fido2NetLib.Cbor;
using Fido2NetLib.Objects;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Bit.Core.Auth.Services;

/// <inheritdoc />
/// <remarks>
/// This policy reads the CBOR data with the fido2-net-lib decoder and the same lookup rules that fido2-net-lib uses.
/// Thus the policy and fido2-net-lib always read the same algorithm and key type from the same bytes.
/// </remarks>
public class WebAuthnAlgorithmPolicy : IWebAuthnAlgorithmPolicy
{
    /// <summary>
    /// Byte offsets in the WebAuthn authenticator data, as defined in
    /// <see href="https://www.w3.org/TR/webauthn-3/#sctn-authenticator-data"/>.
    /// </summary>
    private const int _flagsOffset = 32;
    private const int _attestedCredentialDataOffset = 37;
    private const int _aaGuidLength = 16;
    private const int _credentialIdLengthSize = 2;
    private const byte _attestedCredentialDataFlag = 0x40;

    /// <summary>
    /// The COSE key type that each algorithm requires. fido2-net-lib selects the key import from the key type,
    /// not from the algorithm, so the policy must check both values.
    /// </summary>
    private static readonly IReadOnlyDictionary<COSE.Algorithm, COSE.KeyType> _keyTypeByAlgorithm =
        new Dictionary<COSE.Algorithm, COSE.KeyType>
        {
            [COSE.Algorithm.EdDSA] = COSE.KeyType.OKP,
            [COSE.Algorithm.ES256] = COSE.KeyType.EC2,
            [COSE.Algorithm.ES384] = COSE.KeyType.EC2,
            [COSE.Algorithm.ES512] = COSE.KeyType.EC2,
            [COSE.Algorithm.RS256] = COSE.KeyType.RSA,
            [COSE.Algorithm.RS384] = COSE.KeyType.RSA,
            [COSE.Algorithm.RS512] = COSE.KeyType.RSA,
            [COSE.Algorithm.PS256] = COSE.KeyType.RSA,
            [COSE.Algorithm.PS384] = COSE.KeyType.RSA,
            [COSE.Algorithm.PS512] = COSE.KeyType.RSA,
        };

    /// <summary>
    /// The algorithm names that the allowlist accepts: the algorithms in
    /// <see cref="WebAuthnCredentialAlgorithms.PreferenceOrder"/>.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, COSE.Algorithm> _supportedAlgorithmsByName =
        WebAuthnCredentialAlgorithms.PreferenceOrder
            .Select(p => p.Alg)
            .Where(_keyTypeByAlgorithm.ContainsKey)
            .ToDictionary(alg => alg.ToString(), alg => alg, StringComparer.OrdinalIgnoreCase);

    private readonly IReadOnlySet<COSE.Algorithm>? _allowedAlgorithms;
    private readonly IReadOnlySet<COSE.KeyType>? _allowedKeyTypes;
    private readonly ILogger<WebAuthnAlgorithmPolicy> _logger;

    /// <summary>
    /// <c>true</c> when <c>globalSettings:fido2:allowedAlgorithms</c> is set. When it is not set, each check allows
    /// the credential without parsing it, so the server behaves as it did before the allowlist.
    /// </summary>
    [MemberNotNullWhen(true, nameof(_allowedAlgorithms), nameof(_allowedKeyTypes))]
    private bool IsAllowlistSet => _allowedAlgorithms is not null;

    public WebAuthnAlgorithmPolicy(GlobalSettings globalSettings, ILogger<WebAuthnAlgorithmPolicy> logger)
    {
        _logger = logger;
        _allowedAlgorithms = ParseAllowedAlgorithms(globalSettings.Fido2?.AllowedAlgorithms);

        if (_allowedAlgorithms is null)
        {
            PubKeyCredParams = WebAuthnCredentialAlgorithms.PreferenceOrder;
            _logger.LogInformation(
                "globalSettings:fido2:allowedAlgorithms is not set. WebAuthn credentials can use all supported " +
                "algorithms.");
            return;
        }

        _allowedKeyTypes = _allowedAlgorithms.Select(alg => _keyTypeByAlgorithm[alg]).ToHashSet();
        // Keep the server's preference order. The allowlist only removes algorithms from it.
        PubKeyCredParams = WebAuthnCredentialAlgorithms.PreferenceOrder
            .Where(p => _allowedAlgorithms.Contains(p.Alg))
            .ToList();
        _logger.LogInformation(
            "globalSettings:fido2:allowedAlgorithms is set. WebAuthn credentials can use only these algorithms: " +
            "{AllowedAlgorithms}.",
            string.Join(", ", PubKeyCredParams.Select(p => p.Alg)));
    }

    public IReadOnlyList<PubKeyCredParam> PubKeyCredParams { get; }

    /// <summary>
    /// Makes sure that <c>globalSettings:fido2:allowedAlgorithms</c> uses only indexed keys, for example
    /// <c>globalSettings__fido2__allowedAlgorithms__0=ES256</c>.
    /// </summary>
    /// <remarks>
    /// The configuration binder fills the list only from indexed keys. It ignores one value, for example
    /// <c>globalSettings__fido2__allowedAlgorithms=ES256,RS256</c>, and the server then runs with no allowlist.
    /// A blank value is permitted, because a JSON empty array also gives a blank value. Both mean "not set".
    /// </remarks>
    /// <param name="globalSettingsSection">The configuration section that binds to <see cref="GlobalSettings"/>.</param>
    /// <exception cref="InvalidOperationException">The setting is malformed: its values are not indexed.</exception>
    public static void ThrowIfAllowedAlgorithmsNotIndexed(IConfiguration globalSettingsSection)
    {
        var allowedAlgorithms = globalSettingsSection.GetSection("fido2:allowedAlgorithms");
        if (string.IsNullOrWhiteSpace(allowedAlgorithms.Value))
        {
            return;
        }

        var path = allowedAlgorithms.Path;
        throw new InvalidOperationException(
            $"{path} is malformed: the values are not indexed, so the server cannot read the allowlist. " +
            $"Set each algorithm with an indexed key, for example " +
            $"{path}:0=ES256 and {path}:1=RS256 (environment variables: {path.Replace(":", "__")}__0=ES256).");
    }

    /// <summary>
    /// Converts the configured algorithm names to COSE algorithms.
    /// </summary>
    /// <returns><c>null</c> when <paramref name="algorithmNames"/> is null or empty, which allows all algorithms.</returns>
    /// <exception cref="InvalidOperationException">A name is not a supported COSE algorithm name.</exception>
    public static IReadOnlySet<COSE.Algorithm>? ParseAllowedAlgorithms(IEnumerable<string?>? algorithmNames)
    {
        var names = algorithmNames?.ToList();
        if (names is null || names.Count == 0)
        {
            return null;
        }

        var allowedAlgorithms = new HashSet<COSE.Algorithm>();
        foreach (var name in names)
        {
            if (name is null || !_supportedAlgorithmsByName.TryGetValue(name.Trim(), out var algorithm))
            {
                throw new InvalidOperationException(
                    $"globalSettings:fido2:allowedAlgorithms contains the unknown algorithm \"{name}\". " +
                    $"Supported algorithms: {string.Join(", ", _supportedAlgorithmsByName.Keys)}.");
            }

            allowedAlgorithms.Add(algorithm);
        }

        return allowedAlgorithms;
    }

    public bool IsAttestationAllowed(AuthenticatorAttestationRawResponse attestationResponse)
    {
        if (!IsAllowlistSet)
        {
            return true;
        }

        var attestationObject = attestationResponse?.Response?.AttestationObject;
        if (attestationObject is null || attestationObject.Length == 0 ||
            !TryDecode(attestationObject, out var decoded) ||
            decoded is not CborMap attestation ||
            attestation["authData"] is not CborByteString authenticatorData ||
            attestation["attStmt"] is not CborMap attestationStatement)
        {
            _logger.LogWarning("Rejected a WebAuthn registration because the attestation object is malformed.");
            return false;
        }

        if (!TryGetCredentialPublicKey(authenticatorData.Value, out var credentialPublicKey))
        {
            _logger.LogWarning("Rejected a WebAuthn registration because the authenticator data is malformed.");
            return false;
        }

        return IsCoseKeyAllowed(credentialPublicKey, "registration") &&
               IsAttestationStatementAllowed(attestationStatement);
    }

    public bool IsCredentialPublicKeyAllowed(byte[]? credentialPublicKey)
    {
        if (!IsAllowlistSet)
        {
            return true;
        }

        if (credentialPublicKey is null || credentialPublicKey.Length == 0 ||
            !TryDecode(credentialPublicKey, out var decoded))
        {
            _logger.LogWarning("Rejected a WebAuthn assertion because the stored credential public key is malformed.");
            return false;
        }

        return IsCoseKeyAllowed(decoded, "assertion");
    }

    public bool IsCredentialPublicKeyAllowedForChallenge(byte[]? credentialPublicKey)
    {
        if (!IsAllowlistSet)
        {
            return true;
        }

        if (credentialPublicKey is null || credentialPublicKey.Length == 0 ||
            !TryDecode(credentialPublicKey, out var decoded) ||
            !TryGetCoseKeyParameters(decoded, out var coseAlgorithm, out var coseKeyType))
        {
            _logger.LogInformation(
                "Left a WebAuthn credential out of a two-factor challenge because its stored public key is malformed.");
            return false;
        }

        if (!IsAlgorithmAndKeyTypeAllowed(coseAlgorithm, coseKeyType))
        {
            _logger.LogInformation(
                "Left a WebAuthn credential out of a two-factor challenge because it uses algorithm {Algorithm} " +
                "with key type {KeyType}, which globalSettings:fido2:allowedAlgorithms does not allow.",
                coseAlgorithm, coseKeyType);
            return false;
        }

        return true;
    }

    public bool IsAssertionAllowed(AuthenticatorAssertionRawResponse assertionResponse)
    {
        if (!IsAllowlistSet)
        {
            return true;
        }

        var authenticatorData = assertionResponse?.Response?.AuthenticatorData;
        if (authenticatorData is null || authenticatorData.Length < _attestedCredentialDataOffset)
        {
            _logger.LogWarning("Rejected a WebAuthn assertion because the authenticator data is malformed.");
            return false;
        }

        // fido2-net-lib imports the public key in attested credential data before it verifies the signature.
        if ((authenticatorData[_flagsOffset] & _attestedCredentialDataFlag) != 0)
        {
            _logger.LogWarning(
                "Rejected a WebAuthn assertion because the authenticator data contains attested credential data.");
            return false;
        }

        return true;
    }

    /// <summary>
    /// Checks the COSE key type and algorithm. The key type must agree with the algorithm, because fido2-net-lib
    /// imports an "OKP" key through libsodium even when the algorithm claims to be "ES256".
    /// </summary>
    private bool IsCoseKeyAllowed(CborObject? coseKey, string ceremony)
    {
        if (!TryGetCoseKeyParameters(coseKey, out var coseAlgorithm, out var coseKeyType))
        {
            _logger.LogWarning("Rejected a WebAuthn {Ceremony} because the credential public key is malformed.",
                ceremony);
            return false;
        }

        if (!IsAlgorithmAndKeyTypeAllowed(coseAlgorithm, coseKeyType))
        {
            _logger.LogWarning(
                "Rejected a WebAuthn {Ceremony} because the credential uses algorithm {Algorithm} with key type " +
                "{KeyType}, which globalSettings:fido2:allowedAlgorithms does not allow.",
                ceremony, coseAlgorithm, coseKeyType);
            return false;
        }

        return true;
    }

    private bool IsAlgorithmAndKeyTypeAllowed(COSE.Algorithm coseAlgorithm, COSE.KeyType coseKeyType) =>
        _allowedAlgorithms!.Contains(coseAlgorithm) && _keyTypeByAlgorithm[coseAlgorithm] == coseKeyType;

    /// <summary>
    /// Reads the COSE key type and algorithm of a credential public key.
    /// </summary>
    /// <returns><c>false</c> when the key is not a CBOR map with integer "kty" and "alg" values.</returns>
    private static bool TryGetCoseKeyParameters(CborObject? coseKey, out COSE.Algorithm coseAlgorithm,
        out COSE.KeyType coseKeyType)
    {
        coseAlgorithm = default;
        coseKeyType = default;
        if (coseKey is not CborMap coseKeyMap ||
            !TryGetInteger(GetIntegerValue(coseKeyMap, (long)COSE.KeyCommonParameter.KeyType), out var keyType) ||
            !TryGetInteger(GetIntegerValue(coseKeyMap, (long)COSE.KeyCommonParameter.Alg), out var algorithm))
        {
            return false;
        }

        // Use the same narrowing conversion as fido2-net-lib.
        coseAlgorithm = (COSE.Algorithm)(int)algorithm;
        coseKeyType = (COSE.KeyType)(int)keyType;
        return true;
    }

    /// <summary>
    /// Checks the "alg" and "x5c" members of the attestation statement. The "packed", "tpm", and "apple" formats
    /// import the public key of the first x5c certificate with fido2-net-lib, so an Ed25519 certificate also
    /// reaches libsodium.
    /// </summary>
    private bool IsAttestationStatementAllowed(CborMap attestationStatement)
    {
        if (TryGetInteger(attestationStatement["alg"], out var statementAlgorithm) &&
            !_allowedAlgorithms!.Contains((COSE.Algorithm)(int)statementAlgorithm))
        {
            _logger.LogWarning(
                "Rejected a WebAuthn registration because the attestation statement uses algorithm {Algorithm}, " +
                "which globalSettings:fido2:allowedAlgorithms does not allow.",
                (COSE.Algorithm)(int)statementAlgorithm);
            return false;
        }

        if (attestationStatement["x5c"] is not CborArray certificates)
        {
            return true;
        }

        foreach (var certificate in certificates)
        {
            if (certificate is not CborByteString certificateBytes ||
                !TryGetCertificateKeyType(certificateBytes.Value, out var certificateKeyType))
            {
                _logger.LogWarning(
                    "Rejected a WebAuthn registration because an attestation certificate is malformed.");
                return false;
            }

            if (certificateKeyType is { } keyType && !_allowedKeyTypes!.Contains(keyType))
            {
                _logger.LogWarning(
                    "Rejected a WebAuthn registration because an attestation certificate has a {KeyType} key, " +
                    "which globalSettings:fido2:allowedAlgorithms does not allow.",
                    keyType);
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Finds the COSE credential public key in the authenticator data of a registration.
    /// This is the same layout that fido2-net-lib reads in <c>AuthenticatorData.Parse</c>.
    /// </summary>
    private static bool TryGetCredentialPublicKey(byte[] authenticatorData, out CborObject? credentialPublicKey)
    {
        credentialPublicKey = null;
        if (authenticatorData.Length < _attestedCredentialDataOffset ||
            (authenticatorData[_flagsOffset] & _attestedCredentialDataFlag) == 0)
        {
            return false;
        }

        var credentialIdLengthOffset = _attestedCredentialDataOffset + _aaGuidLength;
        if (authenticatorData.Length < credentialIdLengthOffset + _credentialIdLengthSize)
        {
            return false;
        }

        var credentialIdLength = BinaryPrimitives.ReadUInt16BigEndian(
            authenticatorData.AsSpan(credentialIdLengthOffset, _credentialIdLengthSize));
        var credentialPublicKeyOffset = credentialIdLengthOffset + _credentialIdLengthSize + credentialIdLength;
        if (authenticatorData.Length <= credentialPublicKeyOffset)
        {
            return false;
        }

        return TryDecode(authenticatorData.AsMemory(credentialPublicKeyOffset), out credentialPublicKey);
    }

    /// <summary>
    /// Gets the COSE key type of an X.509 certificate public key.
    /// </summary>
    /// <param name="keyType">The key type, or <c>null</c> when it is not a key type that fido2-net-lib imports.</param>
    /// <returns><c>false</c> when the certificate is malformed.</returns>
    private static bool TryGetCertificateKeyType(byte[] certificateBytes, out COSE.KeyType? keyType)
    {
        keyType = null;
        string keyAlgorithmOid;
        try
        {
            using var certificate = X509CertificateLoader.LoadCertificate(certificateBytes);
            keyAlgorithmOid = certificate.GetKeyAlgorithm();
        }
        catch (CryptographicException)
        {
            return false;
        }

        try
        {
            keyType = COSE.GetKeyTypeFromOid(keyAlgorithmOid);
        }
        catch (Exception)
        {
            // fido2-net-lib throws a general Exception for an OID it does not map. It cannot import such a key.
        }

        return true;
    }

    /// <summary>
    /// Gets the value of the first integer key that matches <paramref name="key"/>, as fido2-net-lib does in
    /// <c>CborMap.GetValue</c>.
    /// </summary>
    private static CborObject? GetIntegerValue(CborMap map, long key)
    {
        foreach (var (mapKey, value) in map)
        {
            if (TryGetInteger(mapKey, out var integerKey) && integerKey == key)
            {
                return value;
            }
        }

        return null;
    }

    private static bool TryGetInteger(CborObject? cborObject, out long value)
    {
        if (cborObject?.Type == CborType.Integer)
        {
            value = (long)cborObject;
            return true;
        }

        value = 0;
        return false;
    }

    /// <summary>
    /// Decodes the first CBOR item in <paramref name="data"/>. Data after the first item is ignored, as in
    /// fido2-net-lib, because extension data can follow the credential public key.
    /// </summary>
    private static bool TryDecode(ReadOnlyMemory<byte> data, out CborObject? decoded)
    {
        try
        {
            decoded = CborObject.Decode(data);
            return true;
        }
        catch (Exception)
        {
            // The fido2-net-lib decoder throws several exception types for malformed CBOR, including Exception.
            decoded = null;
            return false;
        }
    }
}

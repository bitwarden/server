using System.ComponentModel.DataAnnotations;
using Bit.Core.Enums;

#nullable enable

namespace Bit.Core.Utilities;

/// <summary>
/// Validates a symmetrically encrypted string (SDK <c>EncString</c>): "head.b64iv=|b64ct=|b64mac=", "7.b64cose=",
/// or the legacy headerless "b64iv=|b64ct=[|b64mac=]".
/// </summary>
public class EncryptedStringAttribute : ValidationAttribute
{
    private const int _ivBytes = 16;
    private const int _macBytes = 32; // HMAC-SHA256

    /// <summary>
    /// The expected decoded byte length of every piece of an encrypted string, per encryption type.
    /// The number of entries is the number of required pieces.
    /// </summary>
    internal static readonly Dictionary<EncryptionType, int[]> _encryptionTypeToRequiredPiecesMap = new()
    {
        [EncryptionType.AesCbc256_B64] = [_ivBytes, EncryptedPieces.AnyLength], // iv|ct
        [EncryptionType.AesCbc256_HmacSha256_B64] = [_ivBytes, EncryptedPieces.AnyLength, _macBytes], // iv|ct|mac
        [EncryptionType.CoseEncrypt0B64] = [EncryptedPieces.AnyLength], // cose bytes
    };

    public EncryptedStringAttribute()
        : base("{0} is not a valid encrypted string.")
    { }

    public override bool IsValid(object? value)
    {
        try
        {
            if (value is null)
            {
                return true;
            }

            if (value is string stringValue)
            {
                // Fast path
                return IsValidCore(stringValue);
            }

            // This attribute should only be placed on string properties, fail
            return false;
        }
        catch
        {
            return false;
        }
    }

    internal static bool IsValidCore(ReadOnlySpan<char> value)
    {
        if (value.TrySplitBy('.', out var headerChunk, out var rest))
        {
            return EncryptedPieces.IsValidPrefixed(headerChunk, rest, _encryptionTypeToRequiredPiecesMap);
        }

        // We couldn't find a header part, this is the slow path, because we have to do two loops over
        // the data.
        // If it has 3 encryption parts it is the legacy headerless iv|ct|mac format, which shares
        // its piece layout with AesCbc256_HmacSha256_B64, else we assume it is AesCbc256_B64
        var legacyType = rest.Count('|') == 2
            ? EncryptionType.AesCbc256_HmacSha256_B64
            : EncryptionType.AesCbc256_B64;
        return EncryptedPieces.ValidatePieces(rest, _encryptionTypeToRequiredPiecesMap[legacyType]);
    }
}

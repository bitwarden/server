using System.ComponentModel.DataAnnotations;
using Bit.Core.Enums;

#nullable enable

namespace Bit.Core.Utilities;

/// <summary>
/// Validates a key encapsulated to a public key (SDK <c>UnsignedSharedKey</c>): "head.b64rsaCt=[|b64mac=]" for RSA,
/// or an unprefixed base64 tagged COSE_Encrypt for id-MLKEM1024-ECDH-P384-SHA3-256
/// (draft-ietf-lamps-pq-composite-kem-23).
/// </summary>
public class UnsignedSharedKeyAttribute : ValidationAttribute
{
    // Start of a tagged COSE_Encrypt: CBOR tag 96 (RFC 9052 §2), then an array of 4 items (RFC 9052 §5.1).
    private static readonly byte[] _coseEncryptHeader = [0xD8, 0x60, 0x84];
    // Base64 characters encoding the header.
    private const int _coseEncryptHeaderChars = 4;
    // Room for a COSE_Encrypt to id-MLKEM1024-ECDH-P384-SHA3-256, about 2500 characters.
    private const int _maxLength = 10000;

    /// <summary>
    /// The expected decoded byte length of every piece of an unsigned shared key, per encryption type.
    /// </summary>
    internal static readonly Dictionary<EncryptionType, int[]> _encryptionTypeToRequiredPiecesMap = new()
    {
        [EncryptionType.Rsa2048_OaepSha256_B64] = [EncryptedPieces.AnyLength], // rsaCt
        [EncryptionType.Rsa2048_OaepSha1_B64] = [EncryptedPieces.AnyLength], // rsaCt
        [EncryptionType.Rsa2048_OaepSha256_HmacSha256_B64] = [EncryptedPieces.AnyLength, EncryptedPieces.AnyLength], // rsaCt|mac
        [EncryptionType.Rsa2048_OaepSha1_HmacSha256_B64] = [EncryptedPieces.AnyLength, EncryptedPieces.AnyLength], // rsaCt|mac
    };

    public UnsignedSharedKeyAttribute()
        : base("{0} is not a valid unsigned shared key.")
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
        if (value.Length > _maxLength)
        {
            return false;
        }

        if (value.TrySplitBy('.', out var headerChunk, out var rest))
        {
            return EncryptedPieces.IsValidPrefixed(headerChunk, rest, _encryptionTypeToRequiredPiecesMap);
        }

        // An unprefixed COSE encoded struct.
        return rest.IndexOf('|') == -1 && IsCoseEncrypt(rest);
    }

    private static bool IsCoseEncrypt(ReadOnlySpan<char> piece)
    {
        if (piece.Length <= _coseEncryptHeaderChars || !EncryptedPieces.IsValidPiece(piece, EncryptedPieces.AnyLength))
        {
            return false;
        }

        Span<byte> header = stackalloc byte[_coseEncryptHeader.Length];
        if (!Convert.TryFromBase64Chars(piece[.._coseEncryptHeaderChars], header, out var written))
        {
            return false;
        }

        return written == _coseEncryptHeader.Length && header.SequenceEqual(_coseEncryptHeader);
    }
}

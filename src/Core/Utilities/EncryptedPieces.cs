using System.Buffers.Text;
using Bit.Core.Enums;

#nullable enable

namespace Bit.Core.Utilities;

/// <summary>
/// Validates the "type.piece|piece" layout shared by <see cref="EncryptedStringAttribute"/> and
/// <see cref="UnsignedSharedKeyAttribute"/>.
/// </summary>
internal static class EncryptedPieces
{
    internal const int AnyLength = -1; // The piece has no fixed decoded length

    /// <summary>
    /// Validates "header.pieces" against the expected piece lengths of the header's encryption type in
    /// <paramref name="requiredPieces"/>. Types missing from the map are invalid.
    /// </summary>
    internal static bool IsValidPrefixed(ReadOnlySpan<char> headerChunk, ReadOnlySpan<char> rest,
        IReadOnlyDictionary<EncryptionType, int[]> requiredPieces)
    {
        EncryptionType encryptionType;

        // Using byte here because that is the backing type for EncryptionType
        if (byte.TryParse(headerChunk, out var encryptionTypeNumber))
        {
            // This could be a value that doesn't have a backing enum entry; the map lookup filters it out.
            encryptionType = (EncryptionType)encryptionTypeNumber;
        }
        else if (!Enum.TryParse(headerChunk, out encryptionType))
        {
            return false;
        }

        if (!requiredPieces.TryGetValue(encryptionType, out var expectedByteLengths))
        {
            return false;
        }

        return ValidatePieces(rest, expectedByteLengths);
    }

    internal static bool ValidatePieces(ReadOnlySpan<char> encryptionPart, ReadOnlySpan<int> expectedByteLengths)
    {
        var rest = encryptionPart;

        for (var i = 0; i < expectedByteLengths.Length; i++)
        {
            var expectedByteLength = expectedByteLengths[i];

            if (i == expectedByteLengths.Length - 1)
            {
                // Only one more part is needed so don't split and check the chunk
                if (!IsValidPiece(rest, expectedByteLength))
                {
                    return false;
                }

                // Make sure there isn't another split character possibly denoting another chunk
                return rest.IndexOf('|') == -1;
            }

            // More than one part is required so split it out
            if (!rest.TrySplitBy('|', out var chunk, out rest))
            {
                return false;
            }

            if (!IsValidPiece(chunk, expectedByteLength))
            {
                return false;
            }
        }

        // No more parts are required, so check there are no extra parts
        return rest.IndexOf('|') == -1;
    }

    internal static bool IsValidPiece(ReadOnlySpan<char> piece, int expectedByteLength)
    {
        if (piece.IsEmpty || !IsValidBase64Permissive(piece))
        {
            return false;
        }

        return expectedByteLength == AnyLength || DecodedByteLength(piece) == expectedByteLength;
    }

    /// <summary>
    /// The number of bytes a valid base64 piece decodes to. E.g. "AAECAwQFBgcICQoLDA0ODw==" -> 24 / 4 * 3 - 2 = 16.
    /// </summary>
    private static int DecodedByteLength(ReadOnlySpan<char> piece)
    {
        // Base64 maps 6 bits to 1 character. To map back you divide by 4 and multiply by 3
        // (since 8 bits / 1 char of base64 map to 6 bits of input). Base64 can be padded with
        // up to 2 '=' characters per base64 block of 4 bytes. These have to be removed from the calculation.
        //
        // Examples:
        // "AAAA" (00 00 00 in hex) -> 4/4*3-0 = 3
        // "AA==" (00 in hex) -> 4/4*3-2 = 1
        // "AAAA AA==" (00 00 00 00 in hex) -> 8/4*3-2 = 4

        var padCount = 0;
        if (piece[^1] == '=')
        {
            padCount++;
            if (piece[^2] == '=')
            {
                padCount++;
            }
        }

        return piece.Length / 4 * 3 - padCount;
    }

    private const string _base64Chars =
        "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";

    private static int Base64CharValue(char c) => c switch
    {
        >= 'A' and <= 'Z' => c - 'A',
        >= 'a' and <= 'z' => c - 'a' + 26,
        >= '0' and <= '9' => c - '0' + 52,
        '+' => 62,
        '/' => 63,
        _ => -1,
    };

    /// <summary>
    /// Validates base64 permissively by accepting non-zero padding bits.
    /// </summary>
    private static bool IsValidBase64Permissive(ReadOnlySpan<char> value)
    {
        // Obviously not base64
        if (value.IsEmpty || value.Length % 4 != 0)
            return false;

        // If there isn't any padding, there's nothing to be permissive about.
        var padCount = 0;
        if (value[^1] == '=') { padCount++; if (value[^2] == '=') padCount++; }
        if (padCount == 0)
            return Base64.IsValid(value);

        // Get the last non-padding char. Ensure it's in the base64 alphabet.
        var lastDataIdx = value.Length - padCount - 1;
        var charVal = Base64CharValue(value[lastDataIdx]);
        if (charVal < 0)
            return false;

        // Compute the correct char. If the original char is already valid,
        // test the full string.
        var dataBitMask = padCount == 2 ? 0b110000 : 0b111100;
        var newCharVal = charVal & dataBitMask;
        if (newCharVal == charVal)
            return Base64.IsValid(value);

        // Validate all but the last block, to minimize allocation in the next
        // section.
        if (value.Length > 4 && !Base64.IsValid(value[..^4]))
            return false;

        // Apply the correct char and validate the last block 
        Span<char> canonical = stackalloc char[4];
        value[^4..].CopyTo(canonical);
        canonical[4 - padCount - 1] = _base64Chars[newCharVal];
        return Base64.IsValid(canonical);
    }
}

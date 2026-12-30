using Bit.Core.Utilities;
using Xunit;

namespace Bit.Core.Test.Utilities;

public class UnsignedSharedKeyAttributeTests
{
    // Unprefixed COSE_Encrypt UnsignedSharedKey to an id-MLKEM1024-ECDH-P384-SHA3-256
    // (draft-ietf-lamps-pq-composite-kem-23) auth request key, as sent by an admin approving that request.
    internal const string CoseUnsignedSharedKey = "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";

    [Theory]
    [InlineData(null)]
    [InlineData("3.QmFzZTY0UGFydA==")] // Valid Rsa2048_OaepSha256_B64 as a number
    [InlineData("4.QmFzZTY0UGFydA==")] // Valid Rsa2048_OaepSha1_B64 as a number
    [InlineData("5.QmFzZTY0UGFydA==|QmFzZTY0UGFydA==")] // Valid Rsa2048_OaepSha256_HmacSha256_B64 as a number
    [InlineData("6.QmFzZTY0UGFydA==|QmFzZTY0UGFydA==")] // Valid Rsa2048_OaepSha1_HmacSha256_B64 as a number
    [InlineData(CoseUnsignedSharedKey)]
    public void IsValid_ReturnsTrue_WhenValid(string? input)
    {
        var sut = new UnsignedSharedKeyAttribute();

        var actual = sut.IsValid(input);

        Assert.True(actual);
    }

    [Theory]
    [InlineData("Test")] // Plain text, also valid base64
    [InlineData("")] // Empty string
    [InlineData(".")] // Split Character but two empty parts
    [InlineData("254.QmFzZTY0UGFydA==")] // Bad Encryption type number
    [InlineData("3.QmFzZTY0UGFydA==|QmFzZTY0UGFydA==")] // Invalid Rsa2048_OaepSha256_B64 as a number
    [InlineData("4.QmFzZTY0UGFydA==|QmFzZTY0UGFydA==")] // Invalid Rsa2048_OaepSha1_B64 as a number
    [InlineData("5.QmFzZTY0UGFydA==|QmFzZTY0UGFydA==|QmFzZTY0UGFydA==")] // Invalid Rsa2048_OaepSha256_HmacSha256_B64 as a number
    [InlineData("6.QmFzZTY0UGFydA==|QmFzZTY0UGFydA==|QmFzZTY0UGFydA==")] // Invalid Rsa2048_OaepSha1_HmacSha256_B64 as a number
    [InlineData("2.AAECAwQFBgcICQoLDA0ODw==|QmFzZTY0UGFydA==|AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=")] // AesCbc256_HmacSha256_B64 is symmetric
    [InlineData("7.QmFzZTY0UGFydA==")] // CoseEncrypt0B64 is symmetric
    [InlineData("AAECAwQFBgcICQoLDA0ODw==|Y3Q=")] // Legacy headerless iv|ct is symmetric
    [InlineData("2GCE")] // COSE_Encrypt header without content
    [InlineData("2GCEAAEC!!==")] // COSE_Encrypt header followed by invalid base64
    [InlineData("2GBEAAECAw==")] // CBOR tag 96 without an array of 4
    [InlineData("2GCEAAEC|Y3Q=")] // COSE_Encrypt header with a piece separator
    public void IsValid_ReturnsFalse_WhenInvalid(string input)
    {
        var sut = new UnsignedSharedKeyAttribute();

        var actual = sut.IsValid(input);

        Assert.False(actual);
    }

    private const int _maxLength = 10000;

    [Fact]
    public void IsValid_ReturnsTrue_AtMaxLength()
    {
        var sut = new UnsignedSharedKeyAttribute();

        // COSE_Encrypt header followed by base64 padding, e.g. "2GCEAAAA…".
        var input = "2GCE" + new string('A', _maxLength - 4);

        Assert.True(sut.IsValid(input));
    }

    [Theory]
    [InlineData("2GCE")] // COSE_Encrypt
    [InlineData("4.")] // Rsa2048_OaepSha1_B64
    public void IsValid_ReturnsFalse_OverMaxLength(string prefix)
    {
        var sut = new UnsignedSharedKeyAttribute();

        // Valid base64 one block past the limit.
        var padding = _maxLength - prefix.Length + 4 - (_maxLength - prefix.Length) % 4;
        var input = prefix + new string('A', padding);

        Assert.True(input.Length > _maxLength);
        Assert.False(sut.IsValid(input));
    }
}

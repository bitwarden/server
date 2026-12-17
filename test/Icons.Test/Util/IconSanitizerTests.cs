using System.Buffers.Binary;
using System.IO.Hashing;
using System.Text;
using Bit.Icons.Util;
using SkiaSharp;
using Xunit;

namespace Bit.Icons.Test.Util;

public class IconSanitizerTests
{
    private static readonly byte[] _pngSignature = [137, 80, 78, 71, 13, 10, 26, 10];
    private static readonly byte[] _marker = Encoding.ASCII.GetBytes("BW-ICON-RELAY-MARKER");

    [Theory]
    [InlineData(null)]
    [InlineData(new byte[0])]
    public void Sanitize_NullOrEmpty_ReturnsNull(byte[]? bytes)
    {
        Assert.Null(IconSanitizer.Sanitize(bytes));
    }

    [Fact]
    public void Sanitize_NonImageBytes_ReturnsNull()
    {
        var bytes = _marker.Concat(Enumerable.Range(0, 256).Select(i => (byte)i)).ToArray();

        Assert.Null(IconSanitizer.Sanitize(bytes));
    }

    [Fact]
    public void Sanitize_ArbitraryRiffContainer_ReturnsNull()
    {
        var bytes = Encoding.ASCII.GetBytes("RIFF\x10\0\0\0AVI ").Concat(_marker).ToArray();

        Assert.Null(IconSanitizer.Sanitize(bytes));
    }

    [Fact]
    public void Sanitize_PngWithTextChunk_RemovesMetadata()
    {
        var png = InsertPngChunkAfterIhdr(
            Encode(SolidBitmap(16, 16, SKColors.Red), SKEncodedImageFormat.Png),
            "tEXt",
            Encoding.ASCII.GetBytes("Comment\0").Concat(_marker).ToArray());

        var result = IconSanitizer.Sanitize(png);

        AssertCleanPng(result, 16, 16);
        AssertPixel(result!, SKColors.Red);
    }

    [Fact]
    public void Sanitize_PngWithTrailingData_DropsTrailer()
    {
        var png = Encode(SolidBitmap(16, 16, SKColors.Red), SKEncodedImageFormat.Png).Concat(_marker).ToArray();

        var result = IconSanitizer.Sanitize(png);

        AssertCleanPng(result, 16, 16);
    }

    [Fact]
    public void Sanitize_PngWithGarbageIdat_ReturnsNull()
    {
        var garbage = Enumerable.Repeat(_marker, 20).SelectMany(b => b).ToArray();
        var png = BuildPng(
            ("IHDR", BuildIhdr(16, 16)),
            ("IDAT", garbage),
            ("IEND", []));

        Assert.Null(IconSanitizer.Sanitize(png));
    }

    [Fact]
    public void Sanitize_JpegWithCommentSegment_ReturnsPngWithoutComment()
    {
        var jpeg = Encode(SolidBitmap(16, 16, SKColors.Blue), SKEncodedImageFormat.Jpeg);
        var comment = new byte[4 + _marker.Length];
        comment[0] = 0xFF;
        comment[1] = 0xFE;
        BinaryPrimitives.WriteUInt16BigEndian(comment.AsSpan(2), (ushort)(_marker.Length + 2));
        _marker.CopyTo(comment, 4);
        var withComment = jpeg[..2].Concat(comment).Concat(jpeg[2..]).Concat(_marker).ToArray();

        var result = IconSanitizer.Sanitize(withComment);

        AssertCleanPng(result, 16, 16);
    }

    [Fact]
    public void Sanitize_IcoWithTamperedDirectory_ReturnsPngWithoutDirectoryOrFrameMetadata()
    {
        var frame = InsertPngChunkAfterIhdr(
            Encode(SolidBitmap(32, 32, SKColors.Green), SKEncodedImageFormat.Png),
            "tEXt",
            Encoding.ASCII.GetBytes("Comment\0").Concat(_marker).ToArray());
        var ico = BuildIco(frame, reserved: 0x7F, planes: 0x4242, bitCount: 0x4343);

        var result = IconSanitizer.Sanitize(ico);

        AssertCleanPng(result, 32, 32);
        AssertPixel(result!, SKColors.Green);
    }

    [Fact]
    public void Sanitize_Gif_ReturnsNull()
    {
        var gif = Convert.FromHexString(
            "47494638396101000100800000000000FFFFFF21F90401000000002C00000000010001000002024401003B");

        Assert.Null(IconSanitizer.Sanitize(gif));
    }

    [Fact]
    public void Sanitize_LargeSquareImage_DownscalesToMaxOutputDimension()
    {
        var png = Encode(SolidBitmap(512, 512, SKColors.Red), SKEncodedImageFormat.Png);

        var result = IconSanitizer.Sanitize(png);

        AssertCleanPng(result, IconSanitizer.MaxOutputDimension, IconSanitizer.MaxOutputDimension);
    }

    [Fact]
    public void Sanitize_LargeNonSquareImage_PreservesAspectRatio()
    {
        var png = Encode(SolidBitmap(200, 100, SKColors.Red), SKEncodedImageFormat.Png);

        var result = IconSanitizer.Sanitize(png);

        AssertCleanPng(result, IconSanitizer.MaxOutputDimension, IconSanitizer.MaxOutputDimension / 2);
    }

    [Theory]
    [InlineData(IconSanitizer.MaxSourceDimension + 1, 1)]
    [InlineData(1, IconSanitizer.MaxSourceDimension + 1)]
    public void Sanitize_SourceLargerThanMaxSourceDimension_ReturnsNull(int width, int height)
    {
        // A valid, fully decodable image, so only the dimension check can reject it.
        var png = Encode(SolidBitmap(width, height, SKColors.Red), SKEncodedImageFormat.Png);

        Assert.Null(IconSanitizer.Sanitize(png));
    }

    [Theory]
    [InlineData(IconSanitizer.MaxSourceDimension, 1)]
    [InlineData(1, IconSanitizer.MaxSourceDimension)]
    public void Sanitize_SourceAtMaxSourceDimension_ReturnsPng(int width, int height)
    {
        var png = Encode(SolidBitmap(width, height, SKColors.Red), SKEncodedImageFormat.Png);

        var result = IconSanitizer.Sanitize(png);

        Assert.NotNull(result);
    }

    internal static SKBitmap SolidBitmap(int width, int height, SKColor color)
    {
        var bitmap = new SKBitmap(width, height);
        bitmap.Erase(color);
        return bitmap;
    }

    internal static byte[] Encode(SKBitmap bitmap, SKEncodedImageFormat format)
    {
        using (bitmap)
        using (var data = bitmap.Encode(format, 100))
        {
            return data.ToArray();
        }
    }

    private static void AssertCleanPng(byte[]? png, int expectedWidth, int expectedHeight)
    {
        Assert.NotNull(png);
        Assert.Equal(_pngSignature, png[.._pngSignature.Length]);
        Assert.Equal(-1, png.AsSpan().IndexOf(_marker));
        // sBIT is emitted by the encoder from the output pixel format and carries no upstream data.
        Assert.Equal(new[] { "IHDR", "sBIT", "IDAT", "IEND" }, ReadChunkTypes(png).Distinct());

        using var codec = SKCodec.Create(SKData.CreateCopy(png));
        Assert.Equal(expectedWidth, codec.Info.Width);
        Assert.Equal(expectedHeight, codec.Info.Height);
    }

    private static void AssertPixel(byte[] png, SKColor expected)
    {
        using var bitmap = SKBitmap.Decode(png);
        Assert.Equal(expected, bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2));
    }

    private static List<string> ReadChunkTypes(byte[] png)
    {
        var types = new List<string>();
        var offset = _pngSignature.Length;
        while (offset + 12 <= png.Length)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(offset, 4));
            types.Add(Encoding.ASCII.GetString(png, offset + 4, 4));
            offset += 12 + length;
        }
        return types;
    }

    private static byte[] BuildIhdr(int width, int height)
    {
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0), width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 6; // RGBA
        return ihdr;
    }

    private static byte[] BuildPng(params (string Type, byte[] Data)[] chunks)
    {
        using var stream = new MemoryStream();
        stream.Write(_pngSignature);
        foreach (var (type, data) in chunks)
        {
            stream.Write(BuildPngChunk(type, data));
        }
        return stream.ToArray();
    }

    private static byte[] BuildPngChunk(string type, byte[] data)
    {
        var typeBytes = Encoding.ASCII.GetBytes(type);
        var chunk = new byte[12 + data.Length];
        BinaryPrimitives.WriteInt32BigEndian(chunk.AsSpan(0), data.Length);
        typeBytes.CopyTo(chunk, 4);
        data.CopyTo(chunk, 8);
        var crc = Crc32.HashToUInt32(typeBytes.Concat(data).ToArray());
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(8 + data.Length), crc);
        return chunk;
    }

    private static byte[] InsertPngChunkAfterIhdr(byte[] png, string type, byte[] data)
    {
        const int afterIhdr = 8 + 12 + 13;
        return png[..afterIhdr].Concat(BuildPngChunk(type, data)).Concat(png[afterIhdr..]).ToArray();
    }

    private static byte[] BuildIco(byte[] frame, byte reserved, ushort planes, ushort bitCount)
    {
        const int dirHeaderSize = 6;
        const int entrySize = 16;

        var ico = new byte[dirHeaderSize + entrySize + frame.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(ico.AsSpan(2), 1); // type = icon
        BinaryPrimitives.WriteUInt16LittleEndian(ico.AsSpan(4), 1); // count

        var entry = ico.AsSpan(dirHeaderSize, entrySize);
        entry[3] = reserved;
        BinaryPrimitives.WriteUInt16LittleEndian(entry[4..], planes);
        BinaryPrimitives.WriteUInt16LittleEndian(entry[6..], bitCount);
        BinaryPrimitives.WriteInt32LittleEndian(entry[8..], frame.Length);
        BinaryPrimitives.WriteInt32LittleEndian(entry[12..], dirHeaderSize + entrySize);

        frame.CopyTo(ico, dirHeaderSize + entrySize);
        return ico;
    }
}

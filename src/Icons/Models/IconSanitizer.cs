#nullable enable

using SkiaSharp;

namespace Bit.Icons.Models;

/// <summary>
/// Turns an untrusted upstream icon into a freshly encoded PNG.
/// </summary>
/// <remarks>
/// The upstream bytes are decoded to pixels and a new PNG is written from those pixels alone, so no
/// metadata, extra chunks, trailing data, container fields or upstream Content-Type survive. This keeps
/// the Icons service from relaying arbitrary third-party bytes from a Bitwarden origin.
/// </remarks>
public static class IconSanitizer
{
    public const string MediaType = "image/png";

    /// <summary>
    /// Largest width or height of the served icon. Larger icons are downscaled, preserving aspect ratio.
    /// Keeping this small also bounds how much data can be carried in the pixels themselves.
    /// </summary>
    internal const int MaxOutputDimension = 64;

    /// <summary>
    /// Largest width or height accepted from upstream. Checked against the image header before any
    /// pixel buffer is allocated to guard against decompression bombs.
    /// </summary>
    internal const int MaxSourceDimension = 2048;

    private static readonly HashSet<SKEncodedImageFormat> _allowedFormats =
    [
        SKEncodedImageFormat.Png,
        SKEncodedImageFormat.Jpeg,
        SKEncodedImageFormat.Ico,
        SKEncodedImageFormat.Bmp,
        SKEncodedImageFormat.Webp,
    ];

    /// <summary>
    /// Decodes <paramref name="bytes"/> and re-encodes it as a PNG of at most
    /// <see cref="MaxOutputDimension"/> pixels per side.
    /// </summary>
    /// <returns>The re-encoded PNG, or <c>null</c> if the bytes are not an acceptable image.</returns>
    public static byte[]? Sanitize(byte[]? bytes)
    {
        if (bytes == null || bytes.Length == 0)
        {
            return null;
        }

        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        if (codec == null || !_allowedFormats.Contains(codec.EncodedFormat))
        {
            return null;
        }

        var sourceWidth = codec.Info.Width;
        var sourceHeight = codec.Info.Height;
        if (sourceWidth <= 0 || sourceHeight <= 0 ||
            sourceWidth > MaxSourceDimension || sourceHeight > MaxSourceDimension)
        {
            return null;
        }

        // Decode into a fixed sRGB pixel layout so the upstream color profile is applied here
        // and never carried into the output.
        var decodeInfo = new SKImageInfo(sourceWidth, sourceHeight, SKColorType.Rgba8888, SKAlphaType.Premul,
            SKColorSpace.CreateSrgb());
        using var decoded = new SKBitmap(decodeInfo);
        if (codec.GetPixels(decodeInfo, decoded.GetPixels()) != SKCodecResult.Success)
        {
            return null;
        }

        var (width, height) = GetOutputSize(sourceWidth, sourceHeight);
        using var scaled = width == sourceWidth && height == sourceHeight
            ? null
            : new SKBitmap(decodeInfo.WithSize(width, height));
        if (scaled != null &&
            !decoded.ScalePixels(scaled, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear)))
        {
            return null;
        }

        var output = scaled ?? decoded;

        // Encode without a color space so the encoder does not emit an iCCP/sRGB chunk.
        using var pixmap = new SKPixmap(output.Info.WithColorSpace(null), output.GetPixels(), output.RowBytes);
        using var encoded = pixmap.Encode(new SKPngEncoderOptions());
        return encoded?.ToArray();
    }

    private static (int Width, int Height) GetOutputSize(int width, int height)
    {
        var largest = Math.Max(width, height);
        if (largest <= MaxOutputDimension)
        {
            return (width, height);
        }

        var scale = (double)MaxOutputDimension / largest;
        return (
            Math.Max(1, (int)Math.Round(width * scale)),
            Math.Max(1, (int)Math.Round(height * scale)));
    }
}

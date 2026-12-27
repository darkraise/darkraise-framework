using System.Runtime.InteropServices;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Documents.Epub;

/// <summary>Makes pictures of formats that readers of EPUB need not know into JPEG or PNG ones.</summary>
internal static class EpubPictures
{
    private const int JpegQuality = 90;

    private static readonly DecodeLimits s_limits = new() { MaxPixels = 1 << 26 };
    private static readonly CodecRegistry s_codecs = CodecRegistry.CreateDefault();
    private static readonly ColorConversionOptions s_toRgba = new() { TargetFormat = PixelFormat.Rgba8 };

    /// <summary>Converts a picture; of an animation or a file with pages, the first picture.</summary>
    /// <returns>The new file; null when the picture cannot be read or has too many pixels.</returns>
    internal static byte[]? Convert(byte[] bytes, CancellationToken cancellationToken)
    {
        try
        {
            using IByteSource source = ByteSource.FromMemory(bytes);
            using var output = new MemoryStream();
            string format = s_codecs.Identify(source, s_limits, cancellationToken: cancellationToken).FormatId;
            // Many of these are JPEG files that were only packed anew.
            if (format == JpegXlCodec.FormatId && TryUnpack(source, output, cancellationToken))
                return output.ToArray();
            using PixelBuffer picture = Turn(
                s_codecs.DecodeToProfile(
                    source,
                    ColorProfile.SRgb,
                    new DecodeRequest { Limits = s_limits },
                    s_toRgba,
                    cancellationToken: cancellationToken
                )
            );
            output.SetLength(0);
            // Photographs come in these formats, and drawings in the others.
            bool isPhotograph = format is "avif" or "heic" or "jxl" or "jpeg2000" && IsOpaque(picture);
            s_codecs.Encode(
                isPhotograph ? "jpeg" : "png",
                [new EncodeFrame(picture)],
                output,
                isPhotograph ? new JpegEncoderOptions { Quality = JpegQuality } : new EncoderOptions(),
                cancellationToken
            );
            return output.ToArray();
        }
        catch (FileFormatException)
        {
            return null;
        }
    }

    // A JPEG that does not come back as it was still has a picture.
    private static bool TryUnpack(IByteSource source, Stream output, CancellationToken cancellationToken)
    {
        try
        {
            return new JpegXlCodec().TryReconstructJpeg(source, output, s_limits, cancellationToken);
        }
        catch (FileFormatException)
        {
            return false;
        }
    }

    private static bool IsOpaque(PixelBuffer picture)
    {
        for (int y = 0; y < picture.Height; y++)
        {
            foreach (uint pixel in MemoryMarshal.Cast<byte, uint>(picture.GetRow(0, y)[..(picture.Width * 4)]))
            {
                if (pixel >> 24 != 0xFF)
                    return false;
            }
        }

        return true;
    }

    // As the picture is shown: not every reader follows what the file says about it.
    private static PixelBuffer Turn(PixelBuffer picture)
    {
        int orientation = picture.Orientation;
        if (orientation is <= 1 or > 8)
            return picture;
        using (picture)
        {
            bool isOnSide = orientation >= 5;
            PixelBuffer turned = PixelBuffer.Allocate(
                isOnSide ? picture.Height : picture.Width,
                isOnSide ? picture.Width : picture.Height,
                picture.Format
            );
            var sink = new OrientingSink(turned, orientation);
            var size = new SizeI(picture.Width, picture.Height);
            sink.Begin(new ImageHeader(size, picture.Format, orientation, null, new RectI(0, 0, size.Width, size.Height)));
            sink.WriteRows(0, 0, size.Height, picture.GetPlane(0).Span, picture.GetStride(0));
            return turned;
        }
    }
}

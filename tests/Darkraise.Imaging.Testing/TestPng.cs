using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing;

/// <summary>PNG through <see cref="PngCodec"/> for tests: packed straight BGRA in, and decoded rows as Bgra8, or Bgra16 for a 16-bit file.</summary>
public static class TestPng
{
    private static readonly PngCodec Codec = new();

    public static byte[] Encode(ReadOnlySpan<byte> pixels, SizeI size, TileFormat format)
    {
        PixelFormat pixelFormat =
            format == TileFormat.Bgra8 ? PixelFormat.Bgra8
            : format == TileFormat.Bgra16 ? PixelFormat.Bgra16
            : throw new ArgumentException($"PNG encodes Bgra8 or Bgra16, not {format}.", nameof(format));
        int stride = size.Width * format.BytesPerPixel;
        using var buffer = Pixels.PixelBuffer.Wrap(
            pixels[..(stride * size.Height)].ToArray(),
            size.Width,
            size.Height,
            pixelFormat,
            stride
        );
        using var output = new MemoryStream();
        Codec.Encode(
            [new EncodeFrame(buffer)],
            output,
            new PngEncoderOptions { ColorType = PngColorType.Rgba, BitDepth = pixelFormat == PixelFormat.Bgra16 ? 16 : 8 },
            CancellationToken.None
        );
        return output.ToArray();
    }

    /// <summary>Converts a codec's rows to the depth the engine opens them at: Bgra16 for 16-bit samples, Bgra8 otherwise.</summary>
    public static IPixelSink ToBgra(IPixelSink sink) =>
        new ConvertingSink(sink, f => f.SampleType == SampleType.UInt16 ? PixelFormat.Bgra16 : PixelFormat.Bgra8);

    public static ImageInfo Decode(ReadOnlyMemory<byte> file, MemoryPixelSink sink, CancellationToken cancellationToken)
    {
        using var source = ByteSource.FromMemory(file);
        return Codec.Decode(source, new DecodeRequest(), ToBgra(sink), cancellationToken);
    }
}

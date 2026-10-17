using System.Buffers.Binary;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Png;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats;

/// <summary>A decoded picture as straight 8-bit RGBA, rows top-down with no padding.</summary>
public sealed record Rgba8Image(int Width, int Height, byte[] Rgba);

/// <summary>
/// The engine's managed PNG decoder for a host that needs pixels rather than a document: every colour type, bit depth
/// and Adam7 decode exactly as a document open decodes them. 16-bit samples reduce by
/// <see cref="DepthMath.Reduce16To8"/> after a 16-bit tRNS key has been compared at full depth, and an embedded ICC
/// profile is left unapplied.
/// </summary>
public static class PngImage
{
    /// <exception cref="MalformedFileException">The file is not a PNG, its data is damaged, or it declares a size past
    /// <see cref="DocumentLimits"/>.</exception>
    public static Rgba8Image DecodeRgba8(ReadOnlyMemory<byte> file, CancellationToken cancellationToken = default)
    {
        var sink = new Rgba8Sink();
        PngDecoder.Decode(file, sink, cancellationToken);
        return new Rgba8Image(sink.Width, sink.Height, sink.Rgba);
    }

    // Converts each row as it arrives, so no full-size BGRA copy is held beside the result.
    private sealed class Rgba8Sink : IRasterSink
    {
        private bool _wide;

        public int Width { get; private set; }
        public int Height { get; private set; }
        public byte[] Rgba { get; private set; } = [];

        public void Begin(SizeI size, TileFormat format, int exifOrientation = 1)
        {
            DocumentLimits.CheckDimensions(size.Width, size.Height);
            if (format != TileFormat.Bgra8 && format != TileFormat.Bgra16)
                throw new ArgumentException($"A decoder must write Bgra8 or Bgra16, not {format}.", nameof(format));
            Width = size.Width;
            Height = size.Height;
            _wide = format == TileFormat.Bgra16;
            Rgba = GC.AllocateUninitializedArray<byte>(checked(size.Width * size.Height * 4));
        }

        public void WriteRows(int y, int rowCount, ReadOnlySpan<byte> pixels, int stride)
        {
            for (int r = 0; r < rowCount; r++)
            {
                var source = pixels.Slice(r * stride);
                var target = Rgba.AsSpan((y + r) * Width * 4, Width * 4);
                for (int x = 0; x < Width; x++)
                {
                    if (_wide)
                    {
                        var p = source.Slice(x * 8, 8);
                        target[x * 4] = DepthMath.Reduce16To8(BinaryPrimitives.ReadUInt16LittleEndian(p[4..]));
                        target[(x * 4) + 1] = DepthMath.Reduce16To8(BinaryPrimitives.ReadUInt16LittleEndian(p[2..]));
                        target[(x * 4) + 2] = DepthMath.Reduce16To8(BinaryPrimitives.ReadUInt16LittleEndian(p));
                        target[(x * 4) + 3] = DepthMath.Reduce16To8(BinaryPrimitives.ReadUInt16LittleEndian(p[6..]));
                    }
                    else
                    {
                        target[x * 4] = source[(x * 4) + 2];
                        target[(x * 4) + 1] = source[(x * 4) + 1];
                        target[(x * 4) + 2] = source[x * 4];
                        target[(x * 4) + 3] = source[(x * 4) + 3];
                    }
                }
            }
        }
    }
}

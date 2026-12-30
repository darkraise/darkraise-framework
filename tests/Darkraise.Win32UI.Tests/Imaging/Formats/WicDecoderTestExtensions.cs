using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Ingest;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Tiles;
using Darkraise.Win32UI.Imaging;

namespace Darkraise.Imaging.Tests.Formats;

// The decoder writes a deep source as Rgba16, which the sinks here do not take: DecodeToSink hands them Bgra16. Some
// tests want the engine's tile surface, the frame count and the live
// delta the caller owns, so they run frame 0 through the tile sink the engine ingests with. This used to be an
// overload on WicDecoder itself, kept out of the library because nothing but tests needs the engine's internal
// TileStore there.
internal static class WicDecoderTestExtensions
{
    // Frame 0 under the default limits; returns the container's frame count.
    internal static int DecodeToSink(
        this WicDecoder decoder,
        ReadOnlySpan<byte> bytes,
        IPixelSink sink,
        CancellationToken ct,
        out byte[]? iccProfile
    )
    {
        WicImage image = decoder.Decode(bytes, DecodeLimits.Default, null, new Bgra16Sink(sink), ct);
        iccProfile = image.IccProfile;
        return image.FrameCount;
    }

    internal static DecodedImage Decode(
        this WicDecoder decoder,
        ReadOnlySpan<byte> bytes,
        TileStore store,
        out int frameCount,
        out TileDeltaSet delta
    )
    {
        using var sink = new TileRasterSink(store);
        frameCount = decoder.DecodeToSink(bytes, sink, CancellationToken.None, out byte[]? icc);
        var image = sink.Complete(out delta);
        return image with { IccProfile = icc };
    }

    private sealed class Bgra16Sink(IPixelSink inner) : IPixelSink
    {
        private bool _deep;

        public void Begin(ImageHeader header)
        {
            _deep = header.Format == PixelFormat.Rgba16;
            inner.Begin(_deep ? header with { Format = PixelFormat.Bgra16 } : header);
        }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
        {
            if (!_deep)
            {
                inner.WriteRows(plane, y, rowCount, rows, stride);
                return;
            }
            byte[] swapped = rows.ToArray();
            WicMetadata.SwapRedBlue16(swapped);
            inner.WriteRows(plane, y, rowCount, swapped, stride);
        }
    }
}

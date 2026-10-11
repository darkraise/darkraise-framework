using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Ingest;
using Darkraise.Imaging.Tiles;
using Darkraise.Win32UI.Imaging;

namespace Darkraise.Imaging.Tests.Formats;

// The decoder writes rows into a sink; these tests want the engine's tile surface, the frame count and the live
// delta the caller owns, so they run frame 0 through the tile sink the engine ingests with. This used to be an
// overload on WicDecoder itself, kept out of the library because nothing but tests needs the engine's internal
// TileStore there.
internal static class WicDecoderTestExtensions
{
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
}

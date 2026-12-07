using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing;

/// <summary>A chunk of a listed WebP file: its fourcc, header offset and declared payload size.</summary>
public sealed record WebPListedChunk(string FourCc, long Offset, int Size);

/// <summary>
/// A frame of a listed WebP file: its rectangle, timing and disposal, its bitstream kind, and for a lossless frame the
/// level-0 transforms (a bit set: 1 predictor, 2 cross-colour, 4 subtract-green, 8 colour indexing), colour-cache bits
/// and declared Huffman groups (all 0 for a lossy frame).
/// </summary>
public sealed record WebPListedFrame(
    int X,
    int Y,
    int Width,
    int Height,
    int DurationMs,
    bool Blend,
    bool DisposeToBackground,
    bool Lossless,
    bool HasAlph,
    int Vp8LTransforms,
    int ColorCacheBits,
    int HuffmanGroups
);

/// <summary>
/// The structure of a WebP file: canvas, VP8X flags (0 without VP8X), loop count (null without ANIM), chunks and
/// frames.
/// </summary>
public sealed record WebPListing(
    int CanvasWidth,
    int CanvasHeight,
    uint VP8XFlags,
    int? LoopCount,
    IReadOnlyList<WebPListedChunk> Chunks,
    IReadOnlyList<WebPListedFrame> Frames
);

/// <summary>Lists a WebP file's structure, as the codec's chunk walk and VP8L decoder read it, for encoder tests.</summary>
public static class WebPTestReader
{
    /// <summary>Lists <paramref name="file"/>; each lossless frame is decoded to read its VP8L structure.</summary>
    public static WebPListing List(ReadOnlySpan<byte> file)
    {
        byte[] bytes = file.ToArray();
        WebPFile walked = WebPChunkWalker.Walk(ByteSource.FromMemory(bytes), DecodeLimits.Default, CancellationToken.None);
        var chunks = walked
            .Chunks.Select(chunk => new WebPListedChunk(chunk.FourCc, chunk.Offset, checked((int)chunk.Size)))
            .ToList();
        WebPChunkListing? vp8x = walked.Chunks.Where(chunk => chunk.FourCc == "VP8X").Cast<WebPChunkListing?>().FirstOrDefault();
        uint flags = vp8x is { } header ? BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan((int)header.Offset + 8, 4)) : 0;
        int? loopCount = walked.Chunks.Any(chunk => chunk.FourCc == "ANIM") ? walked.LoopCount : null;
        var frames = walked.Frames.Select(frame => Frame(bytes, frame)).ToList();
        return new WebPListing(walked.CanvasWidth, walked.CanvasHeight, flags, loopCount, chunks, frames);
    }

    private static WebPListedFrame Frame(byte[] bytes, WebPFrameRecord frame)
    {
        int transforms = 0,
            cacheBits = 0,
            groups = 0;
        if (frame.Lossless)
        {
            Vp8LDecoder.StructureHook = (t, c, g) => (transforms, cacheBits, groups) = (t, c, g);
            try
            {
                long charged = 0;
                Vp8LDecoder.Decode(
                    bytes.AsSpan((int)frame.ImageOffset, frame.ImageSize),
                    frame.Width,
                    frame.Height,
                    new uint[(long)frame.Width * frame.Height],
                    Vp8LDecodeMode.Image,
                    cutOff: false,
                    DecodeLimits.Default,
                    ref charged,
                    CancellationToken.None,
                    out _
                );
            }
            finally
            {
                Vp8LDecoder.StructureHook = null;
            }
        }

        return new WebPListedFrame(
            frame.X,
            frame.Y,
            frame.Width,
            frame.Height,
            frame.DurationMs,
            frame.Blend,
            frame.DisposeToBackground,
            frame.Lossless,
            frame.AlphaOffset >= 0,
            transforms,
            cacheBits,
            groups
        );
    }
}

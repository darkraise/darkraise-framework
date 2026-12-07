namespace Darkraise.Imaging.Codecs.WebP;

// What the chunk walk reads from a WebP file: the one source of frame count, animation and structural warnings.
internal sealed class WebPFile
{
    public required int CanvasWidth { get; init; }

    public required int CanvasHeight { get; init; }

    // The VP8X animation flag: a file without it is a still whatever chunks it holds.
    public required bool IsAnimation { get; init; }

    public required int LoopCount { get; init; }

    public required IReadOnlyList<WebPFrameRecord> Frames { get; init; }

    public byte[]? Icc { get; init; }

    // Without an "Exif\0\0" prefix.
    public byte[]? Exif { get; init; }

    public byte[]? Xmp { get; init; }

    public int Orientation { get; init; } = 1;

    public required IReadOnlyList<DecodeWarning> Warnings { get; init; }

    public required IReadOnlyList<WebPChunkListing> Chunks { get; init; }
}

// A frame's rectangle and timing, and where its bitstreams are. AnmfOffset is the ANMF chunk's header offset (-1 for a
// still); AlphaOffset and ImageOffset are payload offsets, and their sizes the payload bytes the input holds (fewer
// than declared when CutOff). Width and Height are the bitstream's, which win over an ANMF's own (Ruling 17 (o)).
internal sealed record WebPFrameRecord(
    long AnmfOffset,
    int X,
    int Y,
    int Width,
    int Height,
    int DurationMs,
    bool Blend,
    bool DisposeToBackground,
    long AlphaOffset,
    int AlphaSize,
    long ImageOffset,
    int ImageSize,
    bool Lossless,
    bool CutOff
);

// One chunk the walk met: its header offset and declared payload size. Sub-chunks of an ANMF follow it.
internal readonly record struct WebPChunkListing(string FourCc, long Offset, long Size);

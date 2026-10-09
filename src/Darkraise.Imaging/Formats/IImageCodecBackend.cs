using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats;

/// <summary>
/// The operating system's codecs for the formats the engine does not decode itself (JPEG, TIFF, GIF), set on
/// <see cref="EngineOptions.SystemCodecs"/>. Every member must be safe to call from any thread.
/// </summary>
public interface IImageCodecBackend
{
    IReadOnlySet<FileFormat> DecodeFormats { get; }

    IReadOnlySet<FileFormat> EncodeFormats { get; }

    /// <summary>Decodes frame 0 into <paramref name="sink"/> in source row order, passing the file's EXIF
    /// orientation to <see cref="IRasterSink.Begin"/>. Corrupt input throws <see cref="MalformedFileException"/>.</summary>
    SystemDecodeResult Decode(ReadOnlySpan<byte> file, FileFormat format, IRasterSink sink, CancellationToken ct);

    byte[] EncodeJpeg(ReadOnlySpan<byte> pixels, SizeI size, int quality, ChromaSubsampling subsampling, MetadataCarry metadata);

    byte[] EncodeTiff(
        ReadOnlySpan<byte> pixels,
        SizeI size,
        TileFormat format,
        TiffCompression compression,
        MetadataCarry metadata
    );

    bool IsHeifDecoderInstalled();
}

/// <summary>What a backend decode yields besides pixels. <see cref="MetadataCarrier"/> is opaque and only
/// meaningful to the backend that produced it.</summary>
public readonly record struct SystemDecodeResult(
    int FrameCount,
    byte[]? IccProfile,
    MetadataBlocks Blocks,
    ReadOnlyMemory<byte> MetadataCarrier
);

/// <summary>The metadata an encode carries: the source's opaque carrier, the export policy and the stored blocks.</summary>
public readonly record struct MetadataCarry(ReadOnlyMemory<byte> Carrier, MetadataPolicy Policy, MetadataBlocks Stored)
{
    /// <summary>Carries nothing: strips all metadata.</summary>
    public static MetadataCarry None => new(default, MetadataPolicy.StripAll, default);
}

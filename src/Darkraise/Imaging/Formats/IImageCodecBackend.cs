using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats;

/// <summary>
/// The operating system's codecs for the formats the engine does not decode itself (JPEG, TIFF, GIF), set on
/// <see cref="EngineOptions.SystemCodecs"/>. Every member must be safe to call from any thread.
/// </summary>
public interface IImageCodecBackend
{
    /// <summary>The formats <see cref="Decode"/> accepts; the engine routes only these here.</summary>
    IReadOnlySet<FileFormat> DecodeFormats { get; }

    /// <summary>The formats this backend encodes, from <see cref="EncodeJpeg"/> and <see cref="EncodeTiff"/>;
    /// export checks it before calling either.</summary>
    IReadOnlySet<FileFormat> EncodeFormats { get; }

    /// <summary>Decodes frame 0 into <paramref name="sink"/> in source row order, passing the file's EXIF
    /// orientation to <see cref="IRasterSink.Begin"/>. Corrupt input throws <see cref="MalformedFileException"/>.</summary>
    SystemDecodeResult Decode(ReadOnlySpan<byte> file, FileFormat format, IRasterSink sink, CancellationToken ct);

    /// <summary>Encodes a JPEG. <paramref name="pixels"/> is <paramref name="size"/> rows of tightly packed 8-bit
    /// straight (not premultiplied) BGRA, 4 bytes per pixel with no row padding; the alpha channel is dropped.
    /// <paramref name="quality"/> is 1 to 100, higher is better. Non-positive dimensions or a short buffer
    /// throw <see cref="FileFormatException"/>.</summary>
    byte[] EncodeJpeg(ReadOnlySpan<byte> pixels, SizeI size, int quality, ChromaSubsampling subsampling, MetadataCarry metadata);

    /// <summary>Encodes a TIFF. <paramref name="pixels"/> is <paramref name="size"/> rows of tightly packed straight
    /// (not premultiplied) BGRA in <paramref name="format"/>, which is <see cref="TileFormat.Bgra8"/> or
    /// <see cref="TileFormat.Bgra16"/>, with no row padding. Non-positive dimensions or a short buffer throw
    /// <see cref="FileFormatException"/>.</summary>
    byte[] EncodeTiff(
        ReadOnlySpan<byte> pixels,
        SizeI size,
        TileFormat format,
        TiffCompression compression,
        MetadataCarry metadata
    );

    /// <summary>Whether the system can decode HEIC and AVIF, which share the HEIF container.</summary>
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

/// <summary>The metadata an encode carries. <see cref="Carrier"/> is the
/// <see cref="SystemDecodeResult.MetadataCarrier"/> the backend returned when it decoded the source, empty when
/// there was none, and only that backend reads it. With <see cref="MetadataPolicy.Preserve"/> the encode writes
/// the carrier's blocks and then <see cref="Stored"/>; with <see cref="MetadataPolicy.StripAll"/> it writes
/// neither.</summary>
public readonly record struct MetadataCarry(ReadOnlyMemory<byte> Carrier, MetadataPolicy Policy, MetadataBlocks Stored)
{
    /// <summary>Carries nothing: strips all metadata.</summary>
    public static MetadataCarry None => new(default, MetadataPolicy.StripAll, default);
}

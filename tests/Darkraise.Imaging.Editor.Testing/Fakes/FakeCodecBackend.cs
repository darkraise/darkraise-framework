using Darkraise.Imaging;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor.Testing.Fakes;

/// <summary>An <see cref="IImageCodecBackend"/> that only declares which formats it handles; every codec call throws.</summary>
public sealed class FakeCodecBackend(IEnumerable<FileFormat> decode, IEnumerable<FileFormat> encode) : IImageCodecBackend
{
    public IReadOnlySet<FileFormat> DecodeFormats { get; } = decode.ToHashSet();

    public IReadOnlySet<FileFormat> EncodeFormats { get; } = encode.ToHashSet();

    public SystemDecodeResult Decode(ReadOnlySpan<byte> file, FileFormat format, IRasterSink sink, CancellationToken ct) =>
        throw new NotSupportedException();

    public byte[] EncodeJpeg(
        ReadOnlySpan<byte> pixels,
        SizeI size,
        int quality,
        ChromaSubsampling subsampling,
        MetadataCarry metadata
    ) => throw new NotSupportedException();

    public byte[] EncodeTiff(
        ReadOnlySpan<byte> pixels,
        SizeI size,
        TileFormat format,
        TiffCompression compression,
        MetadataCarry metadata
    ) => throw new NotSupportedException();

    public bool IsHeifDecoderInstalled() => false;
}

using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

public sealed class CodecRegistrySystemRowsTests
{
    [Fact]
    public void WithoutABackend_JpegTiffAndGif_NeitherDecodeNorEncode()
    {
        var codecs = new CodecRegistry();

        Assert.Equal((false, false), Flags(codecs, FileFormat.Jpeg));
        Assert.Equal((false, false), Flags(codecs, FileFormat.Tiff));
        Assert.Equal((false, false), Flags(codecs, FileFormat.Gif));
    }

    // The stub's sets differ from every row of the old fixed table, so only flags read from the backend pass.
    [Fact]
    public void WithABackend_JpegTiffAndGif_FollowItsFormatSets()
    {
        var codecs = new CodecRegistry([], new StubBackend());

        Assert.Equal((true, false), Flags(codecs, FileFormat.Jpeg));
        Assert.Equal((false, true), Flags(codecs, FileFormat.Tiff));
        Assert.Equal((true, true), Flags(codecs, FileFormat.Gif));
        Assert.Equal((true, true), Flags(codecs, FileFormat.Png)); // a built-in row ignores the backend
    }

    private static (bool Decode, bool Encode) Flags(CodecRegistry codecs, FileFormat format)
    {
        var row = codecs.All.Single(d => d.Format == format);
        return (row.CanDecode, row.CanEncode);
    }

    private sealed class StubBackend : IImageCodecBackend
    {
        public IReadOnlySet<FileFormat> DecodeFormats { get; } = new HashSet<FileFormat> { FileFormat.Jpeg, FileFormat.Gif };

        public IReadOnlySet<FileFormat> EncodeFormats { get; } = new HashSet<FileFormat> { FileFormat.Tiff, FileFormat.Gif };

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
}

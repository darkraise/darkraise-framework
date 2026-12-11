using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Metadata;

// The engine's open fills the document's blocks from the module (spec §7, A35).
public sealed class OpenMetadataTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() => EngineRuntime.Create(new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off });

    private static async Task<OpenResult> OpenAsync(EngineRuntime engine, string extension, byte[] bytes)
    {
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-open-metadata-{Guid.NewGuid():N}{extension}");
        await File.WriteAllBytesAsync(path, bytes, Ct);
        try
        {
            return await engine.Documents.OpenAsync(path, ct: Ct);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static byte[] Corpus(string file) => File.ReadAllBytes(MetadataCorpus.Path(Path.Combine("cases", file)));

    private static MetadataSet Read(byte[] bytes)
    {
        using IByteSource source = ByteSource.FromMemory(bytes);
        return MetadataReader.Read(source, cancellationToken: Ct);
    }

    private static ImageInfo CodecInfo(byte[] bytes, string extension)
    {
        using IByteSource source = ByteSource.FromMemory(bytes);
        return CodecRegistry.CreateDefault().Identify(source, extensionHint: extension, cancellationToken: Ct);
    }

    private static void AssertBlocks(ImageMetadata expected, DocumentMetadata actual)
    {
        Assert.Equal(expected.Exif ?? [], actual.ExifBlock.ToArray());
        Assert.Equal(expected.Xmp ?? [], actual.XmpBlock.ToArray());
        Assert.Equal(expected.Iptc ?? [], actual.IptcBlock.ToArray());
    }

    [Theory]
    [InlineData("jpeg-extended-xmp.jpg", ".jpg")]
    [InlineData("png-raw-profiles.png", ".png")]
    public async Task Open_uses_module_blocks(string file, string extension)
    {
        byte[] bytes = Corpus(file);
        ImageMetadata blocks = Read(bytes).ToBlocks();
        ImageInfo codec = CodecInfo(bytes, extension);
        // The file is one where the module and the codec disagree, so the open shows which one it used.
        Assert.False(
            (blocks.Exif ?? []).AsSpan().SequenceEqual(codec.Exif ?? [])
                && (blocks.Xmp ?? []).AsSpan().SequenceEqual(codec.Xmp ?? [])
                && (blocks.Iptc ?? []).AsSpan().SequenceEqual(codec.Iptc ?? [])
        );
        await using var engine = NewEngine();

        OpenResult result = await OpenAsync(engine, extension, bytes);

        AssertBlocks(blocks, result.Document.CurrentRevision.Metadata);
        Assert.DoesNotContain(result.Warnings, w => w.Kind == ImportWarningKind.MetadataUnreadable);
    }

    [Fact]
    public async Task Unreadable_block_warns()
    {
        byte[] bytes = Corpus("bad-xmp-xml.jpg");
        MetadataSet set = Read(bytes);
        MetadataWarning xmp = Assert.Single(set.Warnings);
        Assert.Equal(MetadataWarningKind.Xmp, xmp.Kind);
        await using var engine = NewEngine();

        OpenResult result = await OpenAsync(engine, ".jpg", bytes);

        ImportWarning warning = Assert.Single(result.Warnings, w => w.Kind == ImportWarningKind.MetadataUnreadable);
        Assert.Equal($"Xmp at {xmp.Offset}: {xmp.Message}", warning.Message);
        // A whole-block container carries the unparsed packet as stored.
        AssertBlocks(set.ToBlocks(), result.Document.CurrentRevision.Metadata);
        Assert.NotEmpty(result.Document.CurrentRevision.Metadata.XmpBlock.ToArray());
    }

    [Fact]
    public async Task Unsupported_source_keeps_codec_blocks()
    {
        var size = new SizeI(4, 3);
        byte[] bytes = BmpBuilder.FromBgra8(SyntheticImage.BgraWithAlpha(size.Width, size.Height), size);
        ImageInfo codec = CodecInfo(bytes, ".bmp");
        await using var engine = NewEngine();

        OpenResult result = await OpenAsync(engine, ".bmp", bytes);

        AssertBlocks(new ImageMetadata(null, codec.Exif, codec.Xmp, codec.Iptc), result.Document.CurrentRevision.Metadata);
        Assert.Empty(result.Warnings);
    }

    // A source the module sniffs but whose locating structure it refuses keeps the codec's blocks, with one warning so
    // the fallback is not silent; the portable codecs decode no such file, so the step is called directly.
    [Fact]
    public void Module_failure_keeps_codec_blocks()
    {
        byte[] bytes = Corpus("bad-tiff-ifd0-past-end.tif");
        using IByteSource source = ByteSource.FromMemory(bytes);
        var failure = Assert.ThrowsAny<FileFormatException>(() => MetadataReader.Read(source, cancellationToken: Ct));

        var (blocks, warnings) = DocumentManager.ReadModuleMetadata(source, Ct);

        Assert.Null(blocks);
        ImportWarning warning = Assert.Single(warnings);
        Assert.Equal(ImportWarningKind.MetadataUnreadable, warning.Kind);
        Assert.Equal($"Container: {failure.Message}", warning.Message);
    }

    [Fact]
    public void Cancelled_read_throws()
    {
        using IByteSource source = ByteSource.FromMemory(Corpus("jpeg-full.jpg"));

        Assert.Throws<OperationCanceledException>(() => DocumentManager.ReadModuleMetadata(source, new CancellationToken(true)));
    }
}

using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Bmp;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs;

public sealed class CodecRegistryResolutionTests
{
    private static readonly byte[] FakeHeader = [0xFA, 0x4E, 0x01, 0x02];

    [Fact]
    public void HigherPriority_WinsDetectionDecodeAndEncode()
    {
        var first = new FakeCodec("fake");
        var second = new FakeCodec("fake");
        var registry = new CodecRegistryBuilder().Add(first, 0).Add(second, 5).Build();

        Assert.Same(second.Format, registry.Detect(ByteSource.FromMemory(FakeHeader)));
        Assert.Same(second, registry.Find("fake", CodecCapabilities.Decode));
        Assert.Same(second, registry.Find("fake", CodecCapabilities.Encode));
        Assert.Equal<IImageCodec>([second, first], registry.Codecs);

        var tied = new CodecRegistryBuilder().Add(first, 3).Add(second, 3).Build();
        Assert.Same(first.Format, tied.Detect(ByteSource.FromMemory(FakeHeader)));
        Assert.Same(first, tied.Find("fake", CodecCapabilities.Decode));
        Assert.Equal<IImageCodec>([first, second], tied.Codecs);

        var fallback = new FakeCodec("png", sniff: _ => true);
        var withFallback = CodecRegistry.CreateDefault().ToBuilder().Add(fallback, CodecPriority.SystemFallback).Build();
        Assert.IsType<PngCodec>(withFallback.Find("png", CodecCapabilities.Decode));
        Assert.Same(fallback, withFallback.Codecs[^1]);
    }

    [Fact]
    public void Detect_ExtensionHint_OnlyAfterEverySniffMissed()
    {
        var tga = new FakeCodec("tga", sniff: _ => false, sniffWithHint: (_, extension) => extension == ".tga");
        var registry = CodecRegistry.CreateDefault().ToBuilder().Add(tga).Build();
        IByteSource source = ByteSource.FromMemory(new byte[] { 0, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0 });

        Assert.Null(registry.Detect(source));
        Assert.Same(tga.Format, registry.Detect(source, ".tga"));
        Assert.Same(tga.Format, registry.Detect(source, ".TGA"));
        Assert.Null(registry.Detect(source, ".png"));
        Assert.Equal("png", registry.Detect(ByteSource.FromMemory(Png()), ".tga")?.Id);
    }

    [Fact]
    public void Detect_IsContentOnlyAndAsksOnlyDecoders()
    {
        var registry = CodecRegistry.CreateDefault();

        Assert.Equal("png", registry.Detect(ByteSource.FromMemory(Png()), ".jpg")?.Id);
        Assert.Equal("bmp", registry.Detect(ByteSource.FromMemory(BmpFixture.Build(40, 1, 1, 24, 0, new byte[4])))?.Id);
        Assert.Null(registry.Detect(ByteSource.FromMemory("GIF89a\x01\x00\x01\x00"u8.ToArray()), ".gif"));

        using var counting = new CountingSource(Png());
        registry.Detect(counting);
        Assert.Equal<int>([8], counting.Reads);
    }

    [Fact]
    public void Builder_RefusesANonLowerCaseId() =>
        Assert.Throws<ArgumentException>(() => new CodecRegistryBuilder().Add(new FakeCodec("Png")));

    [Fact]
    public void CreateDefault_HoldsTheBuiltIns()
    {
        var registry = CodecRegistry.CreateDefault();

        Assert.Collection(
            registry.Codecs,
            codec => Assert.IsType<PngCodec>(codec),
            codec => Assert.IsType<BmpCodec>(codec),
            codec => Assert.IsType<GifCodec>(codec)
        );
        Assert.Equal(registry.Codecs, registry.ToBuilder().Build().Codecs);
    }

    private static byte[] Png() => PngFixture.Encode(2, 2, 8, 6, false, PngFixture.Samples(2, 2, 8, 6));

    private sealed class FakeCodec(
        string id,
        Func<byte[], bool>? sniff = null,
        Func<byte[], string, bool>? sniffWithHint = null
    ) : IImageCodec
    {
        public ImageFormatInfo Format { get; } = new(id, id.ToUpperInvariant(), [$"image/x-{id}"], [$".{id}"]);
        public CodecCapabilities Capabilities => CodecCapabilities.Decode | CodecCapabilities.Encode;
        public IReadOnlyList<PixelFormat> EncodeFormats => [PixelFormat.Rgba8];
        public MetadataSupport MetadataSupport => MetadataSupport.None;
        public int SniffLength => 4;

        public bool Sniff(ReadOnlySpan<byte> header) =>
            sniff is null ? header.SequenceEqual(FakeHeader) : sniff(header.ToArray());

        public bool SniffWithHint(ReadOnlySpan<byte> header, string extension) =>
            sniffWithHint is not null && sniffWithHint(header.ToArray(), extension);

        public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public void Encode(IEnumerable<EncodeFrame> frames, Stream output, EncoderOptions options, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class CountingSource(byte[] bytes) : IByteSource
    {
        private readonly IByteSource _inner = ByteSource.FromMemory(bytes);

        public List<int> Reads { get; } = [];

        public long Length => _inner.Length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            Reads.Add(destination.Length);
            return _inner.ReadAt(offset, destination);
        }

        public void Dispose() => _inner.Dispose();
    }
}

using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Bmp;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using RectI = Darkraise.Imaging.Primitives.RectI;
using SizeI = Darkraise.Imaging.Primitives.SizeI;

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
        Assert.Equal("gif", registry.Detect(ByteSource.FromMemory("GIF89a\x01\x00\x01\x00"u8.ToArray()), ".png")?.Id);

        // WebP's sniff (RIFF, four bytes, WEBP) is the longest decoder sniff, so one 12-byte read serves them all.
        using var counting = new CountingSource(Png());
        registry.Detect(counting);
        Assert.Equal<int>([12], counting.Reads);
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
            codec => Assert.IsType<GifCodec>(codec),
            codec => Assert.IsType<JpegCodec>(codec),
            codec => Assert.IsType<WebPCodec>(codec)
        );
        Assert.Equal(registry.Codecs, registry.ToBuilder().Build().Codecs);
    }

    [Fact]
    public void A_declining_higher_priority_codec_never_decodes()
    {
        var high = new PixelCodec(0x48, sniffs: false, acceptsHint: false, refusesToDecode: true);
        var low = new PixelCodec(0x4C, sniffs: true, acceptsHint: false);
        AssertDecodesThrough(new CodecRegistryBuilder().Add(high, 10).Add(low, 0).Build(), low, extensionHint: null);

        var hintedHigh = new PixelCodec(0x48, sniffs: false, acceptsHint: false, refusesToDecode: true);
        var hintedLow = new PixelCodec(0x4C, sniffs: false, acceptsHint: true);
        AssertDecodesThrough(new CodecRegistryBuilder().Add(hintedHigh, 10).Add(hintedLow, 0).Build(), hintedLow, ".fake");
    }

    [Fact]
    public void Find_and_Encode_still_take_the_highest_priority()
    {
        var high = new PixelCodec(0x48, sniffs: true, acceptsHint: false);
        var low = new PixelCodec(0x4C, sniffs: true, acceptsHint: false);
        var registry = new CodecRegistryBuilder().Add(low, 0).Add(high, 10).Build();
        using var frame = PixelBuffer.Allocate(1, 1, PixelFormat.Gray8);
        var output = new MemoryStream();

        registry.Encode("fake", [new EncodeFrame(frame)], output, new EncoderOptions());

        Assert.Same(high, registry.Find("fake", CodecCapabilities.Encode));
        Assert.Equal<byte>([0x48], output.ToArray());
        var tied = new CodecRegistryBuilder().Add(low, 3).Add(high, 3).Build();
        Assert.Same(low, tied.Find("fake", CodecCapabilities.Encode));
        Assert.Same(low, tied.Find("fake", CodecCapabilities.Decode));
    }

    private static void AssertDecodesThrough(CodecRegistry registry, PixelCodec expected, string? extensionHint)
    {
        IByteSource source = ByteSource.FromMemory(new byte[] { 1, 2, 3, 4 });

        Assert.Same(expected.Format, registry.Detect(source, extensionHint));
        Assert.Equal(1, registry.Identify(source, extensionHint: extensionHint).Width);
        using (var sink = new BufferSink())
        {
            registry.Decode(source, new DecodeRequest(), sink, extensionHint);
            using var decoded = sink.TakeBuffer();
            Assert.Equal(expected.Value, decoded.GetRow(0, 0)[0]);
        }
        using (var buffer = registry.DecodeToBuffer(source, extensionHint: extensionHint))
            Assert.Equal(expected.Value, buffer.GetRow(0, 0)[0]);
        using (var region = registry.DecodeRegion(source, 0, new RectI(0, 0, 1, 1), extensionHint: extensionHint))
            Assert.Equal(expected.Value, region.GetRow(0, 0)[0]);
    }

    private static byte[] Png() => PngFixture.Encode(2, 2, 8, 6, false, PngFixture.Samples(2, 2, 8, 6));

    private sealed class FakeCodec(
        string id,
        Func<byte[], bool>? sniff = null,
        Func<byte[], string, bool>? sniffWithHint = null,
        int sniffLength = 4
    ) : IImageCodec
    {
        public ImageFormatInfo Format { get; } = new(id, id.ToUpperInvariant(), [$"image/x-{id}"], [$".{id}"]);
        public CodecCapabilities Capabilities => CodecCapabilities.Decode | CodecCapabilities.Encode;
        public IReadOnlyList<PixelFormat> EncodeFormats => [PixelFormat.Rgba8];
        public MetadataSupport MetadataSupport => MetadataSupport.None;
        public int SniffLength => sniffLength;

        public bool Sniff(ReadOnlySpan<byte> header) =>
            sniff is null ? header.SequenceEqual(FakeHeader) : sniff(header.ToArray());

        public bool SniffWithHint(ReadOnlySpan<byte> header, string extension) =>
            sniffWithHint is not null && sniffWithHint(header.ToArray(), extension);

        public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public ImageInfo Decode(
            IByteSource source,
            DecodeRequest request,
            IPixelSink sink,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();

        public void Encode(
            IEnumerable<EncodeFrame> frames,
            Stream output,
            EncoderOptions options,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();
    }

    // A one-pixel Gray8 codec of id "fake" whose pixel and encoded byte are Value.
    private sealed class PixelCodec(byte value, bool sniffs, bool acceptsHint, bool refusesToDecode = false) : IImageCodec
    {
        public byte Value => value;
        public ImageFormatInfo Format { get; } = new("fake", "Fake", ["image/x-fake"], [".fake"]);
        public CodecCapabilities Capabilities => CodecCapabilities.Decode | CodecCapabilities.Encode;
        public IReadOnlyList<PixelFormat> EncodeFormats => [PixelFormat.Gray8];
        public MetadataSupport MetadataSupport => MetadataSupport.None;
        public int SniffLength => 4;

        public bool Sniff(ReadOnlySpan<byte> header) => sniffs;

        public bool SniffWithHint(ReadOnlySpan<byte> header, string extension) => acceptsHint && extension == ".fake";

        public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
        {
            Refuse();
            return Info();
        }

        public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken)
        {
            Refuse();
            var extent = new RectI(0, 0, 1, 1);
            sink.Begin(new ImageHeader(new SizeI(1, 1), PixelFormat.Gray8, 1, null, extent));
            sink.WriteRows(0, 0, 1, [value], 1);
            return Info();
        }

        public PixelBuffer DecodeRegion(
            IByteSource source,
            int frame,
            RectI region,
            DecodeLimits limits,
            CancellationToken cancellationToken
        )
        {
            Refuse();
            var buffer = PixelBuffer.Allocate(1, 1, PixelFormat.Gray8);
            buffer.GetRow(0, 0)[0] = value;
            return buffer;
        }

        public void Encode(
            IEnumerable<EncodeFrame> frames,
            Stream output,
            EncoderOptions options,
            CancellationToken cancellationToken
        )
        {
            foreach (var _ in frames)
                output.WriteByte(value);
        }

        private void Refuse()
        {
            if (refusesToDecode)
                throw new InvalidOperationException($"{(char)value} was asked");
        }

        private static ImageInfo Info() =>
            new()
            {
                FormatId = "fake",
                Width = 1,
                Height = 1,
                PixelFormat = PixelFormat.Gray8,
                BitsPerSample = 8,
                Orientation = 1,
            };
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

    [Theory]
    [InlineData(-1, false)]
    [InlineData(4_097, false)]
    [InlineData(0, true)]
    [InlineData(4_096, true)]
    public void Builder_bounds_SniffLength(int sniffLength, bool accepted)
    {
        var builder = new CodecRegistryBuilder();
        var codec = new FakeCodec("fake", sniffLength: sniffLength);

        if (accepted)
            builder.Add(codec);
        else
            Assert.Throws<ArgumentException>(() => builder.Add(codec));
    }

    [Fact]
    public void Codecs_is_read_only()
    {
        var codecs = CodecRegistry.CreateDefault().Codecs;

        Assert.False(codecs is IImageCodec[]);
        var list = (IList<IImageCodec>)codecs;
        Assert.Throws<NotSupportedException>(() => list[0] = list[0]);
    }
}

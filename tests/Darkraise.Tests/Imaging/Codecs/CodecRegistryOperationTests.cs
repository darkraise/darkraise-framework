using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using RectI = Darkraise.Imaging.Primitives.RectI;
using SizeI = Darkraise.Imaging.Primitives.SizeI;

namespace Darkraise.Imaging.Tests.Codecs;

public sealed class CodecRegistryOperationTests
{
    private static readonly byte[] FakeHeader = [0xFA, 0x4E, 0x01, 0x02];

    public static TheoryData<string, byte[]> KnownButUnclaimed() =>
        new()
        {
            { "jpeg", Padded(0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0) },
            { "tiff", Padded((byte)'I', (byte)'I', 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00) },
            { "gif", Padded("GIF89a\u0001\u0000\u0001\u0000"u8.ToArray()) },
            { "webp", Padded([.. "RIFF"u8, 0x24, 0, 0, 0, .. "WEBPVP8 "u8]) },
            { "heif", Padded([0, 0, 0, 0x18, .. "ftypheic"u8, 0, 0, 0, 0, .. "mif1heic"u8]) },
            { "avif", Padded([0, 0, 0, 0x1C, .. "ftypavif"u8, 0, 0, 0, 0, .. "avifmif1"u8]) },
            { "jxl", Padded(0xFF, 0x0A, 0xFA, 0x00) },
            { "psd", Padded([.. "8BPS"u8, 0, 1]) },
        };

    [Theory]
    [MemberData(nameof(KnownButUnclaimed))]
    public void UnclaimedContent_FailsByWhatTheTableKnows(string id, byte[] file)
    {
        var registry = CodecRegistry.CreateDefault();

        Assert.Contains(
            id,
            Assert.Throws<CodecUnavailableException>(() => registry.Identify(ByteSource.FromMemory(file))).Message
        );
        Assert.Contains(
            id,
            Assert
                .Throws<CodecUnavailableException>(() =>
                    registry.Decode(ByteSource.FromMemory(file), new DecodeRequest(), new MemoryPixelSink())
                )
                .Message
        );
        Assert.Contains(
            id,
            Assert.Throws<CodecUnavailableException>(() => registry.DecodeToBuffer(ByteSource.FromMemory(file))).Message
        );
        Assert.Null(registry.Detect(ByteSource.FromMemory(file)));
    }

    [Fact]
    public void UnclaimedContent_RandomBytes_AreUnsupported()
    {
        var registry = CodecRegistry.CreateDefault();
        byte[] random = new byte[32];
        new Random(20261124).NextBytes(random);
        random[0] = 0x00;

        Assert.Throws<UnsupportedFormatException>(() => registry.Identify(ByteSource.FromMemory(random)));
        Assert.Throws<UnsupportedFormatException>(() =>
            registry.Decode(ByteSource.FromMemory(random), new DecodeRequest(), new MemoryPixelSink())
        );
        Assert.Throws<UnsupportedFormatException>(() => registry.DecodeToBuffer(ByteSource.FromMemory(random)));
        Assert.Null(registry.Detect(ByteSource.FromMemory(random)));
    }

    public static TheoryData<string, string, bool> Faults()
    {
        var data = new TheoryData<string, string, bool>();
        foreach (string member in (string[])["Sniff", "Identify", "Decode", "Encode"])
        {
            foreach (string wrapped in (string[])["InvalidOperation", "IndexOutOfRange", "NullReference"])
                data.Add(member, wrapped, true);
            foreach (string passed in (string[])["OperationCanceled", "MalformedFile", "IO", "OutOfMemory"])
                data.Add(member, passed, false);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Faults))]
    public void ACodecsOwnException_ReachesTheCallerWrapped(string member, string kind, bool wrapped)
    {
        // The theory is about these exact runtime types reaching the registry from a codec.
#pragma warning disable CA2201
        Exception original = kind switch
        {
            "InvalidOperation" => new InvalidOperationException("boom"),
            "IndexOutOfRange" => new IndexOutOfRangeException("boom"),
            "NullReference" => new NullReferenceException("boom"),
            "OperationCanceled" => new OperationCanceledException("boom"),
            "MalformedFile" => new MalformedFileException("boom"),
            "IO" => new IOException("boom"),
            _ => new OutOfMemoryException("boom"),
        };
#pragma warning restore CA2201
        var codec = new RecordingCodec { ThrowFrom = member, Throw = original };
        var registry = new CodecRegistryBuilder().Add(codec).Build();
        Action call = member switch
        {
            "Sniff" => () => registry.Detect(ByteSource.FromMemory(FakeHeader)),
            "Identify" => () => registry.Identify(ByteSource.FromMemory(FakeHeader)),
            "Decode" => () => registry.Decode(ByteSource.FromMemory(FakeHeader), new DecodeRequest(), new MemoryPixelSink()),
            _ => () => registry.Encode("fake", OneFrame(), new MemoryStream(), new EncoderOptions()),
        };

        Exception thrown = Assert.ThrowsAny<Exception>(call);

        if (wrapped)
        {
            var fault = Assert.IsType<CodecFaultException>(thrown);
            Assert.Equal("fake", fault.FormatId);
            Assert.Contains("fake", fault.Message);
            Assert.Same(original, fault.InnerException);
        }
        else
        {
            Assert.Same(original, thrown);
        }
    }

    [Fact]
    public void RegistryChecks_BeforeCallingACodec()
    {
        var codec = new RecordingCodec();
        var registry = new CodecRegistryBuilder().Add(codec).Build();
        IByteSource Source() => ByteSource.FromMemory(FakeHeader);

        var tooBig = new DecodeLimits { MaxInputBytes = FakeHeader.Length - 1 };
        Assert.Throws<ImageLimitExceededException>(() =>
            registry.Decode(Source(), new DecodeRequest { Limits = tooBig }, new MemoryPixelSink())
        );
        Assert.Throws<ImageLimitExceededException>(() => registry.DecodeToBuffer(Source(), limits: tooBig));
        Assert.Throws<ImageLimitExceededException>(() => registry.Identify(Source(), tooBig));
        Assert.Throws<ArgumentException>(() => registry.Decode(Source(), new DecodeRequest { Frame = 1 }, new MemoryPixelSink()));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            registry.Decode(Source(), new DecodeRequest { Frame = -1 }, new MemoryPixelSink())
        );
        var oneFrame = new DecodeLimits { MaxFrames = 1 };
        Assert.Throws<ImageLimitExceededException>(() =>
            registry.Decode(Source(), new DecodeRequest { Frame = 1, Limits = oneFrame }, new MemoryPixelSink())
        );
        Assert.Throws<ArgumentOutOfRangeException>(() => registry.DecodeRegion(Source(), 0, new RectI(5, 5, 6, 2)));
        Assert.Throws<ArgumentException>(() => registry.DecodeRegion(Source(), 0, new RectI(2, 2, 0, 3)));
        Assert.Equal(0, codec.Decodes);

        Assert.Contains(
            "nope",
            Assert
                .Throws<CodecUnavailableException>(() =>
                    registry.Encode("nope", OneFrame(), new MemoryStream(), new EncoderOptions())
                )
                .Message
        );
        Assert.Equal(0, codec.Encodes);

        using var a = PixelBuffer.Allocate(1, 1, PixelFormat.Rgba8);
        using var b = PixelBuffer.Allocate(1, 1, PixelFormat.Rgba8);
        Assert.Throws<ArgumentException>(() =>
            registry.Encode("fake", [new EncodeFrame(a), new EncodeFrame(b)], new MemoryStream(), new EncoderOptions())
        );
        Assert.Equal(1, codec.FramesSeen);
    }

    [Fact]
    public void TargetSize_below_one_throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new DecodeRequest { TargetSize = new SizeI(0, 5) });
        Assert.Throws<ArgumentOutOfRangeException>(() => new DecodeRequest { TargetSize = new SizeI(5, 0) });
    }

    [Fact]
    public void Region_and_TargetSize_together_throw()
    {
        byte[] file = PngFixture.Encode(4, 4, 8, 2, false, PngFixture.Samples(4, 4, 8, 2));
        var request = new DecodeRequest { Region = new RectI(0, 0, 2, 2), TargetSize = new SizeI(2, 2) };
        var sink = new MemoryPixelSink();

        var ex = Assert.Throws<ArgumentException>(() =>
            CodecRegistry.CreateDefault().Decode(ByteSource.FromMemory(file), request, sink, cancellationToken: default)
        );

        Assert.Contains(nameof(DecodeRequest.Region), ex.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(DecodeRequest.TargetSize), ex.Message, StringComparison.Ordinal);
        Assert.Null(sink.Header);
    }

    [Fact]
    public void Png_ignores_TargetSize()
    {
        byte[] file = PngFixture.Encode(16, 16, 8, 2, false, PngFixture.Samples(16, 16, 8, 2));
        var registry = CodecRegistry.CreateDefault();
        var plain = new MemoryPixelSink();
        var targeted = new MemoryPixelSink();

        registry.Decode(ByteSource.FromMemory(file), new DecodeRequest(), plain);
        registry.Decode(ByteSource.FromMemory(file), new DecodeRequest { TargetSize = new SizeI(2, 2) }, targeted);

        Assert.Equal(new SizeI(16, 16), targeted.Header!.Size);
        Assert.Equal(plain.Pixels, targeted.Pixels);
    }

    [Fact]
    public void DecodeToBuffer_ConvertsToTheTarget()
    {
        const int width = 7;
        const int height = 5;
        byte[] profile = [1, 2, 3, 4, 5, 6, 7, 8, 9];
        byte[] file = PngFixture.Encode(
            width,
            height,
            16,
            2,
            false,
            PngFixture.Samples(width, height, 16, 2),
            extra: [PngFixture.Iccp(profile)]
        );
        var registry = CodecRegistry.CreateDefault();
        var native = new MemoryPixelSink();
        registry.Decode(ByteSource.FromMemory(file), new DecodeRequest(), native);
        Assert.Equal(PixelFormat.Rgb16, native.Header!.Format);
        var expected = new byte[PixelFormat.Bgra8.MinStride(0, width) * height];
        PixelConverter.ConvertRows(
            PixelFormat.Rgb16,
            native.Pixels,
            PixelFormat.Rgb16.MinStride(0, width),
            PixelFormat.Bgra8,
            expected,
            PixelFormat.Bgra8.MinStride(0, width),
            width,
            height
        );

        using PixelBuffer converted = registry.DecodeToBuffer(ByteSource.FromMemory(file), target: PixelFormat.Bgra8);
        using PixelBuffer kept = registry.DecodeToBuffer(ByteSource.FromMemory(file));

        Assert.Equal(PixelFormat.Bgra8, converted.Format);
        Assert.Equal(expected, Rows(converted));
        Assert.Equal(PixelFormat.Rgb16, kept.Format);
        Assert.Equal(native.Pixels, Rows(kept));
        foreach (PixelBuffer buffer in (PixelBuffer[])[converted, kept])
        {
            Assert.Equal(profile, buffer.IccProfile);
            Assert.Equal(1, buffer.Orientation);
        }
    }

    private static byte[] Rows(PixelBuffer buffer)
    {
        int rowBytes = buffer.Format.MinStride(0, buffer.Width);
        var rows = new byte[rowBytes * buffer.Height];
        for (int y = 0; y < buffer.Height; y++)
            buffer.GetRow(0, y)[..rowBytes].CopyTo(rows.AsSpan(y * rowBytes));
        return rows;
    }

    private static IEnumerable<EncodeFrame> OneFrame()
    {
        using var buffer = PixelBuffer.Allocate(1, 1, PixelFormat.Rgba8);
        yield return new EncodeFrame(buffer);
    }

    private static byte[] Padded(params byte[] start)
    {
        var file = new byte[Math.Max(32, start.Length)];
        start.CopyTo(file, 0);
        return file;
    }

    private sealed class RecordingCodec : IImageCodec
    {
        public string? ThrowFrom { get; init; }
        public Exception? Throw { get; init; }
        public int Decodes { get; private set; }
        public int Encodes { get; private set; }
        public int FramesSeen { get; private set; }

        public ImageFormatInfo Format { get; } = new("fake", "Fake", ["image/x-fake"], [".fake"]);
        public CodecCapabilities Capabilities => CodecCapabilities.Decode | CodecCapabilities.Encode;
        public IReadOnlyList<PixelFormat> EncodeFormats => [PixelFormat.Rgba8];
        public MetadataSupport MetadataSupport => MetadataSupport.None;
        public int SniffLength => 4;

        public bool Sniff(ReadOnlySpan<byte> header)
        {
            ThrowIf("Sniff");
            return header.SequenceEqual(FakeHeader);
        }

        public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
        {
            ThrowIf("Identify");
            return Info();
        }

        public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken)
        {
            Decodes++;
            ThrowIf("Decode");
            return Info();
        }

        public void Encode(
            IEnumerable<EncodeFrame> frames,
            Stream output,
            EncoderOptions options,
            CancellationToken cancellationToken
        )
        {
            Encodes++;
            ThrowIf("Encode");
            foreach (var _ in frames)
                FramesSeen++;
        }

        private void ThrowIf(string member)
        {
            if (ThrowFrom == member)
                throw Throw!;
        }

        private static ImageInfo Info() =>
            new()
            {
                FormatId = "fake",
                Width = 10,
                Height = 10,
                PixelFormat = PixelFormat.Rgba8,
                BitsPerSample = 8,
                Orientation = 1,
            };
    }
}

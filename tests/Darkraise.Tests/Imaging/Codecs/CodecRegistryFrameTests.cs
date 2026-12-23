using System.Collections;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs;

public sealed class CodecRegistryFrameTests
{
    private static readonly byte[] File = [0xFA, 0x4D, 0x01, 0x02];

    public static TheoryData<string> Calls => ["Decode", "DecodeToBuffer", "DecodeRegion", "DecodeFrames"];

    [Theory]
    [MemberData(nameof(Calls))]
    public void FrameAtOrPastCount_IsArgumentOutOfRange(string call)
    {
        foreach (int frame in new[] { 3, 7 })
        {
            var codec = new AnimatedCodec(frameCount: 3);
            Assert.Throws<ArgumentOutOfRangeException>(() => Run(codec, call, frame));
            Assert.Equal(1, codec.Identifies);
            Assert.Empty(codec.Reached);
        }

        var inRange = new AnimatedCodec(frameCount: 3);
        var reached = Assert.Throws<MalformedFileException>(() => Run(inRange, call, 2));
        Assert.Equal("reached frame 2", reached.Message);
        Assert.Equal([2], inRange.Reached);
    }

    [Theory]
    [MemberData(nameof(Calls))]
    public void NullFrameCount_PassesThrough(string call)
    {
        var codec = new AnimatedCodec(frameCount: null);

        var fault = Assert.Throws<CodecFaultException>(() => Run(codec, call, 9));

        Assert.IsType<ArgumentOutOfRangeException>(fault.InnerException);
        Assert.Equal([9], codec.Reached);
    }

    // Only a later frame's region is the codec's to refuse, and only by a parameter that names it: the same exception
    // for frame 0, or for another parameter, is a fault inside the codec.
    [Theory]
    [InlineData(1, "region", false)]
    [InlineData(1, "request", false)]
    [InlineData(1, "header", false)]
    [InlineData(1, "index", true)]
    [InlineData(1, null, true)]
    [InlineData(0, "region", true)]
    public void DecodeRegion_PassesOnlyALaterFramesRegionRefusalThrough(int frame, string? parameter, bool fault)
    {
        var refusal = new ArgumentOutOfRangeException(parameter);
        var codec = new AnimatedCodec(frameCount: 3) { Failure = refusal };

        var thrown = Assert.ThrowsAny<Exception>(() => Run(codec, "DecodeRegion", frame));

        Assert.Same(refusal, fault ? Assert.IsType<CodecFaultException>(thrown).InnerException : thrown);
    }

    [Fact]
    public void DecodeFrames_RefusesRegionWithTargetSize()
    {
        var registry = Registry(new AnimatedCodec(frameCount: 3));
        var request = new DecodeRequest { Region = new RectI(0, 0, 1, 1), TargetSize = new SizeI(1, 1) };

        var decode = Assert.Throws<ArgumentException>(() =>
            registry.Decode(ByteSource.FromMemory(File), request, new NullPixelSink())
        );
        var frames = Assert.Throws<ArgumentException>(() =>
            registry.DecodeFrames(ByteSource.FromMemory(File), request, new NullFrameSink())
        );

        Assert.Equal(decode.Message, frames.Message);
        Assert.Equal(decode.ParamName, frames.ParamName);
    }

    [Fact]
    public void Encode_CountedSequence_ExposesCount_UncountedDoesNot()
    {
        using var buffer = PixelBuffer.Allocate(1, 1, PixelFormat.Rgba8);
        var codec = new EncodingCodec();
        var registry = Registry(codec);
        var frame = new EncodeFrame(buffer);

        registry.Encode("fake-anim", new List<EncodeFrame> { frame, frame }, Stream.Null, new EncoderOptions());

        var counted = Assert.IsAssignableFrom<IReadOnlyCollection<EncodeFrame>>(codec.Received);
        Assert.Equal(2, counted.Count);
        Assert.Equal(2, codec.Pulled);

        var iterator = new CountingSequence([frame, frame, frame]);
        registry.Encode("fake-anim", iterator, Stream.Null, new EncoderOptions());

        Assert.IsNotAssignableFrom<IReadOnlyCollection<EncodeFrame>>(codec.Received);
        Assert.IsNotAssignableFrom<ICollection<EncodeFrame>>(codec.Received);
        Assert.Equal(3, codec.Pulled);
        Assert.Equal(1, iterator.Enumerations);
    }

    private static CodecRegistry Registry(IImageCodec codec) => new CodecRegistryBuilder().Add(codec).Build();

    private static void Run(AnimatedCodec codec, string call, int frame)
    {
        var registry = Registry(codec);
        var source = ByteSource.FromMemory(File);
        switch (call)
        {
            case "Decode":
                registry.Decode(source, new DecodeRequest { Frame = frame }, new NullPixelSink());
                break;
            case "DecodeToBuffer":
                registry.DecodeToBuffer(source, frame).Dispose();
                break;
            case "DecodeRegion":
                registry.DecodeRegion(source, frame, new RectI(0, 0, 1, 1)).Dispose();
                break;
            case "DecodeFrames":
                registry.DecodeFrames(source, new DecodeRequest { Frame = frame }, new NullFrameSink());
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(call), call, null);
        }
    }

    private sealed class NullPixelSink : IPixelSink
    {
        public void Begin(ImageHeader header) { }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride) { }
    }

    private sealed class NullFrameSink : IFrameSink
    {
        public IPixelSink? BeginFrame(int index, TimeSpan delay) => new NullPixelSink();
    }

    private sealed class CountingSequence(EncodeFrame[] frames) : IEnumerable<EncodeFrame>
    {
        public int Enumerations { get; private set; }

        public IEnumerator<EncodeFrame> GetEnumerator()
        {
            Enumerations++;
            return ((IEnumerable<EncodeFrame>)frames).GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    // A frame below the codec's own count of 3 reaches it as "reached frame N"; one past it is the codec's own
    // ArgumentOutOfRangeException, which the registry must see only when Identify gave no count.
    private sealed class AnimatedCodec(int? frameCount) : IImageCodec
    {
        public int Identifies { get; private set; }
        public List<int> Reached { get; } = [];
        public Exception? Failure { get; init; }

        public ImageFormatInfo Format { get; } = new("fake-anim", "Fake animation", ["image/x-fake-anim"], [".fanim"]);
        public CodecCapabilities Capabilities => CodecCapabilities.Decode | CodecCapabilities.MultiFrameDecode;
        public IReadOnlyList<PixelFormat> EncodeFormats => [];
        public MetadataSupport MetadataSupport => MetadataSupport.None;
        public int SniffLength => 4;

        public bool Sniff(ReadOnlySpan<byte> header) => header.SequenceEqual(File);

        public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
        {
            Identifies++;
            return new ImageInfo
            {
                FormatId = "fake-anim",
                Width = 4,
                Height = 4,
                PixelFormat = PixelFormat.Rgba8,
                BitsPerSample = 8,
                FrameCount = frameCount,
            };
        }

        public ImageInfo Decode(
            IByteSource source,
            DecodeRequest request,
            IPixelSink sink,
            CancellationToken cancellationToken
        ) => Reach(request.Frame);

        public ImageInfo DecodeFrames(
            IByteSource source,
            DecodeRequest request,
            IFrameSink sink,
            CancellationToken cancellationToken
        ) => Reach(request.Frame);

        public void Encode(
            IEnumerable<EncodeFrame> frames,
            Stream output,
            EncoderOptions options,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();

        private ImageInfo Reach(int frame)
        {
            Reached.Add(frame);
            if (Failure is not null)
                throw Failure;
            if (frame >= 3)
                throw new ArgumentOutOfRangeException(nameof(frame), frame, "past the codec's frames");
            throw new MalformedFileException($"reached frame {frame}");
        }
    }

    private sealed class EncodingCodec : IImageCodec
    {
        public IEnumerable<EncodeFrame>? Received { get; private set; }
        public int Pulled { get; private set; }

        public ImageFormatInfo Format { get; } = new("fake-anim", "Fake animation", ["image/x-fake-anim"], [".fanim"]);
        public CodecCapabilities Capabilities => CodecCapabilities.Encode | CodecCapabilities.MultiFrameEncode;
        public IReadOnlyList<PixelFormat> EncodeFormats => [PixelFormat.Rgba8];
        public MetadataSupport MetadataSupport => MetadataSupport.None;
        public int SniffLength => 4;

        public bool Sniff(ReadOnlySpan<byte> header) => false;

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
        )
        {
            Received = frames;
            Pulled = 0;
            foreach (var _ in frames)
                Pulled++;
        }
    }
}

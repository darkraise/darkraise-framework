using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tests.Conformance;
using Darkraise.IO;
using Xunit;
using static Darkraise.Imaging.Tests.PngQa;

namespace Darkraise.Imaging.Tests.Codecs.Gif;

public sealed class GifRegistryDecodeTests
{
    private static readonly CodecRegistry Registry = CodecRegistry.CreateDefault();

    private static readonly byte[] Table = [255, 0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0];

    private static byte[] ThreeFrames() =>
        new GifStreamBuilder()
            .Header()
            .Screen(2, 2, Table)
            .GraphicControl(delayCs: 10)
            .Image(0, 0, 2, 2, [0, 0, 0, 0])
            .GraphicControl(delayCs: 10)
            .Image(0, 0, 2, 2, [1, 1, 1, 1])
            .GraphicControl(delayCs: 10)
            .Image(0, 0, 2, 2, [2, 2, 2, 2])
            .Trailer()
            .Build();

    // AddWindowsCodecs skips a WIC codec when the builder already holds a codec of its id that can do everything it can;
    // WicGifCodec only decodes, so the default registry's GifCodec covering decode and encode keeps WIC out of GIF (A30).
    [Fact]
    public void Default_registry_decodes_and_encodes_gif_through_GifCodec()
    {
        GifCodec codec = Assert.IsType<GifCodec>(Registry.Find("gif", CodecCapabilities.Decode));
        Assert.Same(codec, Registry.Find("gif", CodecCapabilities.Encode));
        Assert.Equal(
            CodecCapabilities.Decode
                | CodecCapabilities.Encode
                | CodecCapabilities.MultiFrameDecode
                | CodecCapabilities.MultiFrameEncode,
            codec.Capabilities
        );
        Assert.Equal("gif", Registry.Detect(ByteSource.FromMemory(ThreeFrames()))?.Id);
    }

    public static TheoryData<string, int> PastCount() =>
        new()
        {
            { "Decode", 3 },
            { "Decode", 4 },
            { "DecodeToBuffer", 3 },
            { "DecodeToBuffer", 4 },
            { "DecodeRegion", 3 },
            { "DecodeRegion", 4 },
            { "DecodeFrames", 3 },
            { "DecodeFrames", 4 },
        };

    [Theory]
    [MemberData(nameof(PastCount))]
    public void Frame_at_or_past_count_throws(string call, int frame)
    {
        using IByteSource source = ByteSource.FromMemory(ThreeFrames());
        var request = new DecodeRequest { Frame = frame };

        Action decode = call switch
        {
            "Decode" => () => Registry.Decode(source, request, new NullSink(), cancellationToken: Ct),
            "DecodeToBuffer" => () => Registry.DecodeToBuffer(source, frame, cancellationToken: Ct).Dispose(),
            "DecodeRegion" => () => Registry.DecodeRegion(source, frame, new RectI(0, 0, 1, 1), cancellationToken: Ct).Dispose(),
            _ => () => Registry.DecodeFrames(source, request, new NullFrames(), cancellationToken: Ct),
        };

        Assert.Throws<ArgumentOutOfRangeException>(decode);
        Assert.Equal(3, Registry.Identify(source, cancellationToken: Ct).FrameCount);
    }

    [Fact]
    public void Codec_frame_at_or_past_count_throws()
    {
        using IByteSource source = ByteSource.FromMemory(ThreeFrames());

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new GifCodec().Decode(source, new DecodeRequest { Frame = 3 }, new NullSink(), Ct)
        );
    }

    private static readonly string[] ParallelIds =
    [
        "table-global-256",
        "interlace-h33",
        "icc",
        "xmp-trailer",
        "dispose-3-4-t1",
        "loop-3",
        "warn-corrupt-frame-data",
        "d7-f-index-past",
    ];

    // A23: one codec instance decodes eight files at once, each on its own thread, released together.
    [Trait("Category", "Conformance")]
    [Fact]
    public void Parallel_decodes_equal_serial()
    {
        byte[]?[] files = [.. ParallelIds.Select(GifCorpus.Read)];
        if (files.Any(f => f is null))
            Assert.Skip("the conformance/gif cases are not fetched from Git LFS");
        var codec = new GifCodec();
        string[] serial = [.. files.Select(f => Describe(codec, f!))];
        Assert.Contains(serial, s => s.Contains("frame 1", StringComparison.Ordinal));
        Assert.Contains(serial, s => !s.Contains("frame 1", StringComparison.Ordinal));

        var parallel = new string[files.Length];
        var errors = new Exception?[files.Length];
        using var start = new Barrier(files.Length);
        Thread[] threads =
        [
            .. files.Select(
                (file, i) =>
                    new Thread(() =>
                    {
                        try
                        {
                            start.SignalAndWait(Ct);
                            parallel[i] = Describe(codec, file!);
                        }
                        catch (Exception ex)
                        {
                            errors[i] = ex;
                        }
                    })
            ),
        ];
        foreach (Thread thread in threads)
            thread.Start();
        foreach (Thread thread in threads)
            thread.Join();

        Assert.All(errors, Assert.Null);
        Assert.Equal(serial, parallel);
    }

    // Every delivered frame as its index, delay and pixels, with the decode's warnings.
    private static string Describe(GifCodec codec, byte[] file)
    {
        (ImageInfo info, List<Cap> frames) = DecodeAll(codec, file);
        return string.Join(
            '\n',
            frames
                .Select(f => $"frame {f.Index} {f.Delay.Ticks} {f.Width}x{f.Height} {Convert.ToHexString(f.Pixels)}")
                .Append(string.Join(';', info.Warnings.Select(w => w.Code)))
        );
    }
}

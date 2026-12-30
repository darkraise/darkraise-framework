using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jbig2;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Xunit;
using static Darkraise.Imaging.Tests.Codecs.Jbig2.Jbig2TestStream;

namespace Darkraise.Imaging.Tests.Codecs.Jbig2;

// The caps and the cancellation of a decode, seen through the codec.
public sealed class Jbig2LimitsTests
{
    private static readonly Jbig2Codec Codec = new();

    public static TheoryData<string> Checkpoints => [.. Enum.GetNames<Jbig2Checkpoint>()];

    // The token is cancelled at the first check of a kind, and no check of any kind follows.
    [Theory]
    [MemberData(nameof(Checkpoints))]
    public void Every_checkpoint_stops_a_cancelled_decode(string name)
    {
        var kind = Enum.Parse<Jbig2Checkpoint>(name);
        string file = kind switch
        {
            Jbig2Checkpoint.GridRow => "halftone-t0-4x4.jb2",
            Jbig2Checkpoint.Segment or Jbig2Checkpoint.Row => "generic-t0-33x6.jb2",
            _ => "suite-bitmap-symbol.jb2",
        };
        using var source = new CancellationTokenSource();
        int after = 0;
        Jbig2Checkpoints.Hook = (checkpoint, _) =>
        {
            after += source.IsCancellationRequested ? 1 : 0;
            if (checkpoint == kind)
            {
                source.Cancel();
            }
        };
        try
        {
            Assert.Throws<OperationCanceledException>(() => Decode(Case(file), DecodeLimits.Default, source.Token));
        }
        finally
        {
            Jbig2Checkpoints.Hook = null;
        }

        Assert.True(source.IsCancellationRequested);
        Assert.Equal(0, after);
    }

    // A page of 1200 by 560 pixels is delivered in more than one band.
    [Fact]
    public void Cancelling_in_a_band_stops_before_the_next()
    {
        using var source = new CancellationTokenSource();
        int bands = 0;
        var sink = new CallbackSink(() =>
        {
            bands++;
            source.Cancel();
        });

        Assert.Throws<OperationCanceledException>(() =>
            Codec.Decode(ByteSource.FromMemory(Case("jbig2enc-symbol-pages.jb2")), new DecodeRequest(), sink, source.Token)
        );

        Assert.Equal(1, bands);
    }

    [Fact]
    public void Cancelling_stops_the_read_of_a_slow_source()
    {
        using var cancellation = new CancellationTokenSource();
        using var source = new SlowSource(Case("generic-t0-33x6.jb2"), cancellation, cancelAfter: 3);

        Assert.Throws<OperationCanceledException>(() => Codec.Identify(source, DecodeLimits.Default, cancellation.Token));

        Assert.Equal(3, source.Reads);
    }

    [Fact]
    public void A_source_that_gives_a_few_bytes_at_a_time_is_read_whole()
    {
        using var source = new SlowSource(Case("generic-t0-33x6.jb2"), new CancellationTokenSource(), int.MaxValue);

        Assert.Equal(33, Codec.Identify(source, DecodeLimits.Default, CancellationToken.None).Width);
    }

    [Fact]
    public void A_file_past_MaxInputBytes_is_refused_before_it_is_read()
    {
        byte[] file = Case("generic-t0-33x6.jb2");
        using var source = new SlowSource(file, new CancellationTokenSource(), int.MaxValue);

        Assert.Throws<ImageLimitExceededException>(() =>
            Codec.Identify(source, new DecodeLimits { MaxInputBytes = file.Length - 1 }, CancellationToken.None)
        );

        Assert.Equal(0, source.Reads);
    }

    [Theory]
    [InlineData("width")]
    [InlineData("height")]
    [InlineData("pixels")]
    [InlineData("frames")]
    public void A_page_past_a_limit_is_refused_when_the_file_is_identified(string limit)
    {
        DecodeLimits limits = limit switch
        {
            "width" => new DecodeLimits { MaxWidth = 39 },
            "height" => new DecodeLimits { MaxHeight = 50 },
            "pixels" => new DecodeLimits { MaxPixels = (40 * 30) - 1 },
            _ => new DecodeLimits { MaxFrames = 1 },
        };

        // Pages of 40 by 30 and 23 by 51 pixels.
        Assert.Throws<ImageLimitExceededException>(() =>
            Codec.Identify(ByteSource.FromMemory(Case("pages-interleaved.jb2")), limits, CancellationToken.None)
        );
    }

    // Each of a few pages has the whole of MaxDecompressedBytes: the two of this file pass together where either passes
    // alone.
    [Fact]
    public void Pages_do_not_share_their_budget()
    {
        byte[] file = Case("pages-interleaved.jb2");
        long least = Math.Max(LeastBudget(file, 0), LeastBudget(file, 1));

        Decode(file, new DecodeLimits { MaxDecompressedBytes = least }, CancellationToken.None);

        Assert.Throws<ImageLimitExceededException>(() =>
            Decode(file, new DecodeLimits { MaxDecompressedBytes = least - 1 }, CancellationToken.None)
        );
    }

    // Pages of 2,000 by 2,000 pixels cost their pixels, eight to a byte, and each 640 units and 8 a row besides, and 2,048
    // for its one segment. All pay again for the headers that opening the file read, which count once.
    [Theory]
    [InlineData(8, 8)]
    [InlineData(12, 8)]
    public void The_pages_of_a_call_cost_eight_times_the_limit_at_most(int pages, int delivered)
    {
        byte[] file = File([.. Enumerable.Range(1, pages).Select(page => PageInformation((uint)page, (uint)page, 2_000, 2_000))]);
        long opening = 2_048 * pages;
        long limit = opening + 2_048 + 640 + (2_000 * 2_008);
        var limits = new DecodeLimits { MaxDecompressedBytes = limit };
        int begun = 0;
        var sink = new CallbackSink(() => { }, () => begun++);
        void Frames() =>
            Codec.DecodeFrames(
                ByteSource.FromMemory(file),
                new DecodeRequest { Limits = limits },
                sink,
                TestContext.Current.CancellationToken
            );

        if (pages == delivered)
        {
            Frames();
        }
        else
        {
            ImageLimitExceededException refusal = Assert.Throws<ImageLimitExceededException>(Frames);
            Assert.Equal(
                $"The pages of the JBIG2 file cost more than 8 times {limit} bytes of decoding together.",
                refusal.Message
            );
        }

        Assert.Equal(delivered, begun);

        // A page of its own costs what it costs.
        var last = new DecodeRequest { Frame = pages - 1, Limits = limits };
        Codec.Decode(ByteSource.FromMemory(file), last, sink, TestContext.Current.CancellationToken);
        Assert.Throws<ImageLimitExceededException>(() =>
            Codec.Decode(
                ByteSource.FromMemory(file),
                last with
                {
                    Limits = limits with { MaxDecompressedBytes = limit - 1 },
                },
                sink,
                TestContext.Current.CancellationToken
            )
        );
    }

    // Pages of 512 by 512 pixels use one dictionary, whose symbol of 1,024 by 1,024 pixels takes most of a page's budget:
    // 1,070,721 units, and each page 279,113 of its own and 2,048 for every segment of the file. The dictionary and 39 pages
    // cost 11,956,128 of the call's 8 * 1,511,626 units, and so the last ones pass with less than a page's budget left.
    // With 40 they cost 12,235,241 of 8 * 1,515,722.
    [Theory]
    [InlineData(39, 39)]
    [InlineData(40, 39)]
    public void A_shared_dictionary_counts_to_each_page_and_once_to_the_call(int pages, int delivered)
    {
        byte[] dictionary = Convert.FromHexString("0C0002FF000000010000000109DA2CCA1554FF7FFF7FBAFF7FFFAC");
        byte[] file = File([
            Segment(1, 0, 0, [], dictionary),
            .. Enumerable
                .Range(1, pages)
                .SelectMany(page =>
                    (byte[][])
                        [
                            PageInformation((uint)(10 * page), (uint)page, 512, 512),
                            TextRegion((uint)(10 * page) + 1, (uint)page, [1], Region(8, 8, 0, 0, Or), 0),
                        ]
                ),
        ]);
        long least = LeastBudget(file, pages - 1);
        int begun = 0;
        void Frames() =>
            Codec.DecodeFrames(
                ByteSource.FromMemory(file),
                new DecodeRequest { Limits = new DecodeLimits { MaxDecompressedBytes = least } },
                new CallbackSink(() => { }, () => begun++),
                TestContext.Current.CancellationToken
            );

        if (pages == delivered)
        {
            Frames();
        }
        else
        {
            ImageLimitExceededException refusal = Assert.Throws<ImageLimitExceededException>(Frames);
            Assert.StartsWith("The pages of the JBIG2 file cost more than 8 times", refusal.Message, StringComparison.Ordinal);
        }

        Assert.Equal(delivered, begun);
    }

    [Fact]
    public void Segments_past_the_limit_are_refused_when_the_file_is_identified()
    {
        byte[] file = Case("generic-t0-33x6.jb2");
        DecodeLimits limits = new() { MaxDecompressedBytes = 2_047 };

        ImageLimitExceededException refusal = Assert.Throws<ImageLimitExceededException>(() =>
            Codec.Identify(ByteSource.FromMemory(file), limits, CancellationToken.None)
        );

        Assert.Equal("The segments of the JBIG2 file cost more than 2047 bytes of decoding.", refusal.Message);
    }

    private static long LeastBudget(byte[] file, int page)
    {
        long low = 0;
        long high = 1 << 24;
        while (high - low > 1)
        {
            long middle = (low + high) / 2;
            var request = new DecodeRequest
            {
                Frame = page,
                Limits = new DecodeLimits { MaxDecompressedBytes = middle },
            };
            try
            {
                Codec.Decode(ByteSource.FromMemory(file), request, new CallbackSink(() => { }), CancellationToken.None);
                high = middle;
            }
            catch (ImageLimitExceededException)
            {
                low = middle;
            }
        }

        return high;
    }

    private static void Decode(byte[] file, DecodeLimits limits, CancellationToken cancellationToken) =>
        Codec.DecodeFrames(
            ByteSource.FromMemory(file),
            new DecodeRequest { Limits = limits },
            new CallbackSink(() => { }),
            cancellationToken
        );

    private sealed class CallbackSink(Action onRows, Action? onPage = null) : IFrameSink, IPixelSink
    {
        public IPixelSink BeginFrame(int index, TimeSpan delay) => this;

        public void Begin(ImageHeader header) => onPage?.Invoke();

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride) => onRows();
    }

    // Five bytes a read.
    private sealed class SlowSource(byte[] data, CancellationTokenSource cancellation, int cancelAfter) : IByteSource
    {
        public int Reads { get; private set; }

        public long Length => data.Length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            if (++Reads == cancelAfter)
            {
                cancellation.Cancel();
            }

            int count = Math.Min(Math.Min(5, destination.Length), data.Length - (int)offset);
            data.AsSpan((int)offset, count).CopyTo(destination);
            return count;
        }

        public void Dispose() => cancellation.Dispose();
    }
}

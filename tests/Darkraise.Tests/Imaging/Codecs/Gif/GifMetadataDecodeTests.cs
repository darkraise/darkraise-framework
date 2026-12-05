using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Gif;

public sealed class GifMetadataDecodeTests
{
    private static readonly GifCodec Codec = new();

    private static ImageInfo Identify(byte[] file, DecodeLimits? limits = null) =>
        Codec.Identify(ByteSource.FromMemory(file), limits ?? DecodeLimits.Default, CancellationToken.None);

    private static GifStreamBuilder Start() => new GifStreamBuilder().Header().Screen(4, 4, [0, 0, 0, 255, 255, 255]);

    private static byte[] WithFrame(GifStreamBuilder gif) => gif.Image(0, 0, 2, 2, [0, 1, 1, 0]).Trailer().Build();

    // Bytes that never read as a zero length when the walk follows them as sub-blocks: every byte is 0x20-0x7E.
    private static byte[] Packet(int length) => [.. Enumerable.Range(0, length).Select(i => (byte)(0x20 + i % 95))];

    private static byte[] Profile(int length) => [.. Enumerable.Range(0, length).Select(i => (byte)(i * 31 + 7))];

    [Theory]
    [InlineData("xmp-trailer")]
    [InlineData("xmp-no-trailer")]
    [InlineData("icc")]
    public void Xmp_and_icc_bytes_are_exact(string kind)
    {
        byte[] packet = Packet(600);
        byte[] profile = Profile(700);
        var gif = Start();
        byte[] file = kind switch
        {
            "xmp-trailer" => WithFrame(gif.Xmp(packet)),
            "xmp-no-trailer" => WithFrame(gif.Application("XMP DataXMP", GifStreamBuilder.SubBlocks(packet))),
            _ => WithFrame(gif.Icc(profile)),
        };

        ImageInfo info = Identify(file);

        switch (kind)
        {
            case "xmp-trailer":
                Assert.Equal(packet, info.Xmp);
                Assert.Null(info.IccProfile);
                break;
            case "xmp-no-trailer":
                Assert.Equal(GifStreamBuilder.SubBlocks(packet), info.Xmp);
                break;
            default:
                Assert.Equal(profile, info.IccProfile);
                Assert.Null(info.Xmp);
                break;
        }
        Assert.Empty(info.Warnings);
    }

    [Fact]
    public void Second_xmp_is_skipped_without_allocation()
    {
        byte[] first = Packet(64 * 1024);
        byte[] second = [.. Packet(64 * 1024 + 1).Skip(1)];
        byte[] one = WithFrame(Start().Xmp(first));
        byte[] two = WithFrame(Start().Xmp(first).Xmp(second));

        (ImageInfo info, List<long> requests) = Allocations(two);

        Assert.Equal(first, info.Xmp);
        // The second block adds no request: walking it allocates nothing.
        Assert.Equal(Allocations(one).Requests, requests);
    }

    private static (ImageInfo Info, List<long> Requests) Allocations(byte[] file)
    {
        var requests = new List<long>();
        AllocationHook.Requested = requests.Add;
        try
        {
            return (Identify(file), requests);
        }
        finally
        {
            AllocationHook.Requested = null;
        }
    }

    [Theory]
    [InlineData("xmp", 2_000, 0)]
    [InlineData("icc", 0, 2_000)]
    [InlineData("sum", 1_200, 1_200)]
    public void Metadata_over_the_limit_throws_before_growing(string row, int xmpBytes, int iccBytes)
    {
        const long limit = 2_000 - 100;
        var gif = Start();
        if (xmpBytes > 0)
            gif.Application("XMP DataXMP", GifStreamBuilder.SubBlocks(Packet(xmpBytes)));
        if (iccBytes > 0)
            gif.Icc(Profile(iccBytes));
        byte[] file = WithFrame(gif);
        long kept = 0;
        AllocationHook.Requested = bytes =>
        {
            if (bytes > 1_000)
                kept = Math.Max(kept, bytes);
        };
        try
        {
            Assert.Throws<ImageLimitExceededException>(() =>
                Identify(file, DecodeLimits.Default with { MaxMetadataBytes = limit })
            );
        }
        finally
        {
            AllocationHook.Requested = null;
        }
        Assert.True(kept <= limit, $"{row}: an allocation of {kept} bytes passed the limit of {limit}");
        Assert.Equal(1, Identify(file, DecodeLimits.Default with { MaxMetadataBytes = 4_000 }).FrameCount);
    }

    [Fact]
    public void Partial_metadata_is_not_kept()
    {
        var gif = Start().Image(0, 0, 2, 2, [0, 1, 1, 0]).Icc(Profile(700));
        byte[] file = gif.Cut(gif.Length - 100);

        ImageInfo info = Identify(file);

        Assert.Null(info.IccProfile);
        Assert.Equal(1, info.FrameCount);
        Assert.Equal("gif.truncated", Assert.Single(info.Warnings).Code);
        Assert.Equal(Profile(700), Identify(gif.Trailer().Build()).IccProfile);
    }

    [Fact]
    public void Metadata_assembly_checks_cancellation()
    {
        byte[] file = WithFrame(Start().Xmp(Packet(300 * 1024)));
        var checks = new List<long>();
        GifCheckpoints.Hook = (point, value) =>
        {
            if (point == GifCheckpoint.Metadata)
                checks.Add(value);
        };
        try
        {
            Identify(file);
        }
        finally
        {
            GifCheckpoints.Hook = null;
        }
        Assert.Equal(4, checks.Count);
        for (int i = 0; i < checks.Count; i++)
            Assert.InRange(checks[i], (i + 1) * 65_536L, (i + 1) * 65_536L + 256);

        using var cts = new CancellationTokenSource();
        int calls = 0;
        GifCheckpoints.Hook = (point, _) =>
        {
            if (point != GifCheckpoint.Metadata)
                return;
            calls++;
            cts.Cancel();
        };
        try
        {
            Assert.Throws<OperationCanceledException>(() =>
                Codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, cts.Token)
            );
        }
        finally
        {
            GifCheckpoints.Hook = null;
        }
        Assert.Equal(1, calls);
    }

    [Fact]
    public void Comment_extensions_are_skipped()
    {
        byte[] fake = [.. "XMP DataXMP"u8.ToArray(), .. "<a/>"u8.ToArray()];
        byte[] with = WithFrame(Start().Extension(0xFE, fake).Xmp("<b/>"u8));
        byte[] without = WithFrame(Start().Xmp("<b/>"u8));

        ImageInfo info = Identify(with);

        Assert.Equal("<b/>"u8.ToArray(), info.Xmp);
        Assert.Null(info.IccProfile);
        ImageInfo plain = Identify(without);
        Assert.Equal((plain.FrameCount, plain.Width, plain.Height), (info.FrameCount, info.Width, info.Height));
        Assert.Empty(info.Warnings);
    }
}

using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.WebP;

public sealed class Vp8LDecoderTests
{
    private static string Corpus(string relative) => VerificationAssets.Path(Path.Combine("conformance", "webp", relative));

    private static readonly Lazy<ConformanceManifest> Manifest = new(() => ConformanceManifest.Load(Corpus("manifest.json")));

    // The VP8L payload of one frame of a corpus case and that frame's sides.
    private static (byte[] Payload, int Width, int Height) Bitstream(string id, int index = 0)
    {
        byte[] file = File.ReadAllBytes(Corpus($"cases/{id}.webp"));
        using IByteSource source = ByteSource.FromMemory(file);
        WebPFrameRecord frame = WebPChunkWalker.Walk(source, DecodeLimits.Default, CancellationToken.None).Frames[index];
        Assert.True(frame.Lossless, $"{id} frame {index} holds no VP8L bitstream");
        return (file.AsSpan((int)frame.ImageOffset, frame.ImageSize).ToArray(), frame.Width, frame.Height);
    }

    private static uint[] Decode(
        byte[] data,
        int width,
        int height,
        Vp8LDecodeMode mode = Vp8LDecodeMode.Image,
        DecodeLimits? limits = null,
        CancellationToken token = default
    )
    {
        var argb = new uint[width * height];
        long charged = 0;
        Vp8LDecoder.Decode(
            data,
            width,
            height,
            argb,
            mode,
            false,
            limits ?? DecodeLimits.Default,
            ref charged,
            token,
            out int rows
        );
        Assert.Equal(height, rows);
        return argb;
    }

    // The lossless-cache and size- cases whose VP8L header announces no transform.
    public static TheoryData<string> UntransformedCases()
    {
        var data = new TheoryData<string>();
        foreach (var row in Manifest.Value.Cases)
        {
            if (
                !(
                    row.Id.StartsWith("lossless-cache", StringComparison.Ordinal)
                    || row.Id.StartsWith("size-", StringComparison.Ordinal)
                )
            )
                continue;
            byte[] file = File.ReadAllBytes(Corpus(row.Input));
            using IByteSource source = ByteSource.FromMemory(file);
            WebPFrameRecord frame = WebPChunkWalker.Walk(source, DecodeLimits.Default, CancellationToken.None).Frames[0];
            if (frame.Lossless && (file[frame.ImageOffset + 5] & 1) == 0)
                data.Add(row.Id);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(UntransformedCases))]
    public void Decodes_libwebp_lossless_without_transforms(string id)
    {
        (byte[] payload, int width, int height) = Bitstream(id);
        PixelBuffer reference = PamFile.Read(Corpus($"references/{id}-0.pam"));
        Assert.Equal((width, height), (reference.Width, reference.Height));

        uint[] argb = Decode(payload, width, height);

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                uint expected =
                    ((uint)(reference.SampleAt(x, y, 3) >> 8) << 24)
                    | ((uint)(reference.SampleAt(x, y, 0) >> 8) << 16)
                    | ((uint)(reference.SampleAt(x, y, 1) >> 8) << 8)
                    | (uint)(reference.SampleAt(x, y, 2) >> 8);
                Assert.True(
                    expected == argb[y * width + x],
                    $"{id} ({x}, {y}): 0x{argb[y * width + x]:x8}, expected 0x{expected:x8}"
                );
            }
        }
    }

    // A 1x4 image: green 5 as a literal, then (unless copyFirst) a 3-pixel copy at plane code 4, which maps to
    // distance 0 at width 1 and is clamped to 1.
    private static byte[] NarrowCopy(bool copyFirst)
    {
        var stream = new Vp8LTestStream()
            .Header(1, 4)
            .Bit(false)
            .Bit(false)
            .Bit(false)
            .NormalCode(280, (5, 1), (258, 1))
            .SimpleCode(0)
            .SimpleCode(0)
            .SimpleCode(0)
            .SimpleCode(3);
        if (copyFirst)
            stream.Bit(true);
        else
            stream.Bit(false).Bit(true);
        return stream.ToArray();
    }

    [Fact]
    public void Backward_reference_at_a_narrow_plane_distance()
    {
        Assert.Equal([0x500u, 0x500u, 0x500u, 0x500u], Decode(NarrowCopy(copyFirst: false), 1, 4));
    }

    public static TheoryData<string> InvalidStreams() =>
        [
            "r17-m-vp8l-invalid-code",
            "r17-m-vp8l-short",
            "r17-m-anim-vp8l-invalid",
            "halved lossless-cache4",
            "copy before the start",
        ];

    private static (byte[], int, int) Halved((byte[] Payload, int Width, int Height) stream) =>
        (stream.Payload[..(stream.Payload.Length / 2)], stream.Width, stream.Height);

    // The probe is excluded from the corpus (Ruling 17 (n)); webp_generate.py builds its frame 1 as the
    // r17-m-vp8l-invalid-code header followed by eight zero bytes.
    private static (byte[], int, int) AnimationFrameOne()
    {
        (byte[] invalid, int width, int height) = Bitstream("r17-m-vp8l-invalid-code");
        return ([.. invalid[..5], .. new byte[8]], width, height);
    }

    [Theory]
    [MemberData(nameof(InvalidStreams))]
    public void Invalid_code_and_short_data(string name)
    {
        (byte[] data, int width, int height, string cause) = name switch
        {
            "r17-m-vp8l-invalid-code" => (Bitstream(name), "Huffman code set is incomplete"),
            "r17-m-vp8l-short" => (Bitstream(name), "The VP8L bitstream ends inside"),
            "r17-m-anim-vp8l-invalid" => (AnimationFrameOne(), "Huffman code set is incomplete"),
            "halved lossless-cache4" => (Halved(Bitstream("lossless-cache4")), "The VP8L bitstream ends inside"),
            _ => ((NarrowCopy(copyFirst: true), 1, 4), "A VP8L backward reference at pixel 0"),
        }
            is var ((d, w, h), c)
            ? (d, w, h, c)
            : default;

        var refusal = Assert.Throws<MalformedFileException>(() => Decode(data, width, height));
        Assert.Contains(cause, refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Huffman_group_bound_before_building()
    {
        // A 4x4 image whose entropy image (precision 2, so one pixel) names group 65,535: red 255, green 255.
        byte[] data = new Vp8LTestStream()
            .Header(4, 4)
            .Bit(false)
            .Bit(false)
            .Bit(true)
            .Bits(0, 3)
            .Bit(false)
            .TrivialGroup(green: 255, red: 255)
            .TrivialGroup()
            .ToArray();
        long largest = 0;
        AllocationHook.Requested = bytes => largest = Math.Max(largest, bytes);
        try
        {
            Assert.Throws<ImageLimitExceededException>(() =>
                Decode(data, 4, 4, limits: new DecodeLimits { MaxDecompressedBytes = 1 << 20 })
            );
        }
        finally
        {
            AllocationHook.Requested = null;
        }
        Assert.True(largest <= 1024, $"a {largest}-byte buffer was requested before the refusal");
    }

    // A 4x4 image whose one-pixel entropy image names group 299 (red 1, green 43), so 300 groups are read.
    private static byte[] ThreeHundredGroups()
    {
        var stream = new Vp8LTestStream()
            .Header(4, 4)
            .Bit(false)
            .Bit(false)
            .Bit(true)
            .Bits(0, 3)
            .Bit(false)
            .TrivialGroup(green: 43, red: 1);
        for (int group = 0; group < 300; group++)
            stream.TrivialGroup(green: group % 256);
        return stream.ToArray();
    }

    [Fact]
    public void Checks_cancellation()
    {
        byte[] square = new Vp8LTestStream().Header(64, 64).Bit(false).Bit(false).Bit(false).TrivialGroup(green: 7).ToArray();
        var checks = new List<(WebPCheckpoint Checkpoint, long Value)>();
        WebPCheckpoints.Hook = (checkpoint, value) => checks.Add((checkpoint, value));
        try
        {
            Assert.All(Decode(square, 64, 64), pixel => Assert.Equal(0x700u, pixel));
            Assert.Equal([16L, 32, 48, 64], checks.Where(c => c.Checkpoint == WebPCheckpoint.Vp8LRows).Select(c => c.Value));

            checks.Clear();
            Assert.All(Decode(ThreeHundredGroups(), 4, 4), pixel => Assert.Equal(299u % 256 << 8, pixel));
            Assert.Equal([256L], checks.Where(c => c.Checkpoint == WebPCheckpoint.Vp8LGroups).Select(c => c.Value));

            checks.Clear();
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            Assert.Throws<OperationCanceledException>(() => Decode(square, 64, 64, token: cancelled.Token));
            Assert.Throws<OperationCanceledException>(() => Decode(ThreeHundredGroups(), 4, 4, token: cancelled.Token));
            Assert.Empty(checks);
        }
        finally
        {
            WebPCheckpoints.Hook = null;
        }
    }

    [Fact]
    public void AlphaGreen_mode()
    {
        // No header: no transform, no colour cache, no entropy image; green takes 10 (code 0) or 200 (code 1).
        int[] greens = [200, 10, 10, 200, 200, 10, 10, 10, 200];
        var stream = new Vp8LTestStream()
            .Bit(false)
            .Bit(false)
            .Bit(false)
            .SimpleCode(10, 200)
            .SimpleCode(0)
            .SimpleCode(0)
            .SimpleCode(0)
            .SimpleCode(0);
        foreach (int green in greens)
            stream.Bit(green == 200);
        int created = WebPCodec.BitstreamDecodersCreated;

        uint[] argb = Decode(stream.ToArray(), 3, 3, Vp8LDecodeMode.AlphaGreen);

        Assert.Equal(greens, argb.Select(pixel => (int)(pixel >> 8) & 0xff));
        Assert.Equal(created + 1, WebPCodec.BitstreamDecodersCreated);
    }
}

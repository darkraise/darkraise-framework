using System.Runtime.InteropServices;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Heif;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Codecs.Avif;
using Xunit;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Imaging.Tests.Codecs.Heif;

// YuvToRgb against libavif's avifImageYUVToRGB on the yuv-to-rgb vectors (av1_vectors.c): every matrix, range, layout,
// depth pair and alpha mode, exactly, and libavif's refusals as UnsupportedFormatException.
public sealed class YuvToRgbTests
{
    public static TheoryData<int> Cases => Av1Vectors.Indexes("yuv-to-rgb");

    [Theory]
    [MemberData(nameof(Cases))]
    public void Matches_libavif(int index)
    {
        JsonElement vector = Av1Vectors.Load("yuv-to-rgb")[index];
        (YuvPlanes planes, YuvPlanes? alpha, bool premultiplied, CicpColour colour) = Inputs(vector.GetProperty("in"));
        JsonElement output = vector.GetProperty("out");
        var sink = new MemoryPixelSink();
        if (output.TryGetProperty("refused", out _))
        {
            Assert.Throws<UnsupportedFormatException>(() => Convert(planes, alpha, premultiplied, colour, sink));
            Assert.Null(sink.Header);
            return;
        }

        Convert(planes, alpha, premultiplied, colour, sink);

        int channels = output.GetProperty("channels").GetInt32();
        bool wide = output.GetProperty("rgb_depth").GetInt32() == 16;
        Assert.Equal(YuvToRgb.OutputFormat(planes.Layout, planes.LumaDepth, alpha is not null), sink.Header!.Format);
        Assert.Equal(channels, sink.Header.Format.ChannelCount);
        Assert.Equal(Ints(output.GetProperty("pixels")), Samples(sink.Pixels, wide));
    }

    // A clean aperture and a region select from the whole conversion: chroma upsampling reads past the crop's edges.
    [Fact]
    public void Crops_after_converting_and_delivers_the_region()
    {
        JsonElement vector = Av1Vectors
            .Load("yuv-to-rgb")
            .First(v =>
            {
                JsonElement input = v.GetProperty("in");
                return input.GetProperty("layout").GetString() == "420"
                    && input.GetProperty("alpha").GetString() == "limited"
                    && input.GetProperty("premultiplied").GetInt32() == 1
                    && input.GetProperty("luma_depth").GetInt32() == 10;
            });
        (YuvPlanes planes, YuvPlanes? alpha, bool premultiplied, CicpColour colour) = Inputs(vector.GetProperty("in"));
        var whole = new MemoryPixelSink();
        Convert(planes, alpha, premultiplied, colour, whole);

        var crop = new RectI(3, 1, 11, 6);
        var region = new RectI(2, 3, 20, 20);
        var part = new MemoryPixelSink();
        YuvToRgb.Convert(planes, alpha, premultiplied, colour, new HeifTransforms(crop, 6), region, [1, 2], part, default);

        Assert.Equal(new SizeI(11, 6), part.Size);
        Assert.Equal(new RectI(2, 3, 9, 3), part.Header!.Extent);
        Assert.Equal(6, part.ExifOrientation);
        Assert.Equal(new byte[] { 1, 2 }, part.Header.IccProfile);
        int pixel = whole.Header!.Format.BytesPerPixel(0);
        int wholeStride = planes.Width * pixel;
        for (int y = 0; y < 3; y++)
        {
            int from = ((crop.Y + 3 + y) * wholeStride) + ((crop.X + 2) * pixel);
            Assert.Equal(whole.Pixels.AsSpan(from, 9 * pixel).ToArray(), part.Pixels.AsSpan(y * 9 * pixel, 9 * pixel).ToArray());
        }
    }

    [Fact]
    public void Refuses_alpha_of_another_size_or_depth()
    {
        var planes = Solid(8, 4, 4);
        var colour = new CicpColour(1, 13, 6, true);
        var sink = new MemoryPixelSink();
        Assert.Throws<UnsupportedFormatException>(() => Convert(planes, Solid(8, 4, 2), false, colour, sink));
        Assert.Throws<UnsupportedFormatException>(() => Convert(planes, Solid(10, 4, 4), false, colour, sink));
        Assert.Null(sink.Header);
    }

    [Fact]
    public void Checks_cancellation_per_band()
    {
        var planes = Solid(8, 4, 40);
        var colour = new CicpColour(1, 13, 6, true);
        var seen = new List<long>();
        using var source = new CancellationTokenSource();
        CodecCheckpoints.Hook = (id, position) =>
        {
            if (id != CodecCheckpoints.HeifConvertBand)
                return;
            seen.Add(position);
            if (seen.Count == 2)
                source.Cancel();
        };
        try
        {
            var sink = new MemoryPixelSink();
            Assert.Throws<OperationCanceledException>(() =>
                YuvToRgb.Convert(planes, null, false, colour, new HeifTransforms(null, 1), null, null, sink, source.Token)
            );
            Assert.Equal([0L, 16L], seen);
            Assert.Equal(32, sink.RowsWritten);
        }
        finally
        {
            CodecCheckpoints.Hook = null;
        }
    }

    private static void Convert(
        YuvPlanes planes,
        YuvPlanes? alpha,
        bool premultiplied,
        CicpColour colour,
        MemoryPixelSink sink
    ) => YuvToRgb.Convert(planes, alpha, premultiplied, colour, new HeifTransforms(null, 1), null, null, sink, default);

    private static YuvPlanes Solid(int depth, int width, int height) =>
        new(width, height, YuvLayout.Mono, depth, depth, new ushort[width * height], null, null, null, true);

    private static (YuvPlanes Planes, YuvPlanes? Alpha, bool Premultiplied, CicpColour Colour) Inputs(JsonElement input)
    {
        int width = input.GetProperty("width").GetInt32();
        int height = input.GetProperty("height").GetInt32();
        YuvLayout layout = input.GetProperty("layout").GetString() switch
        {
            "420" => YuvLayout.Y420,
            "422" => YuvLayout.Y422,
            "444" => YuvLayout.Y444,
            _ => YuvLayout.Mono,
        };
        int luma = input.GetProperty("luma_depth").GetInt32();
        int chroma = input.GetProperty("chroma_depth").GetInt32();
        bool full = input.GetProperty("range").GetString() == "full";
        ushort[]? u = input.TryGetProperty("u", out JsonElement uValues) ? Shorts(uValues) : null;
        ushort[]? v = input.TryGetProperty("v", out JsonElement vValues) ? Shorts(vValues) : null;
        var colour = new CicpColour(input.GetProperty("primaries").GetInt32(), 13, input.GetProperty("matrix").GetInt32(), full);
        var planes = new YuvPlanes(width, height, layout, luma, chroma, Shorts(input.GetProperty("y")), u, v, null, full);
        string alphaMode = input.GetProperty("alpha").GetString()!;
        YuvPlanes? alpha =
            alphaMode == "none"
                ? null
                : new YuvPlanes(
                    width,
                    height,
                    YuvLayout.Mono,
                    luma,
                    luma,
                    Shorts(input.GetProperty("a")),
                    null,
                    null,
                    null,
                    alphaMode == "full"
                );
        return (planes, alpha, input.GetProperty("premultiplied").GetInt32() == 1, colour);
    }

    private static int[] Samples(byte[] pixels, bool wide) =>
        wide ? [.. MemoryMarshal.Cast<byte, ushort>(pixels).ToArray().Select(s => (int)s)] : [.. pixels.Select(b => (int)b)];

    private static ushort[] Shorts(JsonElement values) => [.. values.EnumerateArray().Select(e => (ushort)e.GetInt32())];

    private static int[] Ints(JsonElement values) => [.. values.EnumerateArray().Select(e => e.GetInt32())];
}

using System.Runtime.InteropServices;
using System.Text.Json;
using Darkraise.Imaging.Codecs.Jpeg2000;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Tests.Codecs.Jpeg2000;

public sealed class WaveletTests
{
    private static readonly SimdWidth[] Widths = [SimdWidth.Scalar, SimdWidth.V128, SimdWidth.V256];

    public static TheoryData<string> RecordedPlanes =>
        [.. new[] { "inverse53", "inverse97", "forward53", "forward97" }.SelectMany(Jpeg2000Assets.VectorIds)];

    [Fact]
    public void The_recorded_planes_cover_all_four_transforms() => Assert.Equal(19, RecordedPlanes.Count);

    [Theory]
    [MemberData(nameof(RecordedPlanes))]
    public void A_recorded_plane_gives_the_recorded_result_at_every_vector_width(string id)
    {
        JsonElement vector = Jpeg2000Assets.Vector(id);
        string kind = vector.GetProperty("kind").GetString()!;
        TileComponentLayout component = Component([
            .. vector
                .GetProperty("resolutions")
                .EnumerateArray()
                .Select(area => Area([.. area.EnumerateArray().Select(edge => edge.GetInt32())])),
        ]);

        foreach (SimdWidth width in Widths)
        {
            int[] plane = Jpeg2000Assets.Values(vector, "input");
            Transform(kind, plane, component, component.Resolutions.Count - 1, width);

            Assert.Equal(vector.GetProperty("resultLength").GetInt32(), plane.Length * sizeof(int));
            Assert.Equal((width, vector.GetProperty("resultSha256").GetString()), (width, Jpeg2000Assets.Hash(plane)));
        }
    }

    // A 200x95 plane whose first sample has odd coordinates, wide enough for several groups of columns and a rest. The
    // hashes are those of opj_dwt_decode, opj_dwt_decode_real, opj_dwt_encode and opj_dwt_encode_real on the same input.
    [Theory]
    [InlineData("inverse53", 4, "3df1542856f4ec829dad6934e4fd5317d82c844abf5ba32ec2e61d4cca3e78d8")]
    [InlineData("inverse97", 4, "63119ff9674ac0213eaa1dc5d097a695a9ae382318ff929c5406bf1cd54287e5")]
    [InlineData("forward53", 4, "0f3acd416dc9a7aa62e655a0d0931b21069b5af58d999bcc7e45e285cc428e65")]
    [InlineData("forward97", 4, "da3ad9ae974dd8c92d02cb5b1a74d1a2f14e36624a028936965e9fe205b3a9d7")]
    [InlineData("inverse53", 2, "41d9d5905eb1fa2156c2702b090a1aa0ddf33175a2d90ea11f8501340e0df12c")]
    [InlineData("inverse97", 2, "f5ace064003801740ae9fb1424aa0ec90feb75dd1cbe79a567c5977fac749bcb")]
    public void A_plane_at_an_odd_origin_gives_the_result_of_the_reference(string kind, int levels, string sha256)
    {
        TileComponentLayout component = Halvings(4, 5, 3, 205, 98);

        foreach (SimdWidth width in Widths)
        {
            int[] plane = Noise(200 * 95, asFloats: kind.EndsWith("97", StringComparison.Ordinal));
            Transform(kind, plane, component, levels, width);

            Assert.Equal((width, sha256), (width, Jpeg2000Assets.Hash(plane)));
        }
    }

    [Theory]
    [InlineData(0, 0, 1, 1)]
    [InlineData(1, 1, 2, 2)]
    [InlineData(1, 0, 2, 40)]
    [InlineData(33, 0, 34, 40)]
    [InlineData(0, 33, 40, 34)]
    [InlineData(3, 5, 5, 7)]
    [InlineData(7, 9, 150, 77)]
    public void The_reversible_transforms_undo_each_other(int x0, int y0, int x1, int y1)
    {
        TileComponentLayout component = Halvings(6, x0, y0, x1, y1);
        int[] picture = Noise((x1 - x0) * (y1 - y0), asFloats: false);
        int[] plane = [.. picture];

        Wavelet.Forward53(plane, component, CancellationToken.None);
        Wavelet.Inverse53(plane, component, 6, CancellationToken.None);

        Assert.Equal(picture, plane);
    }

    [Fact]
    public void A_single_sample_at_an_odd_place_is_halved_by_the_inverse_and_doubled_by_the_forward_transform()
    {
        TileComponentLayout odd = Halvings(1, 5, 0, 6, 2);
        TileComponentLayout even = Halvings(1, 4, 0, 5, 2);
        int[] halved = [-7, 0];
        int[] kept = [-7, 0];
        int[] doubled = [5, 5];

        Wavelet.Inverse53(halved, odd, 1, CancellationToken.None);
        Wavelet.Inverse53(kept, even, 1, CancellationToken.None);
        Wavelet.Forward53(doubled, odd, CancellationToken.None);

        Assert.Equal([-3, -3], halved);
        Assert.Equal([-7, -7], kept);
        Assert.Equal([10, 0], doubled);
    }

    // ITU-T T.800 F.4.6: a row or column of one sample at an odd place is high-pass and twice the sample.
    // opj_dwt_encode_real of OpenJPEG 2.5.4 keeps it as it is.
    [Theory]
    [InlineData(4, 4, 6)]
    [InlineData(5, 4, 12)]
    [InlineData(4, 5, 12)]
    [InlineData(5, 5, 24)]
    public void Both_forward_transforms_double_a_single_sample_for_each_odd_coordinate(int x, int y, int expected)
    {
        TileComponentLayout component = Halvings(1, x, y, x + 1, y + 1);
        int[] whole = [6];
        float[] real = [6];

        Wavelet.Forward53(whole, component, CancellationToken.None);
        Wavelet.Forward97(real, component, CancellationToken.None);

        Assert.Equal([expected], whole);
        Assert.Equal([expected], real);
    }

    [Fact]
    public void Cancellation_is_checked_once_in_64_rows_and_columns()
    {
        TileComponentLayout component = Halvings(1, 0, 0, 70, 130);
        using var source = new CancellationTokenSource();
        var values = new List<long>();
        Jpeg2000Checkpoints.Hook = (checkpoint, value) =>
        {
            Assert.Equal(Jpeg2000Checkpoint.Wavelet, checkpoint);
            values.Add(value);
        };
        try
        {
            Wavelet.Inverse53(new int[70 * 130], component, 1, source.Token);
            Assert.Equal([0, 64, 128, 0, 64], values);

            values.Clear();
            Wavelet.Forward97(new float[70 * 130], component, source.Token);
            Assert.Equal([0, 64, 0, 64, 128], values);

            Jpeg2000Checkpoints.Hook = (_, value) =>
            {
                if (value == 64)
                    source.Cancel();
            };
            Assert.Throws<OperationCanceledException>(() => Wavelet.Inverse53(new int[70 * 130], component, 1, source.Token));
        }
        finally
        {
            Jpeg2000Checkpoints.Hook = null;
        }
    }

    // The tables of opj_dwt_getnorm and opj_dwt_getnorm_real, and what they answer past their ends.
    [Theory]
    [InlineData(true, 0, 0, 1.0)]
    [InlineData(true, 9, 0, 341.3)]
    [InlineData(true, 32, 0, 341.3)]
    [InlineData(true, 0, 1, 1.038)]
    [InlineData(true, 3, 2, 5.703)]
    [InlineData(true, 32, 2, 180.9)]
    [InlineData(true, 0, 3, .7186)]
    [InlineData(true, 9, 3, 95.93)]
    [InlineData(false, 5, 0, 33.84)]
    [InlineData(false, 32, 0, 540.9)]
    [InlineData(false, 1, 1, 3.989)]
    [InlineData(false, 9, 2, 549.0)]
    [InlineData(false, 2, 3, 8.307)]
    public void The_norms_are_those_of_the_reference(bool reversible, int level, int orientation, double norm) =>
        Assert.Equal(norm, Wavelet.Norm(reversible, level, (BandOrientation)orientation));

    // A linear congruential sequence of -256 to 255, or the bits of 0.37 times that.
    private static int[] Noise(int count, bool asFloats)
    {
        int[] values = new int[count];
        uint state = 12345;
        for (int i = 0; i < count; i++)
        {
            state = (state * 1103515245) + 12345;
            int value = (int)((state >> 16) % 512) - 256;
            values[i] = asFloats ? BitConverter.SingleToInt32Bits(value * 0.37f) : value;
        }

        return values;
    }

    private static void Transform(string kind, int[] plane, TileComponentLayout component, int levels, SimdWidth width)
    {
        Span<float> floats = MemoryMarshal.Cast<int, float>(plane.AsSpan());
        switch (kind)
        {
            case "inverse53":
                Wavelet.Inverse53(plane, component, levels, width, CancellationToken.None);
                break;
            case "inverse97":
                Wavelet.Inverse97(floats, component, levels, width, CancellationToken.None);
                break;
            case "forward53":
                Wavelet.Forward53(plane, component, width, CancellationToken.None);
                break;
            default:
                Wavelet.Forward97(floats, component, width, CancellationToken.None);
                break;
        }
    }

    // The resolutions of a tile-component that covers the given area (equation B-14), coarsest first.
    private static TileComponentLayout Halvings(int levels, int x0, int y0, int x1, int y1) =>
        Component([
            .. Enumerable
                .Range(0, levels + 1)
                .Select(index => levels - index)
                .Select(level => Area([Halve(x0, level), Halve(y0, level), Halve(x1, level), Halve(y1, level)])),
        ]);

    private static int Halve(int value, int level) => (value + (1 << level) - 1) >> level;

    private static RectI Area(int[] edges) => new(edges[0], edges[1], edges[2] - edges[0], edges[3] - edges[1]);

    private static TileComponentLayout Component(RectI[] resolutions) =>
        new()
        {
            Coding = new ComponentCoding
            {
                Levels = resolutions.Length - 1,
                BlockWidthLog2 = 6,
                BlockHeightLog2 = 6,
                Style = BlockStyle.None,
                Reversible = true,
                Precincts = [],
                Quantization = QuantizationStyle.None,
                GuardBits = 2,
                Steps = [],
            },
            Resolutions =
            [
                .. resolutions.Select(area => new ResolutionLayout
                {
                    Area = area,
                    PrecinctsWide = 1,
                    PrecinctsHigh = 1,
                    Bands = [],
                }),
            ],
        };
}

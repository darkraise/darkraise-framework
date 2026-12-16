using System.Text.Json;
using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Filters;
using Darkraise.Imaging.Codecs.Avif.Av1.Simd;
using Darkraise.Imaging.Pixels;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// Film grain against libaom's av1_add_film_grain (av1-vectors/film-grain.json): every layout at depths 8, 10 and 12,
// sizes odd and even over one to four 32-row bands, and parameters across their coded ranges, at every SIMD width. The
// stream rows hold it on decoded frames; these hold the layouts and sizes no stream row has.
public sealed class FilmGrainTests
{
    private const string Kernel = "film-grain";

    public static TheoryData<int> Cases => Av1Vectors.Indexes(Kernel);

    [Theory]
    [MemberData(nameof(Cases))]
    public void Grain_matches_libaom_at_every_width(int index)
    {
        JsonElement vector = Av1Vectors.Load(Kernel)[index];
        JsonElement input = vector.GetProperty("in");
        JsonElement output = vector.GetProperty("out");
        Av1Picture picture = Picture(input);
        FilmGrainParams grain = Params(input.GetProperty("grain"));
        int matrix = input.GetProperty("identity").GetInt32() == 1 ? 0 : 1;
        foreach (SimdWidth width in new[] { SimdWidth.Scalar, SimdWidth.V128, SimdWidth.V256 })
        {
            Av1Picture grained;
            using (Av1Simd.Force(width))
                grained = FilmGrain.Apply(picture, grain, matrix, CancellationToken.None);
            string where = $"case {index} at {width}";
            Assert.True(Hash(grained.Y) == output.GetProperty("y").GetString(), $"{where}: Y differs");
            Assert.True(Hash(grained.U) == output.GetProperty("u").GetString(), $"{where}: U differs");
            Assert.True(Hash(grained.V) == output.GetProperty("v").GetString(), $"{where}: V differs");
        }
    }

    [Fact]
    public void Params_that_apply_no_grain_return_the_picture_itself()
    {
        Av1Picture picture = Picture(Av1Vectors.Load(Kernel)[1].GetProperty("in"));
        var grain = new FilmGrainParams { ApplyGrain = false };

        Assert.Same(picture, FilmGrain.Apply(picture, grain, 1, CancellationToken.None));
    }

    // A reference slot may hold the decoded picture: grain goes into new planes.
    [Fact]
    public void Grain_leaves_the_source_planes_unchanged()
    {
        JsonElement input = Av1Vectors.Load(Kernel)[1].GetProperty("in");
        Av1Picture picture = Picture(input);
        ushort[][] before = [.. new[] { picture.Y, picture.U!, picture.V! }.Select(p => (ushort[])p.Samples.Clone())];

        Av1Picture grained = FilmGrain.Apply(picture, Params(input.GetProperty("grain")), 1, CancellationToken.None);

        Assert.NotSame(picture.Y, grained.Y);
        Assert.Equal(before[0], picture.Y.Samples);
        Assert.Equal(before[1], picture.U!.Samples);
        Assert.Equal(before[2], picture.V!.Samples);
        Assert.NotEqual(before[0], grained.Y.Samples);
    }

    [Fact]
    public void A_cancelled_token_stops_before_the_first_band()
    {
        JsonElement input = Av1Vectors.Load(Kernel)[1].GetProperty("in");
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            FilmGrain.Apply(Picture(input), Params(input.GetProperty("grain")), 1, cancelled.Token)
        );
    }

    private static FilmGrainParams Params(JsonElement g) =>
        new()
        {
            ApplyGrain = true,
            UpdateGrain = true,
            GrainSeed = g.GetProperty("seed").GetInt32(),
            PointsY = Points(g.GetProperty("y")),
            PointsCb = Points(g.GetProperty("cb")),
            PointsCr = Points(g.GetProperty("cr")),
            ChromaScalingFromLuma = g.GetProperty("csfl").GetInt32() == 1,
            ScalingShift = g.GetProperty("scaling_shift").GetInt32(),
            ArCoeffLag = g.GetProperty("lag").GetInt32(),
            ArCoeffsY = Ints(g.GetProperty("ar_y")),
            ArCoeffsCb = Ints(g.GetProperty("ar_cb")),
            ArCoeffsCr = Ints(g.GetProperty("ar_cr")),
            ArCoeffShift = g.GetProperty("ar_shift").GetInt32(),
            GrainScaleShift = g.GetProperty("grain_scale_shift").GetInt32(),
            CbMult = g.GetProperty("cb_mult").GetInt32(),
            CbLumaMult = g.GetProperty("cb_luma_mult").GetInt32(),
            CbOffset = g.GetProperty("cb_offset").GetInt32(),
            CrMult = g.GetProperty("cr_mult").GetInt32(),
            CrLumaMult = g.GetProperty("cr_luma_mult").GetInt32(),
            CrOffset = g.GetProperty("cr_offset").GetInt32(),
            OverlapFlag = g.GetProperty("overlap").GetInt32() == 1,
            ClipToRestrictedRange = g.GetProperty("clip").GetInt32() == 1,
        };

    private static (int Value, int Scaling)[] Points(JsonElement points) =>
        [.. points.EnumerateArray().Select(p => (p[0].GetInt32(), p[1].GetInt32()))];

    private static int[] Ints(JsonElement values) => [.. values.EnumerateArray().Select(v => v.GetInt32())];

    // The generator's picture: seed(picture), then per plane a level and each sample row by row by the pattern.
    private static Av1Picture Picture(JsonElement input)
    {
        Av1ChromaLayout layout = input.GetProperty("layout").GetString() switch
        {
            "mono" => Av1ChromaLayout.Mono,
            "420" => Av1ChromaLayout.Y420,
            "422" => Av1ChromaLayout.Y422,
            _ => Av1ChromaLayout.Y444,
        };
        int depth = input.GetProperty("depth").GetInt32();
        int width = input.GetProperty("width").GetInt32();
        int height = input.GetProperty("height").GetInt32();
        int pattern = input.GetProperty("pattern").GetInt32();
        int maximum = (1 << depth) - 1;
        int subX = layout is Av1ChromaLayout.Y420 or Av1ChromaLayout.Y422 ? 1 : 0;
        int subY = layout == Av1ChromaLayout.Y420 ? 1 : 0;
        var random = new VectorRandom((ulong)input.GetProperty("picture").GetInt32());
        var planes = new Av1Plane?[3];
        for (int p = 0; p < (layout == Av1ChromaLayout.Mono ? 1 : 3); p++)
        {
            var plane = new Av1Plane(p == 0 ? width : (width + subX) >> subX, p == 0 ? height : (height + subY) >> subY, depth);
            int level = (int)random.Next((uint)maximum + 1);
            for (int i = 0; i < plane.Samples.Length; i++)
            {
                int v = pattern switch
                {
                    0 => (int)random.Next((uint)maximum + 1),
                    1 => random.Next(2) != 0 ? maximum : 0,
                    _ => level + (int)random.Next(17) - 8,
                };
                plane.Samples[i] = (ushort)Math.Clamp(v, 0, maximum);
            }

            planes[p] = plane;
        }

        return new Av1Picture(planes[0]!, planes[1], planes[2], layout);
    }

    // FNV-1a 64 over the samples, two little-endian bytes each.
    private static string? Hash(Av1Plane? plane)
    {
        if (plane is null)
            return null;
        ulong hash = 0xcbf29ce484222325;
        foreach (ushort sample in plane.Samples)
        {
            hash = (hash ^ (byte)sample) * 0x100000001b3;
            hash = (hash ^ (byte)(sample >> 8)) * 0x100000001b3;
        }

        return hash.ToString("x16", System.Globalization.CultureInfo.InvariantCulture);
    }

    // av1_vectors.c's seed and next: xorshift64 from a scrambled seed, bounded by the remainder.
    private sealed class VectorRandom(ulong seed)
    {
        private ulong _state = unchecked(seed * 0x9E3779B97F4A7C15UL + 1);

        internal uint Next(uint bound)
        {
            _state ^= _state << 13;
            _state ^= _state >> 7;
            _state ^= _state << 17;
            return (uint)((_state >> 11) % bound);
        }
    }
}

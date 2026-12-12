using System.Text.Json;
using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Filters;
using Darkraise.Imaging.Codecs.Avif.Av1.Quant;
using Darkraise.Imaging.Codecs.Avif.Av1.Rd;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// cdef.json: libaom's av1_cdef_filter_fb on seeded windows over every layout, strength, depth and frame edge;
// cdef-search.json: the CDEF parameters and unit indices libaom picks at speeds 6 and 9 for frames whose CDEF-off
// reconstruction, source and skip map it carries, with the hash of the frame CDEF-filtered, and speed 9's from-Q
// strengths over the quantizer range; speed-features.json: the pick methods the port follows.
public sealed class CdefTests
{
    public static TheoryData<int> FilterCases => Av1Vectors.Indexes("cdef");

    public static TheoryData<int> SearchCases => Av1Vectors.Indexes("cdef-search");

    [Theory]
    [MemberData(nameof(FilterCases))]
    public void Filter_matches_libaom(int index)
    {
        JsonElement vector = Av1Vectors.Load("cdef")[index];
        JsonElement input = vector.GetProperty("in");
        JsonElement output = vector.GetProperty("out");
        int pli = input.GetProperty("pli").GetInt32();
        int width = input.GetProperty("width").GetInt32();
        int height = input.GetProperty("height").GetInt32();
        ushort[] window = Hex16(input.GetProperty("window").GetString()!);
        var buffer = new ushort[Cdef.BufferSize];
        int windowWidth = width + 2 * Cdef.HBorder;
        for (int y = -Cdef.VBorder; y < height + Cdef.VBorder; y++)
        {
            for (int x = -Cdef.HBorder; x < width + Cdef.HBorder; x++)
                buffer[Cdef.Origin + y * Cdef.Stride + x] = window[(y + Cdef.VBorder) * windowWidth + x + Cdef.HBorder];
        }

        CdefBlock[] blocks = input
            .GetProperty("blocks")
            .EnumerateArray()
            .Select(b => new CdefBlock(b[0].GetInt32(), b[1].GetInt32()))
            .ToArray();
        var dir = new int[Cdef.Blocks * Cdef.Blocks];
        var variance = new int[Cdef.Blocks * Cdef.Blocks];
        if (pli > 0)
        {
            int[] given = Ints(input.GetProperty("dir"));
            for (int i = 0; i < blocks.Length; i++)
                dir[blocks[i].By * Cdef.Blocks + blocks[i].Bx] = given[i];
        }

        var dst = new ushort[width * height];
        bool dirInit = false;
        Cdef.FilterUnit(
            dst,
            0,
            width,
            buffer,
            input.GetProperty("xdec").GetInt32(),
            input.GetProperty("ydec").GetInt32(),
            dir,
            variance,
            search: false,
            ref dirInit,
            pli,
            blocks,
            input.GetProperty("level").GetInt32(),
            input.GetProperty("sec").GetInt32(),
            input.GetProperty("damping").GetInt32(),
            input.GetProperty("depth").GetInt32() - 8
        );

        Assert.Equal(Hex16(output.GetProperty("dst").GetString()!), dst);
        Assert.Equal(Ints(output.GetProperty("dir")), blocks.Select(b => dir[b.By * Cdef.Blocks + b.Bx]).ToArray());
        if (pli == 0)
            Assert.Equal(Ints(output.GetProperty("var")), blocks.Select(b => variance[b.By * Cdef.Blocks + b.Bx]).ToArray());
    }

    // The choice depends on no Av1Math site (the search's rate and distortion are integers, the from-Q pick rounds
    // single-precision polynomials), so it is held to libaom exactly; the CDEF-filtered frame is too.
    [Theory]
    [MemberData(nameof(SearchCases))]
    public void Strength_search_matches_libaom(int index)
    {
        JsonElement vector = Av1Vectors.Load("cdef-search")[index];
        JsonElement input = vector.GetProperty("in");
        JsonElement output = vector.GetProperty("out");
        int speed = input.GetProperty("speed").GetInt32();
        int depth = input.GetProperty("depth").GetInt32();
        int qindex = output.GetProperty("base_qindex").GetInt32();
        Assert.Equal(output.GetProperty("rdmult").GetInt32(), Av1Math.RdMult(Quantizer.DcStep(qindex, depth), depth));
        if (!input.TryGetProperty("y", out _))
        {
            AssertParams(output, CdefSearch.FromQ(qindex, depth, 1), chroma: true);
            return;
        }

        int width = input.GetProperty("width").GetInt32();
        int height = input.GetProperty("height").GetInt32();
        Av1ChromaLayout layout = Layout(input.GetProperty("layout").GetString()!);
        (int subX, int subY) = Av1SequenceHeader.Subsampling(layout);
        Av1Plane[] source = Planes(input, width, height, layout, subX, subY, depth);
        Av1Plane[] reconstruction = Planes(input.GetProperty("recon"), width, height, layout, subX, subY, depth);
        int miCols = FrameHeaderWriter.MiUnits(width);
        int miRows = FrameHeaderWriter.MiUnits(height);
        string skips = input.GetProperty("skip").GetString()!;
        bool Skip(int r, int c) => skips[r * miCols + c] == '1';
        int units = ((miRows + 15) / 16) * ((miCols + 15) / 16);

        CdefParams cdef =
            speed == 6
                ? CdefSearch.Search(
                    source,
                    reconstruction,
                    subX,
                    subY,
                    Skip,
                    miRows,
                    miCols,
                    depth,
                    qindex,
                    output.GetProperty("rdmult").GetInt32(),
                    CancellationToken.None
                )
                : CdefSearch.FromQ(qindex, depth, units);
        AssertParams(output, cdef, chroma: layout != Av1ChromaLayout.Mono);
        int[] expectedUnits = Ints(output.GetProperty("sb"));
        for (int unit = 0; unit < units; unit++)
        {
            if (expectedUnits[unit] >= 0)
                Assert.Equal(expectedUnits[unit], cdef.Units[unit]);
        }

        Cdef.Apply(reconstruction, subX, subY, cdef, Skip, miRows, miCols, depth, CancellationToken.None);
        ulong hash = TransformTests.Fnv.Offset;
        foreach (Av1Plane plane in reconstruction)
        {
            foreach (ushort sample in plane.Samples)
                hash = TransformTests.Fnv.Add(hash, sample, 2);
        }

        Assert.Equal(
            output.GetProperty("hash").GetString(),
            hash.ToString("x16", System.Globalization.CultureInfo.InvariantCulture)
        );
    }

    // A cancellation from inside the strength loop stops the search before the next strength is measured.
    [Fact]
    public void Search_checks_the_token()
    {
        var source = new[] { Noise(64, 0) };
        var reconstruction = new[] { Noise(64, 1) };
        using var cancellation = new CancellationTokenSource();
        var strengths = new List<int>();
        CdefSearch.StrengthHook = gi =>
        {
            strengths.Add(gi);
            if (strengths.Count == 2)
                cancellation.Cancel();
        };
        try
        {
            Assert.ThrowsAny<OperationCanceledException>(() =>
                CdefSearch.Search(source, reconstruction, 0, 0, (_, _) => false, 16, 16, 8, 120, 52717, cancellation.Token)
            );
        }
        finally
        {
            CdefSearch.StrengthHook = null;
        }

        Assert.Equal(new[] { 0, 1 }, strengths);
    }

    // The encoder searches at speed 6 and picks from Q at speed 9: libaom's all-intra speed features there are
    // CDEF_FAST_SEARCH_LVL4 and CDEF_PICK_FROM_Q, with no adaptive CDEF, once enable-cdef=1 sets CDEF_ALL.
    [Fact]
    public void Speed_features_select_the_ported_picks()
    {
        foreach (JsonElement vector in Av1Vectors.Load("speed-features"))
        {
            JsonElement output = vector.GetProperty("out");
            int speed = vector.GetProperty("in").GetProperty("speed").GetInt32();
            Assert.Equal(1, output.GetProperty("cdef_control").GetInt32());
            Assert.Equal(speed == 6 ? 4 : 6, output.GetProperty("lpf_sf.cdef_pick_method").GetInt32());
            Assert.Equal(0, output.GetProperty("lpf_sf.adaptive_cdef_mode").GetInt32());
        }
    }

    private static void AssertParams(JsonElement output, CdefParams cdef, bool chroma)
    {
        Assert.Equal(output.GetProperty("damping").GetInt32(), cdef.Damping);
        Assert.Equal(output.GetProperty("bits").GetInt32(), cdef.Bits);
        Assert.Equal(Ints(output.GetProperty("strengths")), cdef.Strengths);
        if (chroma)
            Assert.Equal(Ints(output.GetProperty("uv_strengths")), cdef.UvStrengths);
    }

    private static Av1ChromaLayout Layout(string name) =>
        name switch
        {
            "mono" => Av1ChromaLayout.Mono,
            "420" => Av1ChromaLayout.Y420,
            "422" => Av1ChromaLayout.Y422,
            _ => Av1ChromaLayout.Y444,
        };

    private static Av1Plane[] Planes(
        JsonElement element,
        int width,
        int height,
        Av1ChromaLayout layout,
        int subX,
        int subY,
        int depth
    )
    {
        int count = layout == Av1ChromaLayout.Mono ? 1 : 3;
        var planes = new Av1Plane[count];
        string[] names = ["y", "u", "v"];
        for (int p = 0; p < count; p++)
        {
            int w = p == 0 ? width : (width + subX) >> subX;
            int h = p == 0 ? height : (height + subY) >> subY;
            byte[] bytes = Convert.FromHexString(element.GetProperty(names[p]).GetString()!);
            var plane = new Av1Plane(w, h, depth);
            for (int i = 0; i < w * h; i++)
                plane.Samples[i] = depth > 8 ? (ushort)((bytes[2 * i] << 8) | bytes[2 * i + 1]) : bytes[i];
            planes[p] = plane;
        }

        return planes;
    }

    private static ushort[] Hex16(string hex)
    {
        var values = new ushort[hex.Length / 4];
        for (int i = 0; i < values.Length; i++)
            values[i] = Convert.ToUInt16(hex.Substring(4 * i, 4), 16);
        return values;
    }

    private static int[] Ints(JsonElement array) => array.EnumerateArray().Select(e => e.GetInt32()).ToArray();

    private static Av1Plane Noise(int side, int salt)
    {
        var plane = new Av1Plane(side, side, 8);
        uint state = (uint)(salt * 2654435761u + 12345u);
        for (int i = 0; i < plane.Samples.Length; i++)
        {
            state = state * 1664525u + 1013904223u;
            plane.Samples[i] = (ushort)(state >> 24);
        }

        return plane;
    }
}

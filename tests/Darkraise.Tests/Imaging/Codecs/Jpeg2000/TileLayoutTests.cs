using System.Globalization;
using System.Text;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg2000;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Tests.Codecs.Jpeg2000;

public class TileLayoutTests
{
    // A tile from 13, 9 to 77, 61 of ten-bit samples.
    private static readonly CodestreamHeader Header = new(
        new RectI(13, 9, 64, 52),
        new RectI(0, 0, 77, 61),
        [new CodestreamComponent(1, 1, 10, false)]
    );

    // Precincts of 8x8, 16x16 and 32x32 samples over blocks of 4x8.
    private static readonly ComponentCoding Coding = new()
    {
        Levels = 2,
        BlockWidthLog2 = 2,
        BlockHeightLog2 = 3,
        Style = BlockStyle.None,
        Reversible = false,
        Precincts = [(3, 3), (4, 4), (5, 5)],
        Quantization = QuantizationStyle.ScalarExpounded,
        GuardBits = 2,
        Steps = [new(12, 0x155), new(11, 0x2AA), new(11, 1), new(10, 0x7FF), new(10, 3), new(9, 0x400), new(9, 0)],
    };

    // OpenJPEG's opj_tcd_init_decode_tile for that header. A band: its corners, bit-planes and step as the bits of a
    // float; a precinct: its blocks across and down, then its corners.
    private const string Expected = """
        resolution 0: 4 3 20 16, 3x2
        LowLow: 4 3 20 16, 13 3E955000
         1x1 4 3 8 8, 2x1 8 3 16 8, 1x1 16 3 20 8
         1x1 4 8 8 16, 2x1 8 8 16 16, 1x1 16 8 20 16
        resolution 1: 7 5 39 31, 3x2
        HighLow: 3 3 19 16, 12 3F2AA000
         2x1 3 3 8 8, 2x1 8 3 16 8, 1x1 16 3 19 8
         2x1 3 8 8 16, 2x1 8 8 16 16, 1x1 16 8 19 16
        LowHigh: 4 2 20 15, 12 3F001000
         1x1 4 2 8 8, 2x1 8 2 16 8, 1x1 16 2 20 8
         1x1 4 8 8 15, 2x1 8 8 16 15, 1x1 16 8 20 15
        HighHigh: 3 2 19 15, 11 3FFFF000
         2x1 3 2 8 8, 2x1 8 2 16 8, 1x1 16 2 19 8
         2x1 3 8 8 15, 2x1 8 8 16 15, 1x1 16 8 19 15
        resolution 2: 13 9 77 61, 3x2
        HighLow: 6 5 38 31, 11 3F803000
         3x2 6 5 16 16, 4x2 16 5 32 16, 2x2 32 5 38 16
         3x2 6 16 16 31, 4x2 16 16 32 31, 2x2 32 16 38 31
        LowHigh: 7 4 39 30, 10 40400000
         3x2 7 4 16 16, 4x2 16 4 32 16, 2x2 32 4 39 16
         3x2 7 16 16 30, 4x2 16 16 32 30, 2x2 32 16 39 30
        HighHigh: 6 4 38 30, 10 40000000
         3x2 6 4 16 16, 4x2 16 4 32 16, 2x2 32 4 38 16
         3x2 6 16 16 30, 4x2 16 16 32 30, 2x2 32 16 38 30

        """;

    public static TheoryData<string> DecodedCases => [.. CodestreamBytes.Ids("decode")];

    [Fact]
    public void Precincts_that_begin_off_their_grid_are_cut_as_OpenJPEG_cuts_them()
    {
        TileLayout layout = Create(Header, Coding);

        var text = new StringBuilder();
        IReadOnlyList<ResolutionLayout> resolutions = Assert.Single(layout.Components).Resolutions;
        for (int r = 0; r < resolutions.Count; r++)
        {
            ResolutionLayout resolution = resolutions[r];
            text.Append(CultureInfo.InvariantCulture, $"resolution {r}: {Corners(resolution.Area)}, ");
            text.Append(CultureInfo.InvariantCulture, $"{resolution.PrecinctsWide}x{resolution.PrecinctsHigh}\n");
            foreach (BandLayout band in resolution.Bands)
            {
                text.Append(CultureInfo.InvariantCulture, $"{band.Orientation}: {Corners(band.Area)}, {band.BitPlanes} ");
                text.Append(CultureInfo.InvariantCulture, $"{BitConverter.SingleToUInt32Bits(band.StepSize):X8}\n");
                foreach (PrecinctLayout[] row in band.Precincts.Chunk(resolution.PrecinctsWide))
                    text.Append(' ')
                        .AppendJoin(", ", row.Select(p => $"{p.BlocksWide}x{p.BlocksHigh} {Corners(p.Area)}"))
                        .Append('\n');
            }
        }
        Assert.Equal(Expected.ReplaceLineEndings("\n"), text.ToString());
        Assert.Equal(144, layout.BlockCount);
        Assert.Equal(42, layout.PrecinctCount);
        Assert.Equal(new RectI(13, 9, 64, 52), layout.Area);
        Assert.Equal(new RectI(13, 9, 64, 52), layout.Components[0].Plane);

        static string Corners(RectI area) =>
            string.Create(CultureInfo.InvariantCulture, $"{area.X} {area.Y} {area.Right} {area.Bottom}");
    }

    [Fact]
    public void Blocks_are_cut_at_their_grid_and_at_the_precincts_edges()
    {
        BandLayout band = Create(Header, Coding).Components[0].Resolutions[2].Bands[0];

        Assert.Equal(
            [
                new RectI(6, 5, 2, 3),
                new RectI(8, 5, 4, 3),
                new RectI(12, 5, 4, 3),
                new RectI(6, 8, 2, 8),
                new RectI(8, 8, 4, 8),
                new RectI(12, 8, 4, 8),
            ],
            Enumerable.Range(0, 6).Select(i => band.BlockArea(band.Precincts[0], i))
        );
        Assert.Equal(new RectI(36, 24, 2, 7), band.BlockArea(band.Precincts[5], 3));
    }

    [Fact]
    public void Blocks_are_numbered_through_the_whole_tile()
    {
        CodestreamHeader header = Header with { Components = [Header.Components[0], Header.Components[0]] };
        TileLayout layout = Create(header, Coding, Coding);

        int next = 0;
        foreach (TileComponentLayout component in layout.Components)
        foreach (ResolutionLayout resolution in component.Resolutions)
        foreach (BandLayout band in resolution.Bands)
        foreach (PrecinctLayout precinct in band.Precincts)
        {
            Assert.Equal(next, precinct.FirstBlock);
            next += precinct.BlocksWide * precinct.BlocksHigh;
        }
        Assert.Equal(288, next);
        Assert.Equal(288, layout.BlockCount);
    }

    // The planes of the detail bands in the tile's coefficients: the low half of the resolution comes first.
    [Fact]
    public void Bands_lie_behind_the_resolution_below_in_the_plane()
    {
        IReadOnlyList<ResolutionLayout> resolutions = Create(Header, Coding).Components[0].Resolutions;
        Assert.Equal((0, 0), (resolutions[0].Bands[0].PlaneX, resolutions[0].Bands[0].PlaneY));
        Assert.Equal([(16, 0), (0, 13), (16, 13)], resolutions[1].Bands.Select(band => (band.PlaneX, band.PlaneY)));
        Assert.Equal([(32, 0), (0, 26), (32, 26)], resolutions[2].Bands.Select(band => (band.PlaneX, band.PlaneY)));
    }

    // opj_tcd_init_encode_tile gives a band its gain of 1 or 2 bits, which the decoder leaves to its inverse wavelet.
    [Fact]
    public void An_encoders_steps_include_the_gain_of_the_band()
    {
        IReadOnlyList<ResolutionLayout> resolutions = TileLayout
            .Create(Header, Tile(Coding), 0, true, null)
            .Components[0]
            .Resolutions;
        Assert.Equal(0x3E955000u, BitConverter.SingleToUInt32Bits(resolutions[0].Bands[0].StepSize));
        Assert.Equal(
            [0x3FAAA000u, 0x3F801000u, 0x40FFF000u],
            resolutions[1].Bands.Select(band => BitConverter.SingleToUInt32Bits(band.StepSize))
        );
    }

    [Fact]
    public void A_reversible_components_steps_are_one()
    {
        ComponentCoding coding = Coding with { Reversible = true, GuardBits = 0, Steps = new QuantizationStep[7] };
        foreach (BandLayout band in Create(Header, coding).Components[0].Resolutions.SelectMany(r => r.Bands))
        {
            Assert.Equal(1, band.StepSize);
            // Exponent 0 without guard bits, which a damaged header can hold.
            Assert.Equal(-1, band.BitPlanes);
        }
    }

    [Theory]
    [MemberData(nameof(DecodedCases))]
    public void The_tiles_of_a_corpus_file_fill_its_components(string id)
    {
        JsonElement[] expected = [.. CodestreamBytes.StoredDecode(id).GetProperty("components").EnumerateArray()];
        CodestreamIndex index = CodestreamBytes.ReadCase(id);
        TileLayout[] tiles =
        [
            .. index.Tiles.Select(
                (tile, i) => TileLayout.Create(index.Header, tile.Coding, i, false, new Jpeg2000Budget(DecodeLimits.Default))
            ),
        ];
        for (int c = 0; c < expected.Length; c++)
        {
            RectI[] planes = [.. tiles.Select(tile => tile.Components[c].Plane).Where(plane => plane.Width * plane.Height > 0)];
            int width = expected[c].GetProperty("w").GetInt32();
            int height = expected[c].GetProperty("h").GetInt32();
            int left = expected[c].GetProperty("x0").GetInt32();
            int top = expected[c].GetProperty("y0").GetInt32();
            Assert.Equal((left, top), (planes.Min(plane => plane.X), planes.Min(plane => plane.Y)));
            Assert.Equal((left + width, top + height), (planes.Max(plane => plane.Right), planes.Max(plane => plane.Bottom)));
            Assert.Equal((long)width * height, planes.Sum(plane => (long)plane.Width * plane.Height));
        }
    }

    [Fact]
    public void Coordinates_at_the_end_of_an_int_do_not_overflow()
    {
        var header = new CodestreamHeader(
            new RectI(2147483600, 2147483600, 47, 47),
            new RectI(0, 0, int.MaxValue, int.MaxValue),
            [new CodestreamComponent(1, 1, 8, false)]
        );
        ComponentCoding coding = Coding with
        {
            Levels = 1,
            BlockWidthLog2 = 6,
            BlockHeightLog2 = 6,
            Precincts = [(15, 15), (15, 15)],
        };
        ResolutionLayout[] resolutions = [.. Create(header, coding).Components[0].Resolutions];

        Assert.Equal(new RectI(1073741800, 1073741800, 24, 24), resolutions[0].Area);
        Assert.Equal(new RectI(2147483600, 2147483600, 47, 47), resolutions[1].Area);
        BandLayout highLow = resolutions[1].Bands[0];
        Assert.Equal(new RectI(1073741800, 1073741800, 23, 24), highLow.Area);
        PrecinctLayout precinct = Assert.Single(highLow.Precincts);
        Assert.Equal((1, 1), (precinct.BlocksWide, precinct.BlocksHigh));
        Assert.Equal(highLow.Area, highLow.BlockArea(precinct, 0));
    }

    [Fact]
    public void A_tile_without_samples_is_malformed()
    {
        // Every other column belongs to no sample, and the tiles are one column wide.
        var header = new CodestreamHeader(new RectI(0, 0, 8, 8), new RectI(0, 0, 1, 8), [new(2, 1, 8, false)]);
        Assert.Equal(new RectI(0, 0, 1, 8), Create(header, Coding).Components[0].Plane);
        Assert.Throws<MalformedFileException>(() => TileLayout.Create(header, Tile(Coding), 1, false, null));
    }

    [Fact]
    public void A_layout_is_charged_before_it_is_made()
    {
        var budget = new Jpeg2000Budget(new DecodeLimits { MaxDecompressedBytes = 14400 });
        TileLayout layout = TileLayout.Create(Header, Tile(Coding), 0, false, budget);
        // 144 blocks of 64 bytes, 42 precincts of 96 and 3 resolutions of 384.
        Assert.Equal(14400, budget.Held);
        Assert.Equal(14400, layout.ChargedBytes);

        budget = new Jpeg2000Budget(new DecodeLimits { MaxDecompressedBytes = 14399 });
        Assert.Throws<LimitExceededException>(() => TileLayout.Create(Header, Tile(Coding), 0, false, budget));
        Assert.Equal(0, budget.Held);
    }

    // The packets' reader refers to the trees from an array and has a record of 24 bytes for each block.
    [Fact]
    public void Its_making_stops_when_it_is_cancelled() =>
        Assert.Throws<OperationCanceledException>(() =>
            TileLayout.Create(Header, Tile(Coding), 0, false, null, new CancellationToken(true))
        );

    // The step of a band is looked up right before its precincts are laid out.
    [Fact]
    public void The_precincts_of_one_band_stop_when_it_is_cancelled()
    {
        using var cancellation = new CancellationTokenSource();
        TileCoding coding = Tile(Coding with { Levels = 0, Precincts = [(0, 0)], Steps = new CancellingSteps(cancellation) });
        Assert.Throws<OperationCanceledException>(() => TileLayout.Create(Header, coding, 0, false, null, cancellation.Token));
    }

    [Fact]
    public void Precincts_of_one_block_are_charged_with_their_trees()
    {
        var header = new CodestreamHeader(new RectI(0, 0, 64, 64), new RectI(0, 0, 64, 64), [new(1, 1, 8, false)]);
        TileCoding coding = Tile(Coding with { Levels = 0, Precincts = [(0, 0)] });
        var trees = new PrecinctTrees[4096];
        long before = GC.GetAllocatedBytesForCurrentThread();
        TileLayout layout = TileLayout.Create(header, coding, 0, false, null);
        for (int i = 0; i < trees.Length; i++)
            trees[i] = new PrecinctTrees(1, 1);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(4096, layout.PrecinctCount);
        Assert.Equal(4096, layout.BlockCount);
        Assert.InRange(allocated + 4096 * (8 + 24), 0, layout.ChargedBytes);
    }

    [Fact]
    public void Precincts_of_one_sample_over_a_huge_tile_are_refused_unmade()
    {
        var header = new CodestreamHeader(
            new RectI(0, 0, int.MaxValue, int.MaxValue),
            new RectI(0, 0, int.MaxValue, int.MaxValue),
            [new CodestreamComponent(1, 1, 8, false)]
        );
        ComponentCoding coding = Coding with { Levels = 0, Precincts = [(0, 0)] };
        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Throws<LimitExceededException>(() =>
            TileLayout.Create(header, Tile(coding), 0, false, new Jpeg2000Budget(DecodeLimits.Default))
        );
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 1 << 20);
    }

    private sealed class CancellingSteps(CancellationTokenSource cancellation) : IReadOnlyList<QuantizationStep>
    {
        public int Count => 1;

        public QuantizationStep this[int index]
        {
            get
            {
                cancellation.Cancel();
                return new QuantizationStep(8, 0);
            }
        }

        public IEnumerator<QuantizationStep> GetEnumerator() => throw new NotSupportedException();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private static TileLayout Create(CodestreamHeader header, params ComponentCoding[] components) =>
        TileLayout.Create(header, Tile(components), 0, false, null);

    private static TileCoding Tile(params ComponentCoding[] components) =>
        new()
        {
            Progression = Jpeg2000Progression.LayerResolution,
            Layers = 1,
            MultiComponentTransform = false,
            Components = components,
        };
}

using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Compression;
using Darkraise.Imaging.Formats.Raw.Dng;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Tests.Imaging.Codecs.Raw.Dng;

public class DngStructureTests
{
    // What tools/conformance/raw_generate.py writes into a case; the defaults are those of its dng() and of the format.
    private sealed record Expected
    {
        public SizeI Size { get; init; } = new(96, 80);
        public int Channels { get; init; } = 1;
        public int Bits { get; init; } = 16;
        public bool Float { get; init; }

        // Two or six digits a row; empty for a linear picture.
        public string Pattern { get; init; } = "0112";
        public double White { get; init; } = 65535;
        public double[] Black { get; init; } = [0];
        public int BlackSide { get; init; } = 1;
        public int Table { get; init; }
        public RectI? Active { get; init; }
        public RectI? Crop { get; init; }
        public SizeI? View { get; init; }
        public int Orientation { get; init; } = 1;
        public int Compression { get; init; } = 1;
        public int Predictor { get; init; } = 1;
        public SizeI? Segment { get; init; }
        public int Segments { get; init; } = 1;
        public (int Rows, int Columns) Interleave { get; init; } = (1, 1);
        public bool BigEndian { get; init; }
    }

    private static readonly Expected s_plain = new();
    private static readonly Expected s_rgb = new() { Channels = 3, Pattern = "" };
    private static readonly Expected s_jpeg14 = Integers(14) with { Compression = 7 };
    private static readonly Expected s_tiles = new()
    {
        Size = new SizeI(90, 70),
        Segment = new SizeI(32, 48),
        Segments = 6,
    };
    private static readonly Expected s_leveled = new() { Black = [1024], White = 15000 };
    private static readonly Expected s_real = Floats(32) with { Black = [200.5], White = 3800 };
    private static readonly Expected s_jxl = new() { Compression = 52546 };

    private static readonly Dictionary<string, Expected> s_expected = new()
    {
        ["none-8-le"] = Integers(8) with { Table = 256 },
        ["none-10-le"] = Integers(10),
        ["none-12-be"] = Integers(12) with { BigEndian = true },
        ["none-14-le"] = Integers(14),
        ["none-16-le"] = s_plain,
        ["none-16-be"] = s_plain with { BigEndian = true },
        ["none-linear-rgb16"] = s_rgb,
        ["none-linear-gray16"] = s_plain with { Pattern = "" },
        ["none-12-strips"] = Integers(12) with { Segment = new SizeI(96, 24), Segments = 4 },
        ["none-14-tiles"] = s_tiles with { Bits = 14, White = 16383 },
        ["ljpeg-2c-p1"] = s_jpeg14,
        ["ljpeg-2c-p2"] = s_jpeg14,
        ["ljpeg-2c-p3"] = s_jpeg14,
        ["ljpeg-2c-p4"] = s_jpeg14,
        ["ljpeg-2c-p5"] = s_jpeg14,
        ["ljpeg-2c-p6"] = s_jpeg14,
        ["ljpeg-2c-p7"] = s_jpeg14,
        ["ljpeg-1c"] = s_jpeg14,
        ["ljpeg-half-height"] = s_jpeg14,
        ["ljpeg-16-full-range"] = s_plain with { Compression = 7 },
        ["ljpeg-restart-p1"] = s_jpeg14,
        ["ljpeg-restart-p4"] = s_jpeg14,
        ["ljpeg-restart-p6"] = s_jpeg14,
        ["ljpeg-restart-p7"] = s_jpeg14,
        ["ljpeg-tiles-be"] = s_tiles with { Bits = 14, White = 16383, Compression = 7, BigEndian = true },
        ["ljpeg-row-interleave"] = s_jpeg14 with { Interleave = (2, 1) },
        ["none-interleave-tiles"] = s_tiles with { Interleave = (3, 2) },
        ["ljpeg-linear-rgb"] = s_rgb with { Compression = 7 },
        ["none-20"] = Deep(20),
        ["none-24"] = Deep(24),
        ["none-32"] = Deep(32),
        ["deflate-32-p2"] = Deep(32) with { Compression = 8, Predictor = 2 },
        ["deflate-16-p1"] = s_plain with { Compression = 8 },
        ["deflate-16-p2"] = s_plain with { Compression = 8, Predictor = 2 },
        ["deflate-16-p34892"] = s_plain with { Compression = 8, Predictor = 34892 },
        ["deflate-16-p34893"] = s_plain with { Compression = 8, Predictor = 34893 },
        ["none-float16"] = Floats(16),
        ["none-float24"] = Floats(24),
        ["none-float32"] = Floats(32),
        ["deflate-float16-p3"] = Floats(16) with { Compression = 8, Predictor = 3 },
        ["deflate-float16-p34894"] = Floats(16) with { Compression = 8, Predictor = 34894 },
        ["deflate-float16-p34895"] = Floats(16) with { Compression = 8, Predictor = 34895 },
        ["deflate-float24-p3"] = Floats(24) with { Compression = 8, Predictor = 3 },
        ["deflate-float24-p34894"] = Floats(24) with { Compression = 8, Predictor = 34894 },
        ["deflate-float24-p34895"] = Floats(24) with { Compression = 8, Predictor = 34895 },
        ["deflate-float32-p3"] = Floats(32) with { Compression = 8, Predictor = 3 },
        ["deflate-float32-p34894"] = Floats(32) with { Compression = 8, Predictor = 34894 },
        ["deflate-float32-p34895"] = Floats(32) with { Compression = 8, Predictor = 34895 },
        ["lossy-jpeg-rgb-444"] = Lossy(32, 32, 3),
        ["lossy-jpeg-rgb-420"] = Lossy(48, 40, 3),
        ["lossy-jpeg-gray"] = Lossy(48, 40, 1),
        ["jpeg-dct-12"] = Integers(12) with
        {
            Size = new SizeI(80, 32),
            Compression = 7,
            Segment = new SizeI(40, 16),
            Segments = 4,
        },
        ["jxl-mosaic-interleaved"] = s_jxl with { Interleave = (2, 2) },
        ["jxl-mosaic"] = s_jxl,
        ["jxl-mosaic-12"] = s_jxl with { Bits = 12, White = 4095 },
        ["jxl-linear-rgb16"] = s_jxl with { Channels = 3, Pattern = "" },
        ["jxl-linear-lossy"] = s_jxl with { Channels = 3, Pattern = "" },
        ["jxl-linear-float"] = s_jxl with { Channels = 3, Pattern = "", Float = true, White = 1 },
        ["levels-float32"] = s_real,
        ["levels-black-scalar"] = s_leveled,
        ["levels-black-pattern"] = s_plain with { Black = [1000, 1025.25, 1050, 980], BlackSide = 2, White = 16000 },
        ["levels-black-delta-h"] = s_leveled,
        ["levels-black-delta-v"] = s_leveled,
        ["levels-linearization"] = s_plain with { Table = 16000, Black = [300], White = 60000 },
        ["levels-active-area"] = s_leveled with
        {
            Active = new RectI(3, 5, 88, 72),
            Crop = new RectI(2, 4, 80, 60),
            View = new SizeI(80, 60),
        },
        ["opcode-bad-constant"] = s_plain,
        ["opcode-bad-list"] = s_plain,
        ["opcode-map-table"] = s_plain,
        ["opcode-map-polynomial"] = s_plain,
        ["opcode-gain-map"] = s_plain,
        ["opcode-scale-row"] = s_plain,
        ["opcode-scale-column"] = s_plain,
        ["opcode-optional-unknown"] = s_plain,
        ["opcode-trim"] = s_plain with { Active = new RectI(0, 0, 84, 66), View = new SizeI(84, 66) },
        ["opcode-trim-linear"] = s_plain with { View = new SizeI(78, 52) },
        ["opcode-delta-row"] = Floats(32),
        ["opcode-delta-column"] = Floats(32),
        ["opcode-float32-levels"] = s_real,
        ["opcode3-warp-rectilinear"] = s_rgb,
        ["opcode3-warp-lateral"] = s_rgb,
        ["opcode3-warp-fisheye"] = s_rgb,
        ["opcode3-vignette"] = s_rgb,
        ["opcode3-gain-map-rgb"] = s_rgb,
        ["opcode3-gain-map-planes"] = s_rgb,
        ["demosaic-rggb"] = s_plain,
        ["demosaic-grbg"] = s_plain with { Pattern = "1021" },
        ["demosaic-gbrg"] = s_plain with { Pattern = "1201" },
        ["demosaic-bggr"] = s_plain with { Pattern = "2110" },
        ["demosaic-bayer-seam"] = s_plain with { Size = new SizeI(528, 520) },
        ["demosaic-xtrans"] = s_plain with { Size = new SizeI(528, 520), Pattern = "110112112110201021112110110112021201" },
        ["colour-one-matrix"] = s_plain,
        ["colour-balance"] = s_plain,
        ["colour-white-xy"] = s_plain,
        ["layout-preview-subifd"] = s_plain with { Orientation = 6 },
        ["layout-bigtiff"] = s_plain,
        ["layout-bigtiff-be"] = s_plain with { BigEndian = true },
    };

    private static Expected Deep(int bits) =>
        new()
        {
            Bits = bits,
            Black = [1024L << (bits - 16)],
            White = 60000L << (bits - 16),
        };

    private static Expected Integers(int bits) => new() { Bits = bits, White = (1 << bits) - 1 };

    private static Expected Floats(int bits) =>
        new()
        {
            Bits = bits,
            Float = true,
            White = 1,
        };

    private static Expected Lossy(int width, int height, int channels) =>
        Integers(8) with
        {
            Size = new SizeI(width, height),
            Channels = channels,
            Pattern = "",
            Compression = 34892,
        };

    public static TheoryData<string> Readable => [.. s_expected.Keys];

    [Fact]
    public void The_expectations_name_every_readable_case() =>
        Assert.Equal(
            RawCorpusCase.All.Where(sample => !sample.Refuse).Select(sample => sample.Id).Order(),
            s_expected.Keys.Order()
        );

    [Theory]
    [MemberData(nameof(Readable))]
    public void A_case_has_the_structure_its_generator_wrote(string id)
    {
        Expected expected = s_expected[id];
        RawCorpusCase sample = RawCorpusCase.Get(id);
        byte[] file = File.ReadAllBytes(sample.FilePath);

        DngStructure raw = DngTestFile.Structure(file);

        RectI whole = new(0, 0, expected.Size.Width, expected.Size.Height);
        RectI active = expected.Active ?? whole;
        Assert.Equal(
            (expected.Size, expected.Channels, expected.Bits, expected.Float),
            (new SizeI(raw.Picture.Width, raw.Picture.Height), raw.Picture.Channels, raw.Picture.Bits, raw.Picture.IsFloat)
        );
        Assert.Equal(active, raw.Facts.ActiveArea);
        Assert.Equal(expected.Crop ?? new RectI(0, 0, active.Width, active.Height), raw.Facts.Crop);
        Assert.Equal(expected.View ?? new SizeI(active.Width, active.Height), DngTestFile.Size(file));
        Assert.Equal(expected.Orientation, raw.Facts.Orientation);
        Assert.Equal(expected.Pattern, raw.Facts.Mosaic is { } mosaic ? string.Concat(mosaic.Colors) : "");
        Assert.Equal(expected.Pattern.Length == 36 ? 6 : 2, raw.Facts.Mosaic?.Rows ?? 2);
        CheckLevels(expected, raw.Facts.Levels, active);

        RawSegmentLayout layout = DngTestFile.Layout(file);
        Assert.Equal((expected.Compression, expected.Predictor), (layout.Compression, layout.Predictor));
        Assert.Equal((expected.Bits, !expected.BigEndian), (layout.BitsPerSample, layout.LittleEndian));
        Assert.Equal(expected.Segment ?? expected.Size, new SizeI(layout.SegmentWidth, layout.SegmentHeight));
        Assert.Equal((expected.Segments, expected.Segments), (layout.Offsets.Length, layout.ByteCounts.Length));
        Assert.Equal(expected.Interleave, (layout.RowInterleave, layout.ColumnInterleave));
        Assert.Equal((1, 1, false), (layout.BlockRows, layout.BlockColumns, layout.Category16HasBits));
    }

    private static void CheckLevels(Expected expected, RawLevels levels, RectI active)
    {
        Assert.Equal((expected.BlackSide, expected.BlackSide), (levels.BlackRows, levels.BlackColumns));
        double[] black =
            expected.Black.Length == 1 ? [.. Enumerable.Repeat(expected.Black[0], expected.Channels)] : expected.Black;
        Assert.Equal(black, levels.Black);
        Assert.Equal(Enumerable.Repeat(expected.White, expected.Channels), levels.White);
        Assert.Equal(expected.Table, levels.Table?.Length ?? 0);
        Assert.True(levels.BlackDeltaColumns is null || levels.BlackDeltaColumns.Length == active.Width);
        Assert.True(levels.BlackDeltaRows is null || levels.BlackDeltaRows.Length == active.Height);
    }

    [Theory]
    [MemberData(nameof(Readable))]
    public void A_case_has_the_size_of_its_reference_pictures(string id)
    {
        RawCorpusCase sample = RawCorpusCase.Get(id);
        byte[] file = File.ReadAllBytes(sample.FilePath);
        DngStructure raw = DngTestFile.Structure(file);
        foreach (RawReference reference in sample.References.Where(reference => reference.Stage != "facts"))
        {
            RawStage stage = reference.Read();
            if (reference.Stage == "samples")
            {
                Assert.Equal((raw.Picture.Width, raw.Picture.Height), (stage.Width, stage.Height));
                Assert.Equal(raw.Picture.Channels, stage.Channels);
            }
            else if (id != "levels-active-area")
            {
                Assert.Equal(DngTestFile.Size(file), new SizeI(stage.Width, stage.Height));
            }
        }
    }

    [Fact]
    public void The_deltas_and_the_table_hold_the_values_of_the_file()
    {
        RawLevels columns = DngTestFile.Structure(Case("levels-black-delta-h")).Facts.Levels;
        RawLevels rows = DngTestFile.Structure(Case("levels-black-delta-v")).Facts.Levels;
        RawLevels table = DngTestFile.Structure(Case("levels-linearization")).Facts.Levels;

        Assert.Equal([-3.25, -2.25, -1.25, -0.25, 0.75, 1.75, 2.75, -3.25], columns.BlackDeltaColumns![..8]);
        Assert.Null(columns.BlackDeltaRows);
        Assert.Equal([-1.5, -0.5, 0.5, 1.5, 2.5, -1.5], rows.BlackDeltaRows![..6]);
        Assert.Null(rows.BlackDeltaColumns);
        // i * i / 4096, by hand.
        Assert.Equal([244, 62484, 62492], [table.Table![1000], table.Table[^2], table.Table[^1]]);
    }

    [Fact]
    public void The_opcode_lists_arrive_as_stored()
    {
        foreach (
            RawCorpusCase sample in RawCorpusCase.All.Where(sample => sample.Id.StartsWith("opcode", StringComparison.Ordinal))
        )
        {
            DngStructure raw = DngTestFile.Structure(File.ReadAllBytes(sample.FilePath));
            Assert.Equal(sample.Bytes(51008), raw.StoredOpcodes);
            Assert.Equal(sample.Bytes(51009), raw.LinearOpcodes);
            Assert.Equal(sample.Bytes(51022), raw.PictureOpcodes);
            Assert.True(raw.StoredOpcodes.Length + raw.LinearOpcodes.Length + raw.PictureOpcodes.Length > 16, sample.Id);
        }
    }

    private static byte[] Case(string id) => File.ReadAllBytes(RawCorpusCase.Get(id).FilePath);
}

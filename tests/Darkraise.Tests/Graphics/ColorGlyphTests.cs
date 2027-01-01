using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using Darkraise.Graphics;
using Darkraise.Graphics.Text;
using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Darkraise.Text.Fonts;
using Darkraise.Text.Fonts.Color;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Tests.Graphics;

public sealed class ColorGlyphTests
{
    private const int Cell = 32;
    private const int GlyphBytes = Cell * Cell * 4;
    private const string Fixed = "test_glyphs-glyf_colr_1.ttf";
    private const string Variable = "test_glyphs-glyf_colr_1_variable.ttf";

    private static readonly PointD Origin = new(5, 25);
    private static readonly PixelFormat Premultiplied = new(
        ColorModel.Rgb,
        SampleType.UInt8,
        AlphaMode.Premultiplied,
        ChannelOrder.Rgb
    );

    private static readonly string Folder = Path.Combine(VerificationAssets.LocateRoot(), "graphics", "color-glyphs");
    private static readonly SolidPaint Text = new(new ColorRgba(20, 120, 60, 255));
    private static readonly Lazy<byte[]> Pictures = new(ReadPictures);

    public static TheoryData<int, string> Scenes()
    {
        var data = new TheoryData<int, string>();
        string[] lines = File.ReadAllLines(Path.Combine(Folder, "scenes.txt"));
        for (int i = 0; i < lines.Length; i++)
            data.Add(i, lines[i]);
        return data;
    }

    // Skia's pictures (tools/graphics/color_glyph_reference.py).
    [Theory]
    [MemberData(nameof(Scenes))]
    public void Every_glyph_looks_as_Skia_draws_it(int scene, string line)
    {
        string[] parts = line.Split(' ');
        FontVariation[] axes =
        [
            .. parts[3..]
                .Select(part => part.Split('='))
                .Select(part => new FontVariation(part[0], float.Parse(part[1], CultureInfo.InvariantCulture))),
        ];
        var painter = new GlyphPainter(Load(parts[1]).CreateInstance(axes));
        double size = double.Parse(parts[2], CultureInfo.InvariantCulture);
        int count = Pictures.Value.Length / GlyphBytes / Scenes().Count;
        var wrong = new List<string>();
        // The glyphs before the eighth have no colours, and Skia gives those more contrast.
        for (int glyph = 8; glyph < count; glyph++)
        {
            string name = painter.Font.Face.GetGlyphName((ushort)glyph)!;
            if (name.StartsWith("paintcolrglyph_cycle", StringComparison.Ordinal))
                continue;
            byte[] drawn = Draw(canvas => painter.Draw(canvas, [new((ushort)glyph, Origin)], size, Text));
            ReadOnlySpan<byte> expected = Pictures.Value.AsSpan(((scene * count) + glyph) * GlyphBytes, GlyphBytes);
            int far = CountFar(drawn, expected, out int worst);
            // Three pixels, where sectors narrower than a pixel meet or an edge runs along one.
            if (far > 3 * 4)
                wrong.Add($"{name}: {far} values, up to {worst}");
        }

        Assert.True(wrong.Count == 0, $"{wrong.Count} of {count}: " + string.Join("; ", wrong));
    }

    [Theory]
    [InlineData("paintcolrglyph_cycle_first")]
    [InlineData("paintcolrglyph_cycle_second")]
    public void A_glyph_made_of_itself_is_refused_and_leaves_the_canvas_alone(string name)
    {
        var painter = new GlyphPainter(Load(Fixed).DefaultInstance);
        byte[] drawn = Draw(canvas =>
        {
            Assert.Throws<MalformedFileException>(() => painter.Draw(canvas, [new(Find(painter, name), Origin)], 20, Text));
            Assert.Throws<InvalidOperationException>(canvas.Restore);
        });

        Assert.DoesNotContain(drawn, value => value != 0);
    }

    // fontTools' values for the same place.
    [Fact]
    public void A_transform_varies_with_its_axes()
    {
        FontVariation[] axes =
        [
            .. from tag in (string[])["TRXX", "TRYX", "TRXY", "TRYY"] select new FontVariation(tag, 0.6f),
            new("TRDX", 150),
            new("TRDY", 150),
        ];
        FontInstance font = Load(Variable).CreateInstance(axes);
        var sink = new Recorder();
        var reader = new ColorGlyphReader(font.Face.Data.ColorGlyphs!, font.Location);

        Assert.True(reader.Send(109, sink, TestContext.Current.CancellationToken));

        FontMatrix matrix = Assert.Single(sink.Transforms);
        double[] expected = [1.6, 0.6, 0.6, 1.6, 275, 275],
            actual = [matrix.A, matrix.B, matrix.C, matrix.D, matrix.E, matrix.F];
        Assert.All(expected.Zip(actual), pair => Assert.Equal(pair.First, pair.Second, 1e-4 * Math.Max(1, pair.First)));
    }

    [Fact]
    public void An_opacity_fades_the_glyph_and_not_its_parts()
    {
        var painter = new GlyphPainter(Load(Fixed).DefaultInstance);
        ushort glyph = Find(painter, "composite_SRC_OVER");
        byte[] whole = Draw(canvas => painter.Draw(canvas, [new(glyph, Origin)], 20, Text)),
            faded = Draw(canvas =>
            {
                canvas.Opacity = 0.5;
                painter.Draw(canvas, [new(glyph, Origin)], 20, Text);
            });

        Assert.Contains(whole, value => value == 255);
        for (int i = 0; i < whole.Length; i++)
            Assert.InRange(faded[i], (whole[i] / 2) - 1, (whole[i] / 2) + 1);
    }

    [Fact]
    public void The_text_s_gradient_keeps_its_place_on_the_canvas()
    {
        var painter = new GlyphPainter(Load(Fixed).DefaultInstance);
        ushort glyph = Find(painter, "foreground_color_solid_alpha_1");
        var red = new GradientStop(0, new ColorRgba(255, 0, 0, 255));
        var blue = new GradientStop(1, new ColorRgba(0, 0, 255, 255));
        var paint = new LinearGradientPaint(new PointD(0, 0), new PointD(Cell, 0), [red, blue]);

        byte[] drawn = Draw(canvas => painter.Draw(canvas, [new(glyph, Origin)], 20, paint)),
            all = Draw(canvas => canvas.Fill(GraphicsPath.Rectangle(new RectD(0, 0, Cell, Cell)), paint));

        int[] inside = [.. Enumerable.Range(0, Cell * Cell).Where(i => drawn[(i * 4) + 3] == 255)];
        Assert.True(inside.Length > 50, $"{inside.Length} pixels are covered.");
        Assert.All(inside, i => Assert.Equal(all.AsSpan(i * 4, 4), drawn.AsSpan(i * 4, 4)));
    }

    [Fact]
    public void A_drawing_past_a_limit_leaves_the_canvas_usable()
    {
        var painter = new GlyphPainter(Load(Fixed).DefaultInstance);
        ushort glyph = Find(painter, "composite_XOR");
        using PixelBuffer picture = PixelBuffer.Allocate(Cell, Cell, Premultiplied);
        // Room for the first of its two groups.
        var canvas = new Canvas(picture, limits: new GraphicsLimits { MaxLayerBytes = 7_000 });

        Assert.Throws<LimitExceededException>(() => painter.Draw(canvas, [new(glyph, Origin)], 20, Text));

        Assert.Throws<InvalidOperationException>(canvas.Restore);
        Assert.Throws<InvalidOperationException>(canvas.EndGroup);
        Assert.Equal(Matrix3x2D.Identity, canvas.Matrix);
        Assert.Equal(new RectI(0, 0, Cell, Cell), canvas.ClipBounds);
        canvas.Clip(GraphicsPath.Rectangle(new RectD(0, 0, 18, 18)));
        canvas.BeginGroup();
        canvas.EndGroup();
    }

    [Theory]
    [InlineData("COLR", true)]
    [InlineData("CPAL", false)]
    public void A_font_whose_colours_are_damaged_loads_with_a_warning(string table, bool plain)
    {
        byte[] file = File.ReadAllBytes(Path.Combine(Folder, Fixed));
        int entry = file.AsSpan().IndexOf(System.Text.Encoding.ASCII.GetBytes(table));
        BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(entry + 12), 5);

        FontFace face = FontFile.Read(file).Faces[0];

        Assert.Contains(face.Warnings, warning => warning.Table == table);
        var painter = new GlyphPainter(face.DefaultInstance);
        // Without the graph the outlines are left, without the palettes only the text's own colour.
        ushort glyph = Find(painter, plain ? "cross_glyph" : "foreground_color_solid_alpha_1");
        Assert.Contains(Draw(canvas => painter.Draw(canvas, [new(glyph, Origin)], 20, Text)), value => value != 0);
    }

    [Fact]
    public void A_palette_the_font_does_not_hold_is_its_first()
    {
        FontInstance font = Load(Fixed).DefaultInstance;
        ushort glyph = Find(new GlyphPainter(font), "colored_circles_v0");
        byte[] first = Draw(canvas => new GlyphPainter(font).Draw(canvas, [new(glyph, Origin)], 20, Text)),
            past = Draw(canvas =>
                new GlyphPainter(font, new GlyphStyle { Palette = 70_000 }).Draw(canvas, [new(glyph, Origin)], 20, Text)
            );

        Assert.Equal(first, past);
        Assert.Throws<ArgumentOutOfRangeException>(() => new GlyphStyle { Palette = -1 });
    }

    private static ushort Find(GlyphPainter painter, string name) =>
        (ushort)
            Enumerable
                .Range(0, painter.Font.Face.GlyphCount)
                .First(glyph => painter.Font.Face.GetGlyphName((ushort)glyph) == name);

    // Skia's edges are coarse: it does not smooth a clip that is a rectangle, and a circle's middle row is too faint. Its
    // coverage has a reference of its own (CoverageTests), so a pixel need only lie among its neighbours here.
    private static int CountFar(byte[] drawn, ReadOnlySpan<byte> expected, out int worst)
    {
        const int Tolerance = 8;
        int far = 0;
        worst = 0;
        for (int i = 0; i < GlyphBytes; i++)
        {
            int x = i / 4 % Cell,
                y = i / 4 / Cell,
                low = 255,
                high = 0;
            for (int ny = Math.Max(y - 1, 0); ny <= Math.Min(y + 1, Cell - 1); ny++)
            {
                for (int nx = Math.Max(x - 1, 0); nx <= Math.Min(x + 1, Cell - 1); nx++)
                {
                    int value = expected[(((ny * Cell) + nx) * 4) + (i % 4)];
                    (low, high) = (Math.Min(low, value), Math.Max(high, value));
                }
            }

            int off = Math.Max(low - drawn[i], drawn[i] - high);
            worst = Math.Max(worst, off);
            far += off > Tolerance ? 1 : 0;
        }

        return far;
    }

    private static FontFace Load(string name) => FontFile.Read(File.ReadAllBytes(Path.Combine(Folder, name))).Faces[0];

    private static byte[] Draw(Action<Canvas> draw)
    {
        using PixelBuffer picture = PixelBuffer.Allocate(Cell, Cell, Premultiplied);
        var canvas = new Canvas(picture);
        draw(canvas);
        byte[] pixels = new byte[GlyphBytes];
        for (int y = 0; y < Cell; y++)
            picture.GetRow(0, y)[..(Cell * 4)].CopyTo(pixels.AsSpan(y * Cell * 4));
        return pixels;
    }

    private static byte[] ReadPictures()
    {
        using var packed = new GZipStream(File.OpenRead(Path.Combine(Folder, "pictures.bin.gz")), CompressionMode.Decompress);
        var all = new MemoryStream();
        packed.CopyTo(all);
        return all.ToArray();
    }

    private sealed class Recorder : IColorGlyphSink
    {
        internal List<FontMatrix> Transforms { get; } = [];

        public void PushTransform(in FontMatrix matrix) => Transforms.Add(matrix);

        public void PopTransform() { }

        public void PushClip(ushort glyphId) { }

        public void PushClip(FontBounds box) { }

        public void PopClip() { }

        public void PushLayer(ColorCompositeMode mode) { }

        public void PopLayer(ColorCompositeMode mode) { }

        public void Fill(ColorFill fill) { }

        public void Fill(ushort glyphId, in FontMatrix matrix, ColorFill fill) { }
    }
}

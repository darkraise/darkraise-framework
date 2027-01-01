using System.Globalization;
using System.IO.Compression;
using System.Numerics;
using Darkraise.Graphics;
using Darkraise.Graphics.Text;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.Tests.Fonts;
using Darkraise.Text.Fonts;
using Darkraise.Text.Shaping;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Tests.Graphics;

/// <summary><see cref="GlyphPainter"/> against FreeType's text (<c>tools/graphics/glyph_reference.py</c>).</summary>
public sealed class GlyphPainterTests
{
    private const string Sans = "small/noto-sans-small.ttf";
    private static readonly Paint Black = new SolidPaint(new ColorRgba(0, 0, 0, 255));

    public static TheoryData<string> Scenes => [.. File.ReadAllLines(Reference("scenes.txt"))];

    // FreeType rounds every point to a 64th of a pixel, so an edge may differ by a 64th on each side: about 8 levels. A curve
    // of rounded points may be cut into other lines, which moves a few pixels by up to 40. An unhinted point of a PostScript
    // outline is cut to a whole font unit besides, which matters for the varied points of a CFF2 font.
    [Theory]
    [MemberData(nameof(Scenes))]
    public void Text_is_freetypes(string scene)
    {
        string[] f = scene.Split(' ');
        int width = Number(f[5]),
            height = Number(f[6]),
            size = Number(f[2]);
        FontFace face = Load(f[1]);
        FontInstance font =
            f[7] == "-"
                ? face.DefaultInstance
                : face.CreateInstance(new FontVariation(f[7][..4], float.Parse(f[7][5..], CultureInfo.InvariantCulture)));
        var glyphs = new List<PlacedGlyph>();
        // FreeType's advances are whole font units.
        long x = Number(f[3]);
        foreach (string id in f[8].Split(','))
        {
            ushort glyph = ushort.Parse(id, CultureInfo.InvariantCulture);
            glyphs.Add(new PlacedGlyph(glyph, new PointD(x / 64.0, Number(f[4]) / 64.0)));
            x += (long)((Math.Round((double)font.GetAdvanceWidth(glyph)) * size * 64 / face.UnitsPerEm) + 0.5);
        }

        using PixelBuffer picture = PixelBuffer.Allocate(width, height, PixelFormat.Rgba8);
        new GlyphPainter(font).Draw(new Canvas(picture), [.. glyphs], size, Black);

        byte[] expected = Expected(scene, width * height);
        double cut = f[0].StartsWith("cff2", StringComparison.Ordinal) ? 2.0 * 255 * size / face.UnitsPerEm : 0;
        int[] off = [.. expected.Select((value, i) => Math.Abs(picture.GetRow(0, i / width)[(i % width * 4) + 3] - value))];
        int far = off.Count(value => value > 12 + cut);
        Assert.True(
            off.Max() <= 40 + cut && far <= 8 && off.Average() <= 0.5,
            $"worst {off.Max()}, {far} far off, mean {off.Average():F3}"
        );
    }

    [Fact]
    public void A_shaped_run_is_drawn_from_its_pen()
    {
        FontInstance font = Load("truetype/noto-sans-regular.ttf").DefaultInstance;
        GlyphRun run = TextShaper.Shape(ShapingFont.Create(font), "ll", 0, 2, new ShapingOptions());
        using PixelBuffer shaped = PixelBuffer.Allocate(80, 40, PixelFormat.Rgba8),
            placed = PixelBuffer.Allocate(80, 40, PixelFormat.Rgba8);
        var painter = new GlyphPainter(font);

        PointD end = painter.Draw(new Canvas(shaped), run, new PointD(2.3, 30), 24, Black);

        ushort id = Glyph(font, 'l');
        double advance = font.GetAdvanceWidth(id) * 24.0 / font.Face.UnitsPerEm;
        painter.Draw(new Canvas(placed), [new(id, new(2.3, 30)), new(id, new(2.3 + advance, 30))], 24, Black);
        Assert.Equal(2.3 + (2 * advance), end.X, 1e-6);
        Assert.Equal(30, end.Y);
        Assert.Contains(shaped.GetPlane(0).ToArray(), value => value == 255);
        Assert.True(shaped.GetPlane(0).Span.SequenceEqual(placed.GetPlane(0).Span));
        var other = new GlyphPainter(Load(Sans).DefaultInstance);
        Assert.Throws<ArgumentException>(() => other.Draw(new Canvas(shaped), run, default, 24, Black));
    }

    [Fact]
    public void A_bold_and_slanted_glyph_grows_by_the_pen_and_leans_to_the_right()
    {
        FontInstance font = Load("truetype/noto-sans-regular.ttf").DefaultInstance;
        ushort stem = Glyph(font, 'l');
        RectD plain = new GlyphPainter(font).GetOutline(stem).GetControlBounds();

        RectD bold = new GlyphPainter(font, new GlyphStyle { Embolden = 0.04 }).GetOutline(stem).GetControlBounds();
        RectD slanted = new GlyphPainter(font, new GlyphStyle { Slant = 0.2 }).GetOutline(stem).GetControlBounds();

        Assert.Equal(plain.Width + 0.04, bold.Width, 1e-4);
        Assert.Equal(plain.Height + 0.04, bold.Height, 1e-4);
        Assert.Equal(plain.X, slanted.X, 1e-9);
        Assert.Equal(plain.Width + (0.2 * plain.Height), slanted.Width, 1e-6);
        Assert.Equal(plain.Height, slanted.Height, 1e-9);
    }

    [Fact]
    public void A_bold_letter_keeps_its_counter_and_a_pen_that_fills_it_does_not()
    {
        FontInstance font = Load("truetype/noto-sans-regular.ttf").DefaultInstance;
        ushort ring = Glyph(font, 'o');
        double[] ink = [.. new[] { 0, 0.04, 0.5 }.Select(width => Middle(new GlyphStyle { Embolden = width }))];
        Assert.Equal([0, 0, 1], ink);

        double Middle(GlyphStyle style)
        {
            using PixelBuffer picture = PixelBuffer.Allocate(100, 100, PixelFormat.Rgba8);
            RectD box = new GlyphPainter(font).GetOutline(ring).GetControlBounds();
            var origin = new PointD(50.5 - ((box.X + (box.Width / 2)) * 60), 50.5 - ((box.Y + (box.Height / 2)) * 60));
            new GlyphPainter(font, style).Draw(new Canvas(picture), [new(ring, origin)], 60, Black);
            return picture.GetRow(0, 50)[(50 * 4) + 3] / 255.0;
        }
    }

    [Fact]
    public void A_gradient_runs_over_the_whole_text()
    {
        FontInstance font = Load("truetype/noto-sans-regular.ttf").DefaultInstance;
        ushort block = Glyph(font, 'l');
        var paint = new LinearGradientPaint(new(0, 0), new(100, 0), [new(0, new Vector4(0, 0, 0, 1)), new(1, Vector4.One)]);
        using PixelBuffer picture = PixelBuffer.Allocate(100, 40, PixelFormat.Rgba8);

        new GlyphPainter(font).Draw(new Canvas(picture), [new(block, new(5, 35)), new(block, new(75, 35))], 40, paint);

        byte[] row = picture.GetRow(0, 20).ToArray();
        int[] solid = [.. Enumerable.Range(0, 100).Where(at => row[(at * 4) + 3] == 255)];
        Assert.Contains(solid, at => at < 20);
        Assert.Contains(solid, at => at > 75);
        Assert.All(solid, at => Assert.InRange(row[at * 4], ((at + 0.5) * 2.55) - 1, ((at + 0.5) * 2.55) + 1));
    }

    [Fact]
    public void Hinted_text_has_sharp_bars_and_falls_back_where_pixels_do_not_help()
    {
        FontInstance font = Load("truetype/noto-sans-regular.ttf").DefaultInstance;
        ushort letter = Glyph(font, 'E');
        var hint = new GlyphStyle { Hint = true };
        byte[] plain = Draw(GlyphStyle.Regular, 13, 20.4, Matrix3x2D.Identity);
        byte[] hinted = Draw(hint, 13, 20.4, Matrix3x2D.Identity);

        // The letter's three bars, seen right of its stem, take a row each; unhinted they lie across two.
        Assert.Equal(3, Rows(hinted));
        Assert.Equal(6, Rows(plain));
        Assert.Equal(hinted, Draw(hint, 13, 20, Matrix3x2D.Identity));
        Assert.Equal(hinted, Draw(hint, 6.5, 10.1, Matrix3x2D.Scale(2, 2)));
        var turned = new Matrix3x2D(0.8, 0.6, -0.6, 0.8, 10, 0);
        Assert.Equal(Draw(GlyphStyle.Regular, 13, 20, turned), Draw(hint, 13, 20, turned));
        Assert.Equal(
            Draw(new GlyphStyle { Slant = 0.2 }, 13, 20, Matrix3x2D.Identity),
            Draw(hint with { Slant = 0.2 }, 13, 20, Matrix3x2D.Identity)
        );

        static int Rows(byte[] picture) => Enumerable.Range(0, 40).Count(y => picture[(y * 40) + 9] > 0);

        byte[] Draw(GlyphStyle style, double size, double baseline, Matrix3x2D matrix)
        {
            using PixelBuffer picture = PixelBuffer.Allocate(40, 40, PixelFormat.Rgba8);
            var canvas = new Canvas(picture);
            canvas.Transform(matrix);
            new GlyphPainter(font, style).Draw(canvas, [new(letter, new(4 / matrix.M11, baseline))], size, Black);
            return [.. Enumerable.Range(0, 1600).Select(i => picture.GetRow(0, i / 40)[(i % 40 * 4) + 3])];
        }
    }

    [Fact]
    public void A_glyph_whose_program_takes_too_long_is_drawn_unhinted()
    {
        byte[] endless = [0xB8, 0xFF, 0xFD, 0x1C];
        FontInstance glyph = FontHintingTests.Font(endless, limits: new FontLimits { MaxGlyphWork = 100 });
        FontInstance font = FontHintingTests.Font([], prepare: endless, limits: new FontLimits { MaxGlyphWork = 100 });

        Assert.All([glyph, font], one => Assert.Equal(Ink(one, GlyphStyle.Regular), Ink(one, new GlyphStyle { Hint = true })));
    }

    // The font asks for 14 pixels, and its text is laid out for 13.5.
    [Fact]
    public void A_font_that_knows_whole_sizes_alone_keeps_the_width_asked_for()
    {
        FontInstance font = Load("small/roboto-flex-small.ttf").DefaultInstance;
        var hint = new GlyphStyle { Hint = true };

        double plain = Ink(font, GlyphStyle.Regular, 13.5).Sum(value => value / 255.0);
        double hinted = Ink(font, hint, 13.5).Sum(value => value / 255.0);

        Assert.Equal(14 / 13.5, hinted / plain, 0.02);
        Assert.Equal(Ink(font, GlyphStyle.Regular, 5.5), Ink(font, hint, 5.5));
    }

    private static int[] Ink(FontInstance font, GlyphStyle style, double size = 20)
    {
        using PixelBuffer picture = PixelBuffer.Allocate(40, 40, PixelFormat.Rgba8);
        new GlyphPainter(font, style).Draw(new Canvas(picture), [new(1, new(4, 30))], size, Black);
        return [.. Enumerable.Range(0, 1600).Select(i => (int)picture.GetRow(0, i / 40)[(i % 40 * 4) + 3])];
    }

    [Fact]
    public void Impossible_sizes_and_styles_are_refused()
    {
        var painter = new GlyphPainter(Load(Sans).DefaultInstance);
        using PixelBuffer picture = PixelBuffer.Allocate(4, 4, PixelFormat.Rgba8);
        var canvas = new Canvas(picture);

        Assert.Throws<ArgumentOutOfRangeException>(() => painter.Draw(canvas, [], double.NaN, Black));
        Assert.Throws<ArgumentOutOfRangeException>(() => painter.Draw(canvas, [], -1, Black));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GlyphStyle { Embolden = 2 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new GlyphStyle { Slant = double.NaN });
        painter.Draw(canvas, [new(1, new(double.NaN, 0)), new(1, new(1e300, 0)), new(ushort.MaxValue, default)], 1e6, Black);
    }

    private static FontFace Load(string file) =>
        FontFile.Read(File.ReadAllBytes(VerificationAssets.Path($"conformance/fonts/cases/{file}"))).Faces[0];

    private static ushort Glyph(FontInstance font, char letter)
    {
        Assert.True(font.Face.CharacterMap!.TryGetGlyph(letter, out ushort glyph));
        return glyph;
    }

    private static string Reference(string file) => VerificationAssets.Path($"graphics/glyphs/{file}");

    private static int Number(string text) => int.Parse(text, CultureInfo.InvariantCulture);

    private static byte[] Expected(string scene, int length)
    {
        using var stream = new GZipStream(File.OpenRead(Reference("coverage.bin.gz")), CompressionMode.Decompress);
        foreach (string line in File.ReadLines(Reference("scenes.txt")).TakeWhile(line => line != scene))
        {
            string[] f = line.Split(' ');
            stream.ReadExactly(new byte[Number(f[5]) * Number(f[6])]);
        }

        byte[] coverage = new byte[length];
        stream.ReadExactly(coverage);
        return coverage;
    }
}

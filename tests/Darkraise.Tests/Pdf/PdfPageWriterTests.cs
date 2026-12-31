using System.Numerics;
using Darkraise.Graphics;
using Darkraise.Graphics.Text;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Pdf.Writing;
using Darkraise.Text.Shaping;
using Darkraise.Text.Unicode;
using Xunit;

namespace Darkraise.Tests.Pdf;

/// <summary>What is drawn on a page looks as what is drawn on a canvas by the same calls.</summary>
public sealed class PdfPageWriterTests
{
    private const int Width = 200;
    private const int Height = 120;
    private static readonly SolidPaint s_red = new(new ColorRgba(220, 30, 40, 255));
    private static readonly SolidPaint s_blue = new(new ColorRgba(20, 60, 200, 255));
    private static readonly SolidPaint s_glass = new(new ColorRgba(20, 160, 60, 128));
    private static readonly GradientStop[] s_colors =
    [
        new(0, new ColorRgba(255, 0, 0, 255)),
        new(0.4, new ColorRgba(255, 255, 0, 255)),
        new(1, new ColorRgba(0, 0, 255, 255)),
    ];

    private static readonly GradientStop[] s_fading =
    [
        new(0, new ColorRgba(255, 0, 0, 255)),
        new(0.5, new ColorRgba(0, 128, 0, 64)),
        new(1, new ColorRgba(0, 0, 255, 200)),
    ];

    public static TheoryData<string> Scenes => [.. s_scenes.Keys];

    private static readonly Dictionary<string, Action<ISurface>> s_scenes = new()
    {
        ["shapes"] = surface =>
        {
            surface.Fill(GraphicsPath.Ellipse(new RectD(10, 10, 80, 60)), s_red, FillRule.NonZero);
            surface.Fill(Star(140, 50, 45), s_blue, FillRule.EvenOdd);
            surface.Fill(Star(60, 80, 35), s_glass, FillRule.NonZero);
        },
        ["quadratic"] = surface =>
            surface.Fill(
                new PathBuilder().MoveTo(10, 100).QuadraticTo(100, -60, 190, 100).QuadraticTo(100, 60, 10, 100).Close().ToPath(),
                s_red,
                FillRule.NonZero
            ),
        ["strokes"] = surface =>
        {
            GraphicsPath zigzag = new PathBuilder().MoveTo(20, 90).LineTo(60, 20).LineTo(100, 90).LineTo(180, 30).ToPath();
            surface.Stroke(zigzag, new Stroke(14) { Join = LineJoin.Round, Cap = LineCap.Round }, s_glass);
            surface.Stroke(zigzag, new Stroke(6) { Join = LineJoin.Bevel, Cap = LineCap.Square }, s_blue);
            surface.Stroke(zigzag, new Stroke(2) { Dashes = [9, 4, 2], DashOffset = -3 }, s_red);
            surface.Stroke(
                new PathBuilder().MoveTo(120, 100).LineTo(150, 60).LineTo(180, 100).ToPath(),
                new Stroke(8) { Join = LineJoin.MiterClip, MiterLimit = 1.2 },
                s_red
            );
        },
        ["matrix"] = surface =>
        {
            surface.Save();
            surface.Transform(Matrix3x2D.Translation(100, 60) * Matrix3x2D.Rotation(0.4) * Matrix3x2D.Scale(300, 150));
            surface.Stroke(GraphicsPath.Rectangle(new RectD(-0.2, -0.2, 0.4, 0.4)), new Stroke(0.03), s_blue);
            surface.Fill(GraphicsPath.Ellipse(new RectD(-0.1, -0.1, 0.2, 0.2)), s_red, FillRule.NonZero);
            surface.Restore();
            surface.Fill(GraphicsPath.Rectangle(new RectD(5, 5, 20, 20)), s_glass, FillRule.NonZero);
        },
        ["clip"] = surface =>
        {
            surface.Save();
            surface.Clip(Star(100, 60, 58), FillRule.EvenOdd);
            surface.Fill(GraphicsPath.Rectangle(new RectD(0, 0, Width, Height)), s_blue, FillRule.NonZero);
            surface.Restore();
            surface.Fill(GraphicsPath.Rectangle(new RectD(0, 0, 12, 12)), s_red, FillRule.NonZero);
            surface.Clip(GraphicsPath.Empty, FillRule.NonZero);
            surface.Fill(GraphicsPath.Rectangle(new RectD(0, 0, Width, Height)), s_red, FillRule.NonZero);
        },
        ["opacity"] = surface =>
        {
            surface.Fill(GraphicsPath.Rectangle(new RectD(20, 20, 160, 80)), s_blue, FillRule.NonZero);
            surface.Opacity = 0.4;
            surface.Fill(GraphicsPath.Ellipse(new RectD(10, 10, 90, 90)), s_red, FillRule.NonZero);
            surface.Stroke(GraphicsPath.Ellipse(new RectD(70, 20, 90, 90)), new Stroke(8), s_red);
            surface.Opacity = 1;
            surface.Blend = PaintBlend.Multiply;
            surface.Fill(GraphicsPath.Rectangle(new RectD(120, 5, 40, 110)), s_glass, FillRule.NonZero);
        },
        ["group"] = surface =>
        {
            surface.Fill(GraphicsPath.Rectangle(new RectD(0, 50, Width, 20)), s_blue, FillRule.NonZero);
            surface.Transform(Matrix3x2D.Translation(100, 60) * Matrix3x2D.Scale(0.8, 0.8) * Matrix3x2D.Translation(-100, -60));
            surface.Opacity = 0.5;
            surface.BeginGroup();
            surface.Fill(GraphicsPath.Ellipse(new RectD(20, 20, 90, 80)), s_red, FillRule.NonZero);
            surface.Fill(
                GraphicsPath.Ellipse(new RectD(80, 20, 90, 80)),
                new LinearGradientPaint(new PointD(80, 0), new PointD(170, 0), s_colors),
                FillRule.NonZero
            );
            surface.EndGroup();
        },
        ["linear"] = surface =>
        {
            surface.Transform(Matrix3x2D.Rotation(-0.1));
            var paint = new LinearGradientPaint(new PointD(40, 20), new PointD(160, 80), s_colors);
            surface.Fill(GraphicsPath.Rectangle(new RectD(5, 25, 180, 50)), paint, FillRule.NonZero);
            surface.Stroke(GraphicsPath.Rectangle(new RectD(10, 90, 150, 20)), new Stroke(9), paint);
            surface.Fill(
                GraphicsPath.Rectangle(new RectD(5, 5, 100, 15)),
                new LinearGradientPaint(new PointD(30, 0), new PointD(80, 0), s_colors, GradientSpread.None),
                FillRule.NonZero
            );
        },
        ["radial"] = surface =>
            surface.Fill(
                GraphicsPath.Rectangle(new RectD(5, 5, 190, 110)),
                new RadialGradientPaint(new PointD(70, 60), 10, new PointD(100, 60), 55, s_colors).WithMatrix(
                    Matrix3x2D.Scale(1.2, 0.9)
                ),
                FillRule.NonZero
            ),
        ["fading"] = surface =>
        {
            surface.Fill(GraphicsPath.Rectangle(new RectD(0, 40, Width, 30)), s_blue, FillRule.NonZero);
            surface.Transform(Matrix3x2D.Translation(5, 5) * Matrix3x2D.Scale(0.9, 0.9));
            surface.Fill(
                GraphicsPath.Ellipse(new RectD(5, 5, 190, 110)),
                new LinearGradientPaint(new PointD(10, 0), new PointD(190, 0), s_fading),
                FillRule.NonZero
            );
        },
        ["steps"] = surface =>
            surface.Fill(
                GraphicsPath.Rectangle(new RectD(0, 0, Width, Height)),
                new LinearGradientPaint(
                    new PointD(50, 0),
                    new PointD(150, 0),
                    [
                        new(0, new ColorRgba(255, 0, 0, 255)),
                        new(0, new ColorRgba(0, 255, 0, 255)),
                        new(0.5, new ColorRgba(0, 0, 255, 255)),
                        new(0.5, new ColorRgba(255, 255, 0, 255)),
                        new(1, new ColorRgba(0, 255, 255, 255)),
                        new(1, new ColorRgba(40, 40, 40, 255)),
                    ]
                ),
                FillRule.NonZero
            ),
        ["repeated"] = surface =>
            surface.Fill(
                GraphicsPath.Ellipse(new RectD(10, 10, 180, 100)),
                new LinearGradientPaint(new PointD(40, 20), new PointD(80, 40), s_colors, GradientSpread.Reflect),
                FillRule.NonZero
            ),
        ["conic"] = surface =>
        {
            surface.Transform(Matrix3x2D.Scale(2, 1));
            surface.Fill(
                GraphicsPath.Ellipse(new RectD(5, 10, 90, 100)),
                new ConicGradientPaint(new PointD(50, 60), s_colors, 0.3),
                FillRule.NonZero
            );
        },
        ["picture"] = surface =>
        {
            surface.Fill(GraphicsPath.Rectangle(new RectD(0, 50, Width, 20)), s_blue, FillRule.NonZero);
            var picture = new ImagePaint(Picture(), sampling: ImageSampling.Nearest);
            surface.Fill(
                GraphicsPath.Ellipse(new RectD(20, 10, 100, 100)),
                picture.WithMatrix(Matrix3x2D.Translation(20, 10) * Matrix3x2D.Scale(12.5, 12.5)),
                FillRule.NonZero
            );
        },
        ["tiles"] = surface =>
        {
            var picture = new ImagePaint(Picture(), TileMode.Repeat, TileMode.Repeat, ImageSampling.Nearest);
            surface.Transform(Matrix3x2D.Translation(3, 2));
            surface.Fill(
                GraphicsPath.Rectangle(new RectD(10, 10, 170, 90)),
                picture.WithMatrix(Matrix3x2D.Scale(4, 4)),
                FillRule.NonZero
            );
        },
        ["text"] = surface =>
        {
            surface.Text("Tofu AVA 123", new PointD(10, 40), 28, s_red);
            surface.Text(
                "ffi faded",
                new PointD(10, 80),
                30,
                new LinearGradientPaint(new PointD(10, 0), new PointD(150, 0), s_fading)
            );
            surface.Text("turning", new PointD(10, 112), 30, new ConicGradientPaint(new PointD(60, 100), s_colors));
        },
    };

    [Theory]
    [MemberData(nameof(Scenes))]
    public void A_page_looks_as_a_canvas_does(string scene)
    {
        byte[] file = PdfWritten.Write(
            "scene-" + scene,
            writer =>
            {
                using PdfPageWriter page = writer.AddPage(Width, Height);
                s_scenes[scene](new PageSurface(page));
            }
        );

        using PixelBuffer expected = PixelBuffer.Allocate(Width * 2, Height * 2, PixelFormat.Rgba8);
        expected.GetPlane(0).Span.Fill(255);
        var canvas = new Canvas(expected) { Matrix = Matrix3x2D.Scale(2, 2) };
        s_scenes[scene](new CanvasSurface(canvas));

        using PixelBuffer actual = PdfWritten.Render(file, scale: 2);
        AssertAlike(expected, actual);
    }

    [Fact]
    public void Text_is_read_as_it_was_drawn()
    {
        const string Text = "office AVA e\u0301 \u05D0\u05D1\u05D2 end";
        byte[] file = PdfWritten.Write(
            "read",
            writer =>
            {
                using PdfPageWriter page = writer.AddPage(400, 100);
                page.DrawText(Text, PdfWritten.Load(), 20, new PointD(10, 50), s_blue);
            }
        );

        string read = Assert.Single(PdfWritten.ReadTexts(file));

        Assert.Contains("office AVA", read, StringComparison.Ordinal);
        Assert.Contains("end", read, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("truetype/noto-sans-regular.ttf")]
    [InlineData("cff/noto-sans-regular.otf")]
    [InlineData("small/darkraise-test-heros-small.pfa")]
    [InlineData("small/roboto-flex-small.ttf")]
    [InlineData("small/darkraise-test-jp-vf-small.otf")]
    public void Fonts_of_every_kind_keep_their_look(string name)
    {
        ShapingFont font = PdfWritten.Load(name);
        ushort[] glyphs = [.. Enumerable.Range(1, Math.Min(font.Instance.Face.GlyphCount - 1, 8)).Select(id => (ushort)id)];
        string text = string.Concat(glyphs.Select((_, i) => (char)('a' + i)));
        ShapedGlyph[] shaped =
        [
            .. glyphs.Select(
                (id, i) => new ShapedGlyph(id, i, font.Instance.GetAdvanceWidth(id), 0, 0, 0, ShapedGlyphFlags.None)
            ),
        ];
        var run = new GlyphRun(font, ShapingDirection.LeftToRight, UnicodeScript.Latin, 0, text.Length, shaped);
        byte[] pdf = PdfWritten.Write(
            "font-" + Path.GetFileNameWithoutExtension(name),
            writer =>
            {
                using PdfPageWriter page = writer.AddPage(Width, Height);
                page.DrawText(text, run, new PointD(10, 70), 30, s_blue);
            }
        );

        using PixelBuffer expected = PixelBuffer.Allocate(Width * 2, Height * 2, PixelFormat.Rgba8);
        expected.GetPlane(0).Span.Fill(255);
        new GlyphPainter(font.Instance).Draw(
            new Canvas(expected) { Matrix = Matrix3x2D.Scale(2, 2) },
            run,
            new PointD(10, 70),
            30,
            s_blue
        );
        using PixelBuffer actual = PdfWritten.Render(pdf, scale: 2);
        AssertAlike(expected, actual);
        Assert.Equal(text, PdfWritten.ReadTexts(pdf)[0].Trim());
    }

    // The mean distance, and how many pixels are far off: edges differ a little where coordinates were rounded.
    private static void AssertAlike(PixelBuffer expected, PixelBuffer actual)
    {
        Assert.Equal((expected.Width, expected.Height), (actual.Width, actual.Height));
        long far = 0;
        for (int y = 0; y < expected.Height; y++)
        {
            ReadOnlySpan<byte> a = expected.GetRow(0, y),
                b = actual.GetRow(0, y);
            for (int x = 0; x < expected.Width; x++)
            {
                int most = 0;
                for (int part = 0; part < 4; part++)
                    most = Math.Max(most, Math.Abs(a[(x * 4) + part] - b[(x * 4) + part]));
                if (most > 24)
                    far++;
            }
        }

        double share = (double)far / (expected.Width * expected.Height);
        Assert.True(share < 0.002, $"{share:P2} of the pixels are another colour.");
    }

    private static GraphicsPath Star(double x, double y, double radius)
    {
        var path = new PathBuilder();
        for (int i = 0; i < 5; i++)
        {
            (double sin, double cos) = Math.SinCos(i * 4 * Math.PI / 5);
            if (i == 0)
                path.MoveTo(x + (radius * sin), y - (radius * cos));
            else
                path.LineTo(x + (radius * sin), y - (radius * cos));
        }

        return path.Close().ToPath();
    }

    private static PixelBuffer Picture()
    {
        PixelBuffer picture = PixelBuffer.Allocate(8, 8, PixelFormat.Rgba8);
        for (int y = 0; y < 8; y++)
        {
            Span<byte> row = picture.GetRow(0, y);
            for (int x = 0; x < 8; x++)
                ((ReadOnlySpan<byte>)[(byte)(x * 36), (byte)(y * 36), 90, (byte)((x + y) % 5 == 0 ? 80 : 255)]).CopyTo(
                    row[(x * 4)..]
                );
        }

        return picture;
    }

    private interface ISurface
    {
        double Opacity { set; }

        PaintBlend Blend { set; }

        void Save();

        void Restore();

        void Transform(Matrix3x2D matrix);

        void Clip(GraphicsPath path, FillRule rule);

        void Fill(GraphicsPath path, Paint paint, FillRule rule);

        void Stroke(GraphicsPath path, Stroke stroke, Paint paint);

        void BeginGroup();

        void EndGroup();

        void Text(string text, PointD origin, double size, Paint paint);
    }

    private sealed class PageSurface(PdfPageWriter page) : ISurface
    {
        public double Opacity
        {
            set => page.Opacity = value;
        }

        public PaintBlend Blend
        {
            set => page.Blend = value;
        }

        public void Save() => page.Save();

        public void Restore() => page.Restore();

        public void Transform(Matrix3x2D matrix) => page.Transform(matrix);

        public void Clip(GraphicsPath path, FillRule rule) => page.Clip(path, rule);

        public void Fill(GraphicsPath path, Paint paint, FillRule rule) => page.Fill(path, paint, rule);

        public void Stroke(GraphicsPath path, Stroke stroke, Paint paint) => page.Stroke(path, stroke, paint);

        public void BeginGroup() => page.BeginGroup();

        public void EndGroup() => page.EndGroup();

        public void Text(string text, PointD origin, double size, Paint paint) =>
            page.DrawText(text, PdfWritten.Load(), size, origin, paint);
    }

    private sealed class CanvasSurface(Canvas canvas) : ISurface
    {
        public double Opacity
        {
            set => canvas.Opacity = value;
        }

        public PaintBlend Blend
        {
            set => canvas.Blend = value;
        }

        public void Save() => canvas.Save();

        public void Restore() => canvas.Restore();

        public void Transform(Matrix3x2D matrix) => canvas.Transform(matrix);

        public void Clip(GraphicsPath path, FillRule rule) => canvas.Clip(path, rule);

        public void Fill(GraphicsPath path, Paint paint, FillRule rule) => canvas.Fill(path, paint, rule);

        public void Stroke(GraphicsPath path, Stroke stroke, Paint paint) => canvas.Stroke(path, stroke, paint);

        public void BeginGroup() => canvas.BeginGroup();

        public void EndGroup() => canvas.EndGroup();

        public void Text(string text, PointD origin, double size, Paint paint)
        {
            ShapingFont font = PdfWritten.Load();
            GlyphRun run = TextShaper.Shape(font, text, 0, text.Length, new ShapingOptions());
            new GlyphPainter(font.Instance).Draw(canvas, run, origin, size, paint);
        }
    }
}

using System.Numerics;
using System.Runtime.InteropServices;
using Darkraise.Graphics;
using Darkraise.Graphics.Rasterization;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Tests.Graphics;

public sealed class CanvasTests
{
    private static readonly PixelFormat Premultiplied = new(
        ColorModel.Rgb,
        SampleType.Float32,
        AlphaMode.Premultiplied,
        ChannelOrder.Rgb
    );

    private static readonly Paint Red = new SolidPaint(new ColorRgba(255, 0, 0, 255));
    private static readonly Paint Blue = new SolidPaint(new ColorRgba(0, 0, 255, 255));

    public static TheoryData<string> Blends =>
        [.. PaintScene.All.Where(scene => scene.Value.Blend is not null).Select(scene => scene.Key)];

    public static TheoryData<string> Formats =>
        ["Gray8", "Gray16", "Rgb8", "Rgba8", "Bgra8", "Rgba16", "Bgra16", "RgbaHalf", "RgbaFloat"];

    [Theory]
    [MemberData(nameof(Blends))]
    public void A_blend_gives_Skias_colours(string name)
    {
        PaintScene scene = PaintScene.All[name];
        using PixelBuffer target = PixelBuffer.Allocate(64, 64, Premultiplied);
        var canvas = new Canvas(target);
        var all = GraphicsPath.Rectangle(new RectD(0, 0, 64, 64));

        canvas.Fill(all, new LinearGradientPaint(new(0, 0), new(64, 0), scene.Stops));
        canvas.Blend = scene.Blend!.Value;
        canvas.Fill(all, new LinearGradientPaint(new(0, 64), new(0, 0), scene.Stops));

        PaintTests.AssertColors(scene, Pixels(target));
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void A_kept_coverage_draws_what_the_path_does(string name)
    {
        var format = (PixelFormat)typeof(PixelFormat).GetField(name)!.GetValue(null)!;
        GraphicsPath path = GraphicsPath.Ellipse(new RectD(1.3, 2.6, 17.1, 11.9));
        foreach (bool isPlain in (bool[])[true, false])
        {
            using PixelBuffer expected = PixelBuffer.Allocate(40, 30, format);
            using PixelBuffer actual = PixelBuffer.Allocate(40, 30, format);
            var ink = new SolidPaint(new ColorRgba(200, 30, 90, isPlain ? (byte)255 : (byte)120));
            var canvases = (Expected: new Canvas(expected), Actual: new Canvas(actual));
            foreach (Canvas canvas in (Canvas[])[canvases.Expected, canvases.Actual])
            {
                canvas.Fill(GraphicsPath.Rectangle(new RectD(0, 0, 40, 15)), new SolidPaint(new ColorRgba(255, 255, 255, 255)));
                canvas.Clip(GraphicsPath.Rectangle(new RectD(2, 3, 35, 24)));
                if (!isPlain)
                    canvas.Clip(GraphicsPath.Ellipse(new RectD(0, 0, 40, 30)));
            }

            PathCoverage coverage = canvases.Actual.GetCoverage(path, Matrix3x2D.Identity)!;
            foreach ((int x, int y) in ((int, int)[])[(0, 0), (9, 4), (-12, -7), (30, 22), (-50, 0), (0, 90)])
            {
                canvases.Expected.Matrix = new Matrix3x2D(1, 0, 0, 1, x, y);
                canvases.Expected.Fill(path, ink);
                canvases.Actual.Cover(coverage, x, y, ink);
            }

            for (int y = 0; y < 30; y++)
                Assert.True(expected.GetRow(0, y).SequenceEqual(actual.GetRow(0, y)), $"{name}: row {y}");
        }
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public void Bands_are_the_same_as_the_whole(string name)
    {
        var format = (PixelFormat)typeof(PixelFormat).GetField(name)!.GetValue(null)!;
        using PixelBuffer whole = PixelBuffer.Allocate(80, 60, format);
        DrawAll(new Canvas(whole));

        foreach (int rows in (int[])[1, 7, 32])
        {
            for (int y = 0; y < 60; y += rows)
            {
                using PixelBuffer band = PixelBuffer.Allocate(80, Math.Min(rows, 60 - y), format);
                DrawAll(new Canvas(band, new PointI(0, y)));
                for (int row = 0; row < band.Height; row++)
                    Assert.True(
                        whole.GetRow(0, y + row).SequenceEqual(band.GetRow(0, row)),
                        $"{name}: row {y + row} of bands of {rows}"
                    );
            }
        }

        bool drawn = false;
        for (int y = 0; y < 60; y++)
            drawn |= whole.GetRow(0, y).ContainsAnyExcept((byte)0);
        Assert.True(drawn);
    }

    private static void DrawAll(Canvas canvas)
    {
        GradientStop[] stops = [new(0, new Vector4(1, 0.2f, 0, 1)), new(1, new Vector4(0, 0.4f, 1, 0.3f))];
        canvas.Fill(GraphicsPath.Rectangle(new RectD(0, 0, 80, 60)), new LinearGradientPaint(new(0, 0), new(80, 60), stops));
        canvas.Save();
        canvas.Clip(GraphicsPath.Ellipse(new RectD(5.3, 4.1, 60, 50)));
        canvas.Transform(new Matrix3x2D(0.9, -0.3, 0.3, 0.9, 6, 2));
        canvas.Opacity = 0.7;
        canvas.Blend = PaintBlend.Overlay;
        canvas.BeginGroup(isolated: false, knockout: true);
        canvas.Fill(GraphicsPath.Ellipse(new RectD(10, 10, 40, 30)), new RadialGradientPaint(new(30, 25), 25, stops));
        canvas.Stroke(GraphicsPath.Rectangle(new RectD(20, 5, 30, 40)), new Stroke(5) { Dashes = [9, 4] }, Red);
        canvas.EndGroup();
        canvas.Restore();
        canvas.BeginGroup();
        canvas.Fill(GraphicsPath.Rectangle(new RectD(0, 20, 80, 20)), new LinearGradientPaint(new(0, 0), new(80, 0), stops));
        canvas.Mask = canvas.EndMask(MaskKind.Luminosity);
        canvas.Stroke(new PathBuilder().MoveTo(0, 0).LineTo(80, 60).ToPath(), new Stroke(0), Blue);
        canvas.Fill(GraphicsPath.Ellipse(new RectD(30, 10, 40, 40)), Blue, FillRule.EvenOdd);
    }

    // PDF 1.7, 11.4: random groups in groups on one pixel, against the general formulas.
    [Fact]
    public void Groups_follow_the_formulas_of_PDF()
    {
        var random = new Random(114);
        for (int i = 0; i < 4_000; i++)
        {
            Node[] page = [.. Enumerable.Range(0, random.Next(1, 4)).Select(_ => Node.Next(random, 0))];
            Vector4 under = Node.Color(random) with { W = random.Next(3) / 2f };
            using PixelBuffer target = PixelBuffer.Allocate(1, 1, Premultiplied);
            Vector4 stored = (under with { W = 1 }) * under.W;
            MemoryMarshal.Write(target.GetRow(0, 0), stored);
            var canvas = new Canvas(target);

            foreach (Node node in page)
                node.Draw(canvas);

            (double[] c, double alpha) = Node.Page(page, under);
            Vector4 actual = Pixels(target)[0];
            var expected = new Vector4((float)(c[0] * alpha), (float)(c[1] * alpha), (float)(c[2] * alpha), (float)alpha);
            Assert.True((expected - actual).Length() < 0.002f, $"page {i}: expected {expected}, found {actual}");
        }
    }

    [Fact]
    public void A_group_that_is_not_isolated_changes_nothing_by_itself()
    {
        using PixelBuffer alone = PixelBuffer.Allocate(40, 40, Premultiplied);
        using PixelBuffer grouped = PixelBuffer.Allocate(40, 40, Premultiplied);
        foreach (PixelBuffer target in (PixelBuffer[])[alone, grouped])
        {
            var canvas = new Canvas(target);
            canvas.Fill(GraphicsPath.Rectangle(new RectD(3, 0, 30, 40)), new SolidPaint(new Vector4(0.9f, 0.6f, 0.2f, 0.8f)));
            if (target == grouped)
                canvas.BeginGroup(isolated: false);
            canvas.Blend = PaintBlend.Multiply;
            canvas.Fill(GraphicsPath.Ellipse(new RectD(1, 1, 30, 30)), new SolidPaint(new Vector4(0.3f, 0.8f, 0.9f, 0.7f)));
            canvas.Blend = PaintBlend.Difference;
            canvas.Fill(GraphicsPath.Ellipse(new RectD(10, 8, 28, 30)), Blue);
            if (target == grouped)
                canvas.EndGroup();
        }

        Vector4[] expected = Pixels(alone),
            actual = Pixels(grouped);
        for (int i = 0; i < expected.Length; i++)
            Assert.True((expected[i] - actual[i]).Length() < 1e-4f, $"{i}: expected {expected[i]}, found {actual[i]}");
    }

    [Fact]
    public void A_clip_multiplies_the_coverage_once_for_a_group()
    {
        using PixelBuffer target = PixelBuffer.Allocate(4, 1, Premultiplied);
        var canvas = new Canvas(target);
        canvas.Clip(GraphicsPath.Rectangle(new RectD(0.5, 0, 2, 1)));
        canvas.BeginGroup();
        canvas.Fill(GraphicsPath.Rectangle(new RectD(0, 0, 4, 1)), Red);
        canvas.Fill(GraphicsPath.Rectangle(new RectD(0, 0, 4, 1)), Red);
        canvas.EndGroup();

        float[] alpha = [.. Pixels(target).Select(color => color.W)];

        Assert.Equal(0.5f, alpha[0], 0.01f);
        Assert.Equal(1, alpha[1]);
        Assert.Equal(0.5f, alpha[2], 0.01f);
        Assert.Equal(0, alpha[3]);
    }

    [Fact]
    public void A_clip_of_whole_pixels_takes_no_memory()
    {
        using PixelBuffer target = PixelBuffer.Allocate(100, 100, PixelFormat.Rgba8);
        var canvas = new Canvas(target, limits: new GraphicsLimits { MaxLayerBytes = 1 });

        canvas.Clip(GraphicsPath.Rectangle(new RectD(10, 20, 30, 40)));

        Assert.Equal(new RectI(10, 20, 30, 40), canvas.ClipBounds);
        Assert.Throws<LimitExceededException>(() => canvas.Clip(GraphicsPath.Ellipse(new RectD(10, 20, 30, 40))));
        Assert.Throws<LimitExceededException>(() => canvas.BeginGroup());
        Assert.Throws<InvalidOperationException>(canvas.EndGroup);
    }

    [Fact]
    public void What_is_over_gives_its_memory_back()
    {
        using PixelBuffer target = PixelBuffer.Allocate(100, 100, PixelFormat.Rgba8);
        // One group of 40 bytes a pixel and two clips of one byte.
        var canvas = new Canvas(target, limits: new GraphicsLimits { MaxLayerBytes = 420_000 });
        GraphicsPath circle = GraphicsPath.Ellipse(new RectD(0, 0, 100, 100));
        for (int i = 0; i < 20; i++)
        {
            canvas.Save();
            canvas.Clip(circle);
            canvas.Clip(circle);
            canvas.Clip(GraphicsPath.Rectangle(new RectD(0, 0, 100, 99)));
            canvas.BeginGroup(isolated: false);
            canvas.Save();
            canvas.Clip(circle);
            canvas.EndGroup();
            canvas.Restore();
        }

        Assert.Equal(new RectI(0, 0, 100, 100), canvas.ClipBounds);
        canvas.BeginGroup(isolated: false);
        Assert.Throws<LimitExceededException>(() => canvas.BeginGroup(isolated: false));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(200, 200)]
    public void A_clip_that_is_empty_hides_everything(double x, double width)
    {
        using PixelBuffer target = PixelBuffer.Allocate(20, 20, PixelFormat.Rgba8);
        var canvas = new Canvas(target);
        canvas.Clip(GraphicsPath.Ellipse(new RectD(x, x, width, width)));

        canvas.BeginGroup();
        canvas.Fill(GraphicsPath.Rectangle(new RectD(0, 0, 20, 20)), Red);
        canvas.Stroke(GraphicsPath.Rectangle(new RectD(0, 0, 20, 20)), new Stroke(3), Red);
        canvas.EndGroup();

        Assert.False(target.GetPlane(0).Span.ContainsAnyExcept((byte)0));
    }

    [Fact]
    public void A_mask_hides_by_alpha_or_luminosity()
    {
        byte[] inverted = [.. Enumerable.Range(0, 256).Select(i => (byte)(255 - i))];
        AssertThrough(0.4f, 0, MaskKind.Alpha, null, []);
        AssertThrough(0.6f, 1, MaskKind.Alpha, null, inverted);
        // The mask's green counts 0.59 of its 0.4 alpha; under it lies black, or white with the rest.
        AssertThrough(0.236f, 0, MaskKind.Luminosity, null, []);
        AssertThrough(0.836f, 1, MaskKind.Luminosity, new ColorRgba(255, 255, 255, 255), []);

        static void AssertThrough(float inside, float outside, MaskKind kind, ColorRgba? backdrop, byte[] transfer)
        {
            using PixelBuffer target = PixelBuffer.Allocate(8, 1, Premultiplied);
            var canvas = new Canvas(target);
            canvas.Save();
            canvas.Clip(GraphicsPath.Rectangle(new RectD(0, 0, 4, 1)));
            canvas.BeginGroup();
            canvas.Fill(GraphicsPath.Rectangle(new RectD(0, 0, 8, 1)), new SolidPaint(new Vector4(0, 1, 0, 0.4f)));
            Mask mask = canvas.EndMask(kind, backdrop, transfer);
            canvas.Restore();
            canvas.Mask = mask;
            canvas.Fill(GraphicsPath.Rectangle(new RectD(0, 0, 8, 1)), Red);
            Vector4[] pixels = Pixels(target);
            Assert.Equal(inside, pixels[1].W, 0.003f);
            Assert.Equal(outside, pixels[6].W);
        }
    }

    [Fact]
    public void Drawing_leaves_the_pixels_beside_a_shape_alone()
    {
        // A clear pixel with a colour, which going through multiplied colours would lose.
        using PixelBuffer target = PixelBuffer.Allocate(30, 1, PixelFormat.Rgba8);
        for (int x = 0; x < 30; x++)
            new byte[] { 9, 8, 7, 0 }.CopyTo(target.GetRow(0, 0)[(x * 4)..]);

        new Canvas(target).Fill(GraphicsPath.Rectangle(new RectD(4.5, 0, 20, 1)), Red);

        Span<byte> row = target.GetRow(0, 0);
        Assert.Equal([9, 8, 7, 0], row[(3 * 4)..(4 * 4)].ToArray());
        Assert.Equal([255, 0, 0, 127], row[(4 * 4)..(5 * 4)].ToArray());
        Assert.Equal([255, 0, 0, 255], row[(5 * 4)..(6 * 4)].ToArray());
        Assert.Equal([9, 8, 7, 0], row[(25 * 4)..(26 * 4)].ToArray());
    }

    [Fact]
    public void A_picture_fills_its_rectangle()
    {
        using PixelBuffer picture = PaintScene.Picture();
        using PixelBuffer target = PixelBuffer.Allocate(12, 9, PixelFormat.Rgba8);

        new Canvas(target).DrawImage(picture, new RectD(2, 1, 9, 7));

        for (int y = 0; y < 7; y++)
            Assert.Equal(picture.GetRow(0, y).ToArray(), target.GetRow(0, y + 1).Slice(8, 36).ToArray());
        Assert.False(target.GetRow(0, 0).ContainsAnyExcept((byte)0));
        Assert.Equal(0, target.GetRow(0, 1)[7]);
    }

    [Fact]
    public void States_and_groups_must_match()
    {
        using PixelBuffer target = PixelBuffer.Allocate(4, 4, PixelFormat.Rgba8);
        var canvas = new Canvas(target) { Opacity = 0.5 };
        Assert.Throws<InvalidOperationException>(canvas.Restore);
        canvas.Save();
        canvas.Blend = PaintBlend.Hue;
        canvas.BeginGroup();
        Assert.Equal(1, canvas.Opacity);
        Assert.Equal(PaintBlend.Normal, canvas.Blend);
        Assert.Throws<InvalidOperationException>(canvas.Restore);
        canvas.Save();
        canvas.EndGroup();
        Assert.Equal(PaintBlend.Hue, canvas.Blend);
        canvas.Restore();
        Assert.Equal(PaintBlend.Normal, canvas.Blend);
        Assert.Equal(0.5, canvas.Opacity);

        canvas.BeginGroup(isolated: false);
        Assert.Throws<InvalidOperationException>(() => canvas.EndMask(MaskKind.Alpha));
        Assert.Throws<ArgumentException>(() => canvas.EndMask(MaskKind.Alpha, transfer: new byte[3]));
        canvas.EndGroup();
        Assert.Throws<ArgumentOutOfRangeException>(() => canvas.Opacity = double.NaN);
        Assert.Throws<ArgumentOutOfRangeException>(() => canvas.Blend = (PaintBlend)16);
        using PixelBuffer cmyk = PixelBuffer.Allocate(4, 4, PixelFormat.Cmyk8);
        Assert.Throws<NotSupportedException>(() => new Canvas(cmyk));
    }

    [Fact]
    public void A_drawing_can_be_stopped()
    {
        using var stop = new CancellationTokenSource();
        using PixelBuffer target = PixelBuffer.Allocate(4, 4, PixelFormat.Rgba8);
        var canvas = new Canvas(target, cancellationToken: stop.Token);
        canvas.BeginGroup();
        stop.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => canvas.Fill(GraphicsPath.Rectangle(new RectD(0, 0, 4, 4)), Red));
        Assert.ThrowsAny<OperationCanceledException>(canvas.EndGroup);
    }

    private static Vector4[] Pixels(PixelBuffer premultiplied)
    {
        var pixels = new List<Vector4>();
        for (int y = 0; y < premultiplied.Height; y++)
            pixels.AddRange(MemoryMarshal.Cast<byte, Vector4>(premultiplied.GetRow(0, y)));
        return [.. pixels];
    }

    // An object or a group on one pixel, in straight colours and double precision.
    private sealed record Node(
        Vector4 Paint,
        double Width,
        PaintBlend Blend,
        double Opacity,
        bool Isolated,
        bool Knockout,
        Node[]? Children
    )
    {
        private static readonly PaintBlend[] Used =
        [
            PaintBlend.Normal,
            PaintBlend.Normal,
            PaintBlend.Multiply,
            PaintBlend.Screen,
            PaintBlend.Difference,
        ];

        internal static Vector4 Color(Random random) =>
            new(random.NextSingle(), random.NextSingle(), random.NextSingle(), random.Next(5) / 4f);

        internal static Node Next(Random random, int depth)
        {
            Node[]? children =
                depth < 3 && random.Next(3) == 0
                    ? [.. Enumerable.Range(0, random.Next(1, 4)).Select(_ => Next(random, depth + 1))]
                    : null;
            return new Node(
                Color(random),
                random.Next(1, 4) / 3.0,
                Used[random.Next(Used.Length)],
                random.Next(1, 4) / 3.0,
                random.Next(2) == 0,
                random.Next(2) == 0,
                children
            );
        }

        internal void Draw(Canvas canvas)
        {
            canvas.Save();
            canvas.Blend = Blend;
            canvas.Opacity = Opacity;
            if (Children is null)
            {
                canvas.Fill(GraphicsPath.Rectangle(new RectD(0, 0, Width, 1)), new SolidPaint(Paint));
            }
            else
            {
                canvas.BeginGroup(Isolated, Knockout);
                foreach (Node child in Children)
                    child.Draw(canvas);
                canvas.EndGroup();
            }

            canvas.Restore();
        }

        internal static (double[] Color, double Alpha) Page(Node[] page, Vector4 under)
        {
            (double[] all, _, _, double alpha) = Compose(page, [under.X, under.Y, under.Z], under.W, false);
            return (all, alpha);
        }

        // The colour with the backdrop, the shape, the group's own alpha and the alpha with the backdrop.
        private static (double[] All, double Shape, double Own, double Alpha) Compose(
            Node[] nodes,
            double[] c0,
            double a0,
            bool knockout
        )
        {
            double shape = 0,
                own = 0,
                alpha = a0;
            double[] c = c0;
            foreach (Node node in nodes)
            {
                (double[] cb, double ab, double ownBefore) = knockout ? (c0, a0, 0) : (c, alpha, own);
                (double[] cs, double fs, double alphaS) = node.Source(cb, ab);
                shape = Union(shape, fs);
                own = ((1 - fs) * own) + ((fs - alphaS) * ownBefore) + alphaS;
                double next = Union(a0, own);
                var mixed = new double[3];
                for (int i = 0; i < 3 && next > 0; i++)
                {
                    double blended = ((1 - ab) * cs[i]) + (ab * Mix(node.Blend, cb[i], cs[i]));
                    mixed[i] = (((1 - fs) * alpha * c[i]) + ((fs - alphaS) * ab * cb[i]) + (alphaS * blended)) / next;
                }

                (c, alpha) = (mixed, next);
            }

            return (c, shape, own, alpha);
        }

        private (double[] Color, double Shape, double Alpha) Source(double[] cb, double ab)
        {
            if (Children is null)
            {
                // The rasterizer has 256 columns in a pixel, and like FreeType's it takes one level off in this direction.
                double share = (Math.Round(Width * 256) - 1) / 255;
                return ([Paint.X, Paint.Y, Paint.Z], share, share * Paint.W * Opacity);
            }

            double a0 = Isolated ? 0 : ab;
            (double[] all, double shape, double own, _) = Compose(Children, Isolated ? [0, 0, 0] : cb, a0, Knockout);
            var c = new double[3];
            for (int i = 0; i < 3 && own > 0; i++)
                c[i] = Math.Max(0, Isolated ? all[i] : all[i] + ((all[i] - cb[i]) * ((a0 / own) - a0)));
            return (c, shape, own * Opacity);
        }

        private static double Union(double a, double b) => a + b - (a * b);

        private static double Mix(PaintBlend blend, double b, double s) =>
            blend switch
            {
                PaintBlend.Multiply => b * s,
                PaintBlend.Screen => b + s - (b * s),
                PaintBlend.Difference => Math.Abs(b - s),
                _ => s,
            };
    }
}

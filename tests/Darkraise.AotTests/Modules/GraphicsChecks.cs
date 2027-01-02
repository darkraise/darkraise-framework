using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using Darkraise.Graphics;
using Darkraise.Graphics.Text;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Text.Fonts;

namespace Darkraise.AotTests.Modules;

internal static class GraphicsChecks
{
    private static readonly Paint Red = new SolidPaint(new ColorRgba(255, 0, 0, 255));

    internal static void Register(List<Check> checks)
    {
        checks.Add(new("Graphics", "Gradients, meshes and pictures give their colours", Paints));
        checks.Add(new("Graphics/Rasterization", "A shape's edge covers the share of its area", Coverage));
        checks.Add(new("Graphics/Stroking", "A dashed line covers its dashes", Strokes));
        checks.Add(new("Graphics/Compositing", "Groups, clips, masks and blends mix by their formulas", Groups));
        checks.Add(new("Graphics/Compositing", "simd TargetSurface.Composite", CompositeBytes));
        checks.Add(new("Graphics/PathOperations", "Two squares combine into the outline of each operation", Combine));
        checks.Add(new("Graphics/Text", "A glyph is drawn at its place, plain and bold", Glyphs));
        checks.Add(new("Text/Fonts/Bitmaps", "A glyph is drawn from its font's bitmap", BitmapGlyph));
        checks.Add(new("Text/Fonts/Color", "A glyph is drawn in a gradient of its font's colours", ColorGlyph));
    }

    private static void Paints(CheckContext context)
    {
        GradientStop[] stops = [new(0, new Vector4(0, 0, 0, 1)), new(1, Vector4.One)];
        var pixels = new Vector4[10];
        new LinearGradientPaint(new(0, 0), new(10, 0), stops).Fill(Matrix3x2D.Identity, 0, 0, pixels);
        Near(context, pixels[2], new Vector4(0.25f, 0.25f, 0.25f, 1), "linear");
        new RadialGradientPaint(new(0, 0.5), 10, stops).Fill(Matrix3x2D.Identity, 0, 0, pixels);
        Near(context, pixels[4], new Vector4(0.45f, 0.45f, 0.45f, 1), "radial");
        new ConicGradientPaint(new(5, 5), stops).Fill(Matrix3x2D.Identity, 5, 5, pixels.AsSpan(0, 1));
        Near(context, pixels[0], new Vector4(0.125f, 0.125f, 0.125f, 1), "conic");

        MeshVertex[] corners =
        [
            new(new(0, 0), new Vector4(0, 0, 0, 1)),
            new(new(10, 0), new Vector4(1, 0, 0, 1)),
            new(new(0, 10), new Vector4(0, 0, 0, 1)),
            new(new(10, 10), new Vector4(1, 0, 0, 1)),
        ];
        MeshPaint.FromLattice(corners, 2).Fill(Matrix3x2D.Identity, 0, 3, pixels);
        Near(context, pixels[6], new Vector4(0.65f, 0, 0, 1), "mesh");

        using PixelBuffer picture = PixelBuffer.Allocate(2, 1, PixelFormat.Gray8);
        picture.GetRow(0, 0)[1] = 255;
        new ImagePaint(picture, TileMode.Repeat, TileMode.Repeat).Fill(Matrix3x2D.Scale(0.5, 0.5), 0, 0, pixels);
        Near(context, pixels[5], new Vector4(0.25f, 0.25f, 0.25f, 1), "picture");
    }

    private static void Coverage(CheckContext context)
    {
        byte[] row = Draw(canvas => canvas.Fill(GraphicsPath.Rectangle(new RectD(1.25, 0, 3, 1)), Red));
        context.Require(
            row[3] == 0 && row[7] is 191 or 192 && row[11] == 255 && row[19] is 63 or 64,
            $"alphas {row[3]}, {row[7]}, {row[11]}, {row[19]}"
        );
    }

    private static void Strokes(CheckContext context)
    {
        GraphicsPath line = new PathBuilder().MoveTo(0, 0.5).LineTo(8, 0.5).ToPath();
        byte[] row = Draw(canvas => canvas.Stroke(line, new Stroke(1) { Dashes = [2, 1] }, Red));
        byte[] alphas = [.. Enumerable.Range(0, 8).Select(x => row[(x * 4) + 3])];
        context.Require(alphas.SequenceEqual(new byte[] { 255, 255, 0, 255, 255, 0, 255, 255 }), string.Join(' ', alphas));
    }

    private static void Groups(CheckContext context)
    {
        GraphicsPath all = GraphicsPath.Rectangle(new RectD(0, 0, 8, 1));
        byte[] row = Draw(canvas =>
        {
            canvas.Fill(all, new SolidPaint(new ColorRgba(255, 255, 0, 255)));
            canvas.Clip(GraphicsPath.Rectangle(new RectD(0, 0, 4, 1)));
            canvas.BeginGroup();
            canvas.Fill(all, new SolidPaint(new ColorRgba(255, 255, 255, 128)));
            canvas.Mask = canvas.EndMask(MaskKind.Alpha);
            canvas.Blend = PaintBlend.Multiply;
            canvas.BeginGroup(isolated: false, knockout: true);
            canvas.Fill(all, Red);
            canvas.Fill(all, new SolidPaint(new ColorRgba(0, 255, 255, 255)));
            canvas.EndGroup();
        });
        // Cyan times yellow is green, and half of it shows through the mask.
        context.Require(
            Math.Abs(row[0] - 127) <= 1 && row[1] == 255 && row[2] == 0 && row[16] == 255 && row[17] == 255,
            string.Join(' ', row)
        );
    }

    private static void CompositeBytes(CheckContext context)
    {
        var random = new Random(2701);
        foreach (PixelFormat format in (PixelFormat[])[PixelFormat.Rgba8, PixelFormat.Bgra8])
        {
            using PixelBuffer target = PixelBuffer.Allocate(256, 1, format);
            for (int trial = 0; trial < 64; trial++)
            {
                byte[] before = new byte[1024];
                random.NextBytes(before);
                before.CopyTo(target.GetRow(0, 0));
                var colors = new Vector4[256];
                for (int i = 0; i < colors.Length; i++)
                {
                    float alpha = random.Next(4) is var kind && kind < 2 ? kind : random.NextSingle();
                    colors[i] = new Vector4(random.NextSingle(), random.NextSingle(), random.NextSingle(), 1) * alpha;
                    before[(i * 4) + 3] = random.Next(4) == 0 ? (byte)255 : before[(i * 4) + 3];
                }

                before.CopyTo(target.GetRow(0, 0));
                new TargetSurface(target, new PointI(0, 0)).Composite(0, 0, colors, default, PaintBlend.Normal);
                ReadOnlySpan<byte> after = target.GetRow(0, 0);
                for (int i = 0; i < after.Length; i++)
                {
                    byte expected = Over(before.AsSpan(i & ~3, 4), colors[i / 4], i % 4, format == PixelFormat.Bgra8);
                    context.Require(after[i] == expected, $"{format} byte {i}: expected {expected}, found {after[i]}");
                }
            }
        }
    }

    // One part of a straight 8-bit pixel under a multiplied colour, in plain arithmetic.
    private static byte Over(ReadOnlySpan<byte> pixel, Vector4 upper, int part, bool isBgr)
    {
        if (upper == Vector4.Zero)
            return pixel[part];
        float lowerAlpha = pixel[3] * (1 / 255f),
            alpha = upper.W + (lowerAlpha * (1 - upper.W));
        float value = alpha;
        if (part < 3)
        {
            float lower = pixel[part] * (1 / 255f);
            if (lowerAlpha != 1)
                lower *= lowerAlpha;
            value = upper[isBgr ? 2 - part : part] + (lower * (1 - upper.W));
            if (alpha is > 0 and < 1)
                value /= alpha;
        }

        return (byte)((Math.Clamp(value, 0, 1) * 255f) + 0.5f);
    }

    private static void Combine(CheckContext context)
    {
        GraphicsPath first = GraphicsPath.Rectangle(new RectD(0, 0, 4, 4)),
            second = GraphicsPath.Rectangle(new RectD(2, 2, 4, 4));
        int[] corners =
        [
            .. Enum.GetValues<PathOperation>().Select(operation => first.Combine(second, operation).Verbs.Count(PathVerb.Line)),
        ];
        RectD shared = first.Combine(second, PathOperation.Intersection).GetControlBounds();
        context.Require(shared == new RectD(2, 2, 2, 2), $"the shared square is {shared}");
        context.Require(corners.All(count => count >= 3), string.Join(' ', corners));
    }

    private static void Glyphs(CheckContext context)
    {
        FontInstance font = FontFile.Read(FontSamples.TrueType).Faces[0].DefaultInstance;
        RectD plain = new GlyphPainter(font).GetOutline(6).GetControlBounds(),
            bold = new GlyphPainter(font, new GlyphStyle { Embolden = 0.1 }).GetOutline(6).GetControlBounds();
        context.Require(Math.Abs(bold.Width - plain.Width - 0.1) < 1e-3, $"{plain} became {bold}");

        // Its middle on the row, and then far to the right of it.
        var middle = new PointD(4 - ((plain.X + (plain.Width / 2)) * 8), 0.5 - ((plain.Y + (plain.Height / 2)) * 8));
        byte[] near = Draw(canvas => new GlyphPainter(font).Draw(canvas, [new(6, middle)], 8, Red)),
            far = Draw(canvas => new GlyphPainter(font).Draw(canvas, [new(6, new PointD(middle.X + 100, middle.Y))], 8, Red));
        context.Require(near.Any(value => value != 0) && far.All(value => value == 0), string.Join(' ', near));
    }

    private static void ColorGlyph(CheckContext context)
    {
        // Glyph 6 in a gradient from palette colour 0, red, at x 55 to colour 1, blue, at x 513.
        byte[] colors =
        [
            .. (byte[])[0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 34, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0],
            .. (byte[])[0, 0, 0, 1, 0, 6, 0, 0, 0, 10],
            .. (byte[])[10, 0, 0, 6, 0, 6],
            .. (byte[])[4, 0, 0, 16, 0, 55, 0, 0, 2, 1, 0, 0, 0, 55, 0, 100],
            .. (byte[])[0, 0, 2, 0, 0, 0, 0, 0x40, 0, 0x40, 0, 0, 1, 0x40, 0],
        ];
        byte[] palette = [0, 0, 0, 2, 0, 1, 0, 2, 0, 0, 0, 14, 0, 0, 0, 0, 255, 255, 255, 0, 0, 255];
        byte[] file = WithTables(FontSamples.TrueType, ("COLR", colors), ("CPAL", palette));
        var painter = new GlyphPainter(FontFile.Read(file).Faces[0].DefaultInstance);

        // The row goes through the bar of the letter.
        byte[] row = Draw(canvas =>
            painter.Draw(canvas, [new(6, new PointD(0, 4.2))], 14, new SolidPaint(new ColorRgba(0, 255, 0, 255)))
        );

        int[] seen = [.. Enumerable.Range(0, 8).Where(x => row[(x * 4) + 3] > 60)];
        context.Require(seen.Length > 3, $"{seen.Length} pixels are covered: {string.Join(' ', row)}");
        context.Require(seen.All(x => row[(x * 4) + 1] == 0), $"the text's colour shows: {string.Join(' ', row)}");
        context.Require(
            seen.Zip(seen.Skip(1)).All(pair => row[pair.First * 4] > row[pair.Second * 4]),
            $"the red does not fade: {string.Join(' ', row)}"
        );
    }

    private static void BitmapGlyph(CheckContext context)
    {
        // A strike of 8 pixels an em, in which glyph 6 is a row of six pixels of 32 bits, 1 right of the origin and 1 above it.
        byte[] places =
        [
            .. (byte[])[0, 3, 0, 0, 0, 0, 0, 1],
            .. (byte[])[0, 0, 0, 56, 0, 0, 0, 24, 0, 0, 0, 1, 0, 0, 0, 0],
            .. new byte[24],
            .. (byte[])[0, 6, 0, 6, 8, 8, 32, 1],
            .. (byte[])[0, 6, 0, 6, 0, 0, 0, 8],
            .. (byte[])[0, 1, 0, 1, 0, 0, 0, 4, 0, 0, 0, 0, 0, 0, 0, 29],
        ];
        byte[] pixels = [.. Enumerable.Range(0, 6).SelectMany(i => (byte[])[(byte)(i * 40), 10, 250, 255])];
        byte[] data = [0, 3, 0, 0, 1, 6, 1, 1, 8, .. pixels];
        byte[] file = WithTables(FontSamples.TrueType, ("CBLC", places), ("CBDT", data));
        var painter = new GlyphPainter(FontFile.Read(file).Faces[0].DefaultInstance);

        byte[] row = Draw(canvas => painter.Draw(canvas, [new(6, new PointD(0, 1))], 8, Red));

        byte[] expected =
        [
            .. new byte[4],
            .. Enumerable.Range(0, 6).SelectMany(i => (byte[])[250, 10, (byte)(i * 40), 255]),
            .. new byte[4],
        ];
        context.Require(row.SequenceEqual(expected), string.Join(' ', row));
    }

    // The font with more tables at its end; the directory's order and checksums are not checked by readers.
    private static byte[] WithTables(byte[] font, params (string Tag, byte[] Data)[] tables)
    {
        int count = BinaryPrimitives.ReadUInt16BigEndian(font.AsSpan(4)),
            shift = tables.Length * 16;
        byte[] file = [.. font[..(12 + (count * 16))], .. new byte[shift], .. font[(12 + (count * 16))..]];
        BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(4), (ushort)(count + tables.Length));
        for (int i = 0; i < count; i++)
        {
            Span<byte> offset = file.AsSpan(12 + (i * 16) + 8, 4);
            BinaryPrimitives.WriteInt32BigEndian(offset, BinaryPrimitives.ReadInt32BigEndian(offset) + shift);
        }

        foreach ((string tag, byte[] data) in tables)
        {
            Span<byte> entry = file.AsSpan(12 + (count++ * 16), 16);
            Encoding.ASCII.GetBytes(tag, entry);
            BinaryPrimitives.WriteInt32BigEndian(entry[8..], file.Length);
            BinaryPrimitives.WriteInt32BigEndian(entry[12..], data.Length);
            file = [.. file, .. data];
        }

        return file;
    }

    private static byte[] Draw(Action<Canvas> draw)
    {
        using PixelBuffer target = PixelBuffer.Allocate(8, 1, PixelFormat.Rgba8);
        draw(new Canvas(target));
        return target.GetRow(0, 0).ToArray();
    }

    private static void Near(CheckContext context, Vector4 actual, Vector4 expected, string name) =>
        context.Require((actual - expected).Length() < 0.01f, $"{name}: expected {expected}, found {actual}");
}

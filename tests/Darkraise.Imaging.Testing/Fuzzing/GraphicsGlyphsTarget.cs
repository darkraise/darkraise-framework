using System.Buffers.Binary;
using Darkraise.Graphics;
using Darkraise.Graphics.Text;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Text.Fonts;

namespace Darkraise.Imaging.Testing.Fuzzing;

using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

/// <summary>
/// The <c>graphics-glyphs</c> target: the whole input is a font, loaded under the font targets' limits. <see cref="MaxGlyphs"/>
/// of its glyphs, from the one its last two bytes name, are drawn on a small canvas: upright, hinted and turned. It looks for damaged
/// colour graphs, palettes and bitmap strikes; the outlines and the canvas have targets of their own.
/// </summary>
/// <remarks>
/// A glyph refused with one of the three documented types is left out and must leave the canvas's state as it was.
/// </remarks>
public static class GraphicsGlyphsTarget
{
    /// <summary>The most glyphs drawn in a run.</summary>
    public const int MaxGlyphs = 6;

    private const int Width = 48;
    private const int Height = 40;

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "graphics-glyphs",
            ["Darkraise.Graphics.Text", "Darkraise.Text.Fonts.Bitmaps", "Darkraise.Text.Fonts.Color"],
            [
                "src/Darkraise/Graphics/Text",
                "src/Darkraise/Text/Fonts/Bitmaps",
                "src/Darkraise/Text/Fonts/Color",
                "tests/Darkraise.Imaging.Testing/Fuzzing/GraphicsGlyphsTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FontRun.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            FontRun.Budgets,
            null,
            false,
            Run,
            FontRun.IsExpected
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length is < 2 or > FontRun.MaxFileBytes)
            return;
        CancellationToken token = context.CancellationToken;
        FontFile file = FontFile.Read(input, new FontReadOptions { Limits = FontRun.Limits }, token);
        context.MarkIdentifyDone();
        FontFace face = file.Faces[0];
        FontInstance font = face.Axes.Count > 0 ? face.CreateInstance(FontRun.Settings(face)) : face.DefaultInstance;
        int first = BinaryPrimitives.ReadUInt16BigEndian(input.Span[^2..]);

        using PixelBuffer picture = PixelBuffer.Allocate(Width, Height, PixelFormat.Rgba8);
        Draw(new GlyphPainter(font, limits: Bounds.Limits), picture, 20, Matrix3x2D.Identity, first, token);
        Draw(
            new GlyphPainter(font, new GlyphStyle { Hint = true }, Bounds.Limits),
            picture,
            14.5,
            Matrix3x2D.Identity,
            first,
            token
        );
        var turned = new Matrix3x2D(0.8, 0.6, -0.6, 0.8, 10, 0);
        var style = new GlyphStyle { Palette = 1, Slant = 0.2 };
        Draw(new GlyphPainter(font, style, Bounds.Limits), picture, 33, turned, first, token);
    }

    private static void Draw(
        GlyphPainter painter,
        PixelBuffer picture,
        double size,
        Matrix3x2D place,
        int first,
        CancellationToken cancellationToken
    )
    {
        var canvas = new Canvas(picture, limits: Bounds.Limits, cancellationToken: cancellationToken);
        canvas.Transform(place);
        var clip = canvas.ClipBounds;
        int count = painter.Font.Face.GlyphCount;
        for (int i = 0; i < Math.Min(MaxGlyphs, count); i++)
        {
            try
            {
                var glyph = new PlacedGlyph((ushort)((first + i) % count), new PointD(8, 28));
                painter.Draw(canvas, [glyph], size, Bounds.Text, cancellationToken);
            }
            catch (FileFormatException error) when (FontRun.IsExpected(error)) { }

            if (canvas.Matrix != place || canvas.ClipBounds != clip)
                throw new InvalidOperationException("A glyph left the canvas in another state.");
        }
    }

    // Nested, so that only a run initializes it: FuzzTargets.All does not, before SharpFuzz maps its trace memory.
    private static class Bounds
    {
        internal static readonly Paint Text = new SolidPaint(new ColorRgba(200, 20, 90, 180));

        internal static readonly GraphicsLimits Limits = new()
        {
            MaxPathPoints = 4_096,
            MaxEdgePixels = 1 << 18,
            MaxLayerBytes = 1 << 20,
        };
    }
}

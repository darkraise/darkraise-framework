using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

using Color = Darkraise.Win32UI.Graphics.Color;

public sealed class EditorGlyphsTests
{
    private static readonly Color Ink = new(0xDD, 0xDD, 0xDD);

    private static readonly string[] Names =
    [
        nameof(EditorGlyphs.CloneStamp),
        nameof(EditorGlyphs.Healing),
        nameof(EditorGlyphs.ContentAwareFill),
        nameof(EditorGlyphs.Dodge),
        nameof(EditorGlyphs.Burn),
        nameof(EditorGlyphs.Straighten),
        nameof(EditorGlyphs.QuickMask),
        .. AdjustmentDefaults.Tier1.Select(kind => kind.ToString()),
    ];

    public static TheoryData<string> Glyphs()
    {
        var data = new TheoryData<string>();
        foreach (var name in Names)
            data.Add(name);
        return data;
    }

    private static CustomIconPainter Resolve(string name) =>
        name switch
        {
            nameof(EditorGlyphs.CloneStamp) => EditorGlyphs.CloneStamp,
            nameof(EditorGlyphs.Healing) => EditorGlyphs.Healing,
            nameof(EditorGlyphs.ContentAwareFill) => EditorGlyphs.ContentAwareFill,
            nameof(EditorGlyphs.Dodge) => EditorGlyphs.Dodge,
            nameof(EditorGlyphs.Burn) => EditorGlyphs.Burn,
            nameof(EditorGlyphs.Straighten) => EditorGlyphs.Straighten,
            nameof(EditorGlyphs.QuickMask) => EditorGlyphs.QuickMask,
            _ => EditorGlyphs.For(Enum.Parse<AdjustmentKind>(name)),
        };

    private static RecordingDrawingContext Paint(CustomIconPainter glyph, float x, float y, float size)
    {
        var ctx = new RecordingDrawingContext();
        glyph(ctx, x, y, size, Ink);
        return ctx;
    }

    [Theory]
    [MemberData(nameof(Glyphs))]
    public void EveryGlyphStrokesInTheForeground_AtOneAndAHalfPixelsAt16(string name)
    {
        var ctx = Paint(Resolve(name), 10, 20, 16);

        var strokes = ctx.Paths.Where(p => !p.Filled).ToList();
        Assert.NotEmpty(strokes);
        Assert.All(strokes, p => Assert.Equal(1.5f, p.Thickness));
        Assert.All(ctx.Paths, p => Assert.Equal(Ink, p.Color));
    }

    [Theory]
    [MemberData(nameof(Glyphs))]
    public void EveryPointStaysInsideTheSlot_OnWholePixelsAt16(string name)
    {
        var ctx = Paint(Resolve(name), 10, 20, 16);

        var points = ctx.Paths.SelectMany(p => p.Points).ToList();
        Assert.NotEmpty(points);
        Assert.All(
            points,
            point =>
            {
                Assert.InRange(point.X, 10f, 26f);
                Assert.InRange(point.Y, 20f, 36f);
                Assert.Equal(MathF.Round(point.X), point.X, 3);
                Assert.Equal(MathF.Round(point.Y), point.Y, 3);
            }
        );
    }

    [Theory]
    [MemberData(nameof(Glyphs))]
    public void TheStrokeScalesWithTheSlot(string name)
    {
        var ctx = Paint(Resolve(name), 0, 0, 24);

        Assert.All(ctx.Paths.Where(p => !p.Filled), p => Assert.Equal(2.25f, p.Thickness));
        Assert.All(ctx.Paths.SelectMany(p => p.Points), point => Assert.InRange(point.X, 0f, 24f));
    }

    [Fact]
    public void EveryTier1AdjustmentHasItsOwnGlyph_AndOtherKindsHaveNone()
    {
        var glyphs = AdjustmentDefaults.Tier1.Select(EditorGlyphs.For).ToList();

        Assert.Equal(glyphs.Count, glyphs.Distinct().Count());
        Assert.Throws<ArgumentOutOfRangeException>(() => EditorGlyphs.For(AdjustmentKind.Posterize));
    }

    [Fact]
    public void NoTwoGlyphsDrawTheSameShape()
    {
        var shapes = Names
            .Select(name => string.Join(";", Paint(Resolve(name), 0, 0, 16).Paths.SelectMany(p => p.Points)))
            .ToList();

        Assert.Equal(shapes.Count, shapes.Distinct().Count());
    }
}

using System.Collections.Immutable;
using System.Diagnostics;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Canvas;

[Collection("ThemeManager")]
public sealed class SliceOverlayTests
{
    private static readonly SizeI Canvas = new(200, 100);

    private static Slice S(uint id, string name, int x, int y, int w, int h) => new(new SliceId(id), name, new RectI(x, y, w, h));

    private static CanvasViewState View(double scale = 1.0) => new(scale, new PointD(0, 0));

    private static SliceOverlay Overlay(ImmutableArray<Slice> slices, SizeI? canvas = null, params uint[] selected) =>
        new()
        {
            Source = () => slices,
            CanvasSize = () => canvas ?? Canvas,
            Selection = () => ImmutableHashSet.CreateRange(selected.Select(id => new SliceId(id))),
        };

    private static RecordingDrawingContext Paint(SliceOverlay overlay, CanvasViewState view, double dpi = 1.0)
    {
        var ctx = new RecordingDrawingContext();
        SliceOverlay.Paint(ctx, overlay.Outlines(view, dpi), ThemeManager.Current, dpi);
        return ctx;
    }

    [Fact]
    public void AnOutlineSitsInsideTheSlicesOwnDevicePixels()
    {
        var overlay = Overlay([S(1, "hat.tex", 10, 10, 20, 15)]);

        var outline = Assert.Single(overlay.Outlines(View(2.0), dpiScale: 1.0));

        Assert.Equal(new SliceId(1), outline.Id);
        Assert.Equal(20.5f, outline.X);
        Assert.Equal(20.5f, outline.Y);
        Assert.Equal(39f, outline.Width);
        Assert.Equal(29f, outline.Height);
    }

    [Fact]
    public void TheStrokeIsOneDevicePixelWhateverTheDpi()
    {
        var overlay = Overlay([S(1, "hat.tex", 10, 10, 20, 15)]);

        var outline = Assert.Single(overlay.Outlines(View(3.0), dpiScale: 1.5));

        Assert.Equal(20.3333f, outline.X, 3);
        Assert.Equal(20.3333f, outline.Y, 3);
        Assert.Equal(39.3333f, outline.Width, 3);
        Assert.Equal(29.3333f, outline.Height, 3);
        Assert.Equal(1f / 1.5f, SliceOverlay.StrokeThickness(1.5), 5);
        Assert.Equal(1f, SliceOverlay.StrokeThickness(0));
    }

    [Fact]
    public void ASliceSmallerThanAPixelOnScreenStillGetsOne()
    {
        var overlay = Overlay([S(1, "dot", 0, 0, 3, 3)]);

        var outline = Assert.Single(overlay.Outlines(View(0.1), 1.0));

        Assert.Equal(0.5f, outline.X);
        Assert.Equal(0f, outline.Width);
        Assert.Equal(0f, outline.Height);
    }

    [Fact]
    public void StrokeRectIsWhatEveryOutlineUses()
    {
        var bounds = new RectI(10, 10, 20, 15);
        var overlay = Overlay([S(1, "a", bounds.X, bounds.Y, bounds.Width, bounds.Height)]);
        var outline = Assert.Single(overlay.Outlines(View(2.0), 1.0));

        Assert.Equal((outline.X, outline.Y, outline.Width, outline.Height), SliceOverlay.StrokeRect(bounds, View(2.0), 1.0));
    }

    [Fact]
    public void ASliceThatLeavesTheCanvasIsDrawnClippedAndFlagged()
    {
        var overlay = Overlay([S(1, "a", 90, 90, 30, 30)], new SizeI(100, 100));

        var outline = Assert.Single(overlay.Outlines(View(), 1.0));

        Assert.Equal(90.5f, outline.X);
        Assert.Equal(9f, outline.Width);
        Assert.Equal(9f, outline.Height);
        Assert.Equal(SliceFlags.OutsideTexture, outline.Flags);
    }

    [Fact]
    public void ASliceEntirelyOutsideTheCanvasDrawsNothing() =>
        Assert.Empty(Overlay([S(1, "a", 300, 300, 10, 10)]).Outlines(View(), 1.0));

    [Fact]
    public void AHiddenOverlayProjectsNothing()
    {
        var overlay = Overlay([S(1, "a", 0, 0, 10, 10)]);
        overlay.Visible = () => false;

        Assert.Empty(overlay.Outlines(View(), 1.0));
    }

    [Fact]
    public void OutlinesCarryTheirSelectionAndTheirFlags()
    {
        var overlay = Overlay(
            [S(1, "a", 0, 0, 10, 10), S(2, "b", 20, 0, 10, 10), S(3, "dup", 40, 0, 10, 10), S(4, "dup", 60, 0, 10, 10)],
            null,
            2
        );

        var outlines = overlay.Outlines(View(), 1.0);

        Assert.Equal([false, true, false, false], outlines.Select(o => o.Selected));
        Assert.Equal(
            [SliceFlags.None, SliceFlags.None, SliceFlags.DuplicateName, SliceFlags.DuplicateName],
            outlines.Select(o => o.Flags)
        );
    }

    [Theory]
    [InlineData(24, true)]
    [InlineData(23, false)]
    public void TheNameShowsFromFortyEightScreenPixelsUp(int width, bool shown)
    {
        var overlay = Overlay([S(1, "hat.tex", 10, 10, width, 10)]);

        Assert.Equal(shown, Assert.Single(overlay.Outlines(View(2.0), 1.0)).ShowLabel);
    }

    [Fact]
    public void TheLabelStartsJustInsideTheTopLeftCorner()
    {
        var overlay = Overlay([S(1, "hat.tex", 10, 10, 40, 20)]);

        var outline = Assert.Single(overlay.Outlines(View(2.0), 1.0));

        Assert.Equal(21f, outline.LabelX);
        Assert.Equal(21f, outline.LabelY);
    }

    [Fact]
    public void TheOutlinesWearTheBorderAccentAndWarningTokens()
    {
        var palette = SliceOverlay.Palette(ThemeManager.Current);
        var overlay = Overlay(
            [S(1, "a", 0, 0, 10, 10), S(2, "b", 20, 0, 10, 10), S(3, "dup", 40, 0, 10, 10), S(4, "dup", 60, 0, 10, 10)],
            null,
            2
        );

        var ctx = Paint(overlay, View());

        Assert.Equal(palette.Border, ctx.Outlines.Single(o => o.X == 0.5f).Color);
        Assert.Equal(palette.Accent, ctx.Outlines.Single(o => o.X == 20.5f).Color);
        Assert.Equal(palette.Warning, ctx.Outlines.Single(o => o.X == 40.5f).Color);
        Assert.Equal(palette.Warning, ctx.Outlines.Single(o => o.X == 60.5f).Color);
        Assert.All(ctx.Outlines, o => Assert.Equal(1f, o.Thickness));
    }

    [Fact]
    public void ASelectedFlaggedSliceKeepsBothSignals()
    {
        var palette = SliceOverlay.Palette(ThemeManager.Current);
        var overlay = Overlay([S(3, "dup", 40, 0, 10, 10), S(4, "dup", 60, 0, 10, 10)], null, 3);

        var ctx = Paint(overlay, View());

        var warning = Assert.Single(ctx.Outlines, o => o.X == 40.5f);
        Assert.Equal(palette.Warning, warning.Color);
        var accent = Assert.Single(ctx.Outlines, o => o.X == 41.5f);
        Assert.Equal(palette.Accent, accent.Color);
        Assert.Equal((1.5f, 7f, 7f), (accent.Y, accent.W, accent.H));
    }

    [Fact]
    public void SelectedOutlinesArePaintedAfterTheRest()
    {
        var overlay = Overlay([S(1, "a", 0, 0, 10, 10), S(2, "b", 20, 0, 10, 10)], null, 1);

        var ctx = Paint(overlay, View());

        Assert.Equal([20.5f, 0.5f], ctx.Outlines.Select(o => o.X));
    }

    [Fact]
    public void ALabelIsTheNameOnASurfaceChipInsideTheCorner()
    {
        var tokens = ThemeManager.Current;
        var overlay = Overlay([S(1, "hat.tex", 10, 10, 40, 20)]);

        var ctx = Paint(overlay, View(2.0));

        var outline = Assert.Single(overlay.Outlines(View(2.0), 1.0));
        var chip = Assert.Single(ctx.RoundedFills);
        Assert.Equal(tokens.SurfaceRaised, chip.Color);
        Assert.Equal((outline.LabelX, outline.LabelY), (chip.X, chip.Y));
        var text = Assert.Single(ctx.Texts);
        Assert.Equal("hat.tex", text.Value);
        Assert.Equal(tokens.Foreground, text.Color);
        Assert.True(text.X >= chip.X && text.Y >= chip.Y);
    }

    [Fact]
    public void ANarrowSliceHasNoLabel()
    {
        var ctx = Paint(Overlay([S(1, "hat.tex", 10, 10, 10, 10)]), View());

        Assert.Empty(ctx.Texts);
        Assert.Empty(ctx.RoundedFills);
    }

    [Fact]
    public void ChecksFlagSlicesOutsideTheCanvasAndSlicesThatShareAName()
    {
        ImmutableArray<Slice> slices =
        [
            S(1, "a", 0, 0, 10, 10),
            S(2, "a", 20, 0, 10, 10),
            S(3, "c", 95, 0, 10, 10),
            S(4, "d", 90, 90, 10, 10),
            S(5, "e", -1, 0, 5, 5),
            S(6, "A", 40, 0, 5, 5),
            S(7, "a", 95, 95, 10, 10),
        ];

        var flags = SliceChecks.Flags(slices, new SizeI(100, 100));

        Assert.Equal(SliceFlags.DuplicateName, flags[new SliceId(1)]);
        Assert.Equal(SliceFlags.DuplicateName, flags[new SliceId(2)]);
        Assert.Equal(SliceFlags.OutsideTexture, flags[new SliceId(3)]);
        Assert.Equal(SliceFlags.OutsideTexture, flags[new SliceId(5)]);
        Assert.Equal(SliceFlags.OutsideTexture | SliceFlags.DuplicateName, flags[new SliceId(7)]);
        Assert.False(flags.ContainsKey(new SliceId(4)));
        Assert.False(flags.ContainsKey(new SliceId(6)));
    }

    [Fact]
    public void EachFlagHasItsTooltipText()
    {
        Assert.Null(SliceChecks.Describe(SliceFlags.None));
        Assert.Equal("Outside the texture", SliceChecks.Describe(SliceFlags.OutsideTexture));
        Assert.Equal("Another region has this name", SliceChecks.Describe(SliceFlags.DuplicateName));
        Assert.Equal(
            "Outside the texture\nAnother region has this name",
            SliceChecks.Describe(SliceFlags.OutsideTexture | SliceFlags.DuplicateName)
        );
    }

    [Fact]
    [Trait("Category", "Timing")]
    public void ProjectingAndPaintingAThousandAndTwentyFourOutlinesFitsOneFrame()
    {
        var slices = Enumerable
            .Range(0, 1024)
            .Select(i => S((uint)i + 1, $"r{i}.tex", (i % 32) * 64, (i / 32) * 64, 60, 60))
            .ToImmutableArray();
        var overlay = Overlay(slices, new SizeI(2048, 2048), 5);
        var view = View(0.5);
        SliceOverlay.Paint(new RecordingDrawingContext(), overlay.Outlines(view, 1.0), ThemeManager.Current, 1.0);

        var ctx = new RecordingDrawingContext();
        var watch = Stopwatch.StartNew();
        SliceOverlay.Paint(ctx, overlay.Outlines(view, 1.0), ThemeManager.Current, 1.0);
        watch.Stop();

        Assert.Equal(1024, ctx.Outlines.Count);
        Assert.True(watch.ElapsedMilliseconds < 50, $"took {watch.ElapsedMilliseconds} ms");
    }
}

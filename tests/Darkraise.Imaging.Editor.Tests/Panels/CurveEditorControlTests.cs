using System.Collections.Immutable;
using Darkraise.Imaging.Adjustments;
using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

public sealed class CurveEditorControlTests
{
    private const int VkEscape = 0x1B;

    [Fact]
    public void ClickingEmptyPlotAddsAPoint()
    {
        var state = new CurvesEditorState();
        var control = new CurveEditorControl
        {
            Model = state,
            Width = 200,
            Height = 200,
        };
        int started = 0,
            edited = 0;
        control.EditStarted += () => started++;
        control.Edited += () => edited++;

        control.MouseDownForTest(MouseButton.Left, 100, 100);

        Assert.Equal(3, state.Composite.Points.Count);
        var expected = control.ToPlot(100, 100);
        var added = state.Composite.Points[1]; // sorted by X: (0,0), the new point, (1,1)
        Assert.Equal(expected.X, added.Position.X, precision: 6);
        Assert.Equal(expected.Y, added.Position.Y, precision: 6);
        Assert.Equal(1, started);
        Assert.Equal(1, edited);
    }

    [Fact]
    public void DraggingAPointMovesIt()
    {
        var state = new CurvesEditorState();
        var control = new CurveEditorControl
        {
            Model = state,
            Width = 200,
            Height = 200,
        };

        control.MouseDownForTest(MouseButton.Left, 100, 100);
        var draggedId = state.Composite.Points[1].Id;
        int edited = 0;
        control.Edited += () => edited++;

        control.MouseMoveForTest(100, 40);

        var moved = state.Composite.Points.Single(p => p.Id == draggedId);
        var expected = control.ToPlot(100, 40);
        Assert.Equal(expected.X, moved.Position.X, precision: 6);
        Assert.Equal(expected.Y, moved.Position.Y, precision: 6);
        Assert.Equal(1, edited);
    }

    [Fact]
    public void RightClickingAPointRemovesIt()
    {
        var state = new CurvesEditorState();
        var control = new CurveEditorControl
        {
            Model = state,
            Width = 200,
            Height = 200,
        };
        control.MouseDownForTest(MouseButton.Left, 100, 100);
        control.MouseUpForTest(MouseButton.Left, 100, 100);
        Assert.Equal(3, state.Composite.Points.Count);
        int edited = 0,
            finished = 0;
        control.Edited += () => edited++;
        control.EditFinished += () => finished++;

        control.MouseDownForTest(MouseButton.Right, 100, 100);

        Assert.Equal(2, state.Composite.Points.Count);
        Assert.Equal(1, edited);
        Assert.Equal(1, finished);
    }

    /// <summary>
    /// CurveModel.MovePoint (Panels/CurveModel.cs:61-76) clamps every ORDINARY out-of-range drag and
    /// returns true; it returns false only when the id is unknown or the point's neighbours leave no
    /// room between them (lo &gt; hi). Two neighbours 0.00015 apart — under CurveModel's own
    /// MinSeparation*2 margin — manufactures the genuine rejection, loaded directly via LoadFrom since
    /// CurveModel.AddPoint's own collision check would refuse to create points this close together.
    /// </summary>
    [Fact]
    public void ARejectedMoveKeepsTheDragAliveAndLeavesThePointWhereItWas()
    {
        var state = new CurvesEditorState();
        var left = new PointD(0.4, 0.4);
        var target = new PointD(0.40008, 0.5);
        var right = new PointD(0.40015, 0.6);
        state.Composite.LoadFrom(new CurveDefinition([new PointD(0, 0), left, target, right, new PointD(1, 1)]));
        var targetId = state.Composite.Points[2].Id;
        var control = new CurveEditorControl
        {
            Model = state,
            Width = 200,
            Height = 200,
        };
        int edited = 0,
            finished = 0;
        control.Edited += () => edited++;
        control.EditFinished += () => finished++;

        control.BeginDragForTest(targetId);
        control.MouseMoveForTest(190, 10); // a wildly different plot location

        var unchanged = state.Composite.Points.Single(p => p.Id == targetId);
        Assert.Equal(target.X, unchanged.Position.X, precision: 6);
        Assert.Equal(target.Y, unchanged.Position.Y, precision: 6);
        Assert.Equal(0, edited); // the rejected move raised nothing

        // The drag is still alive: an ordinary mouse-up now ends it normally rather than the rejected
        // move having silently ended (or corrupted) it.
        control.MouseUpForTest(MouseButton.Left, 190, 10);
        Assert.Equal(1, finished);
    }

    [Fact]
    public void AddingBeyondSixteenPointsIsRefusedWithoutThrowing()
    {
        // Cluster all 16 points into the left half of the plot, leaving the right half genuinely
        // empty so a click there can only ever be "add a point", never "grab an existing one".
        var points = ImmutableArray.CreateRange(Enumerable.Range(0, CurveModel.MaxPoints).Select(i => new PointD(i / 30.0, 0.5)));
        var state = new CurvesEditorState();
        state.Composite.LoadFrom(new CurveDefinition(points));
        Assert.Equal(CurveModel.MaxPoints, state.Composite.Points.Count);
        var control = new CurveEditorControl
        {
            Model = state,
            Width = 200,
            Height = 200,
        };
        int started = 0;
        control.EditStarted += () => started++;

        var exception = Record.Exception(() => control.MouseDownForTest(MouseButton.Left, 179, 100));

        Assert.Null(exception);
        Assert.Equal(CurveModel.MaxPoints, state.Composite.Points.Count);
        Assert.Equal(0, started);
    }

    [Fact]
    public void SwitchingChannelShowsThatChannelsPoints()
    {
        var state = new CurvesEditorState { ActiveChannel = CurveChannel.Red };
        var control = new CurveEditorControl
        {
            Model = state,
            Width = 200,
            Height = 200,
        };

        control.MouseDownForTest(MouseButton.Left, 100, 100);
        control.MouseUpForTest(MouseButton.Left, 100, 100);

        Assert.Equal(3, state.Red.Points.Count);
        Assert.Equal(2, state.Composite.Points.Count);
        Assert.Equal(2, state.Green.Points.Count);
        Assert.Equal(2, state.Blue.Points.Count);
    }

    [Fact]
    public void EscapeDuringADragRaisesEditCancelledAndNotEditFinished()
    {
        var state = new CurvesEditorState();
        var control = new CurveEditorControl
        {
            Model = state,
            Width = 200,
            Height = 200,
        };
        int cancelled = 0,
            finished = 0;
        control.EditCancelled += () => cancelled++;
        control.EditFinished += () => finished++;

        control.MouseDownForTest(MouseButton.Left, 100, 100); // adds and grabs a new point
        control.MouseMoveForTest(100, 40);

        Assert.True(control.KeyDownForTest(VkEscape));

        Assert.Equal(1, cancelled);
        Assert.Equal(0, finished);
        // The point this gesture added is rolled back entirely, not left at its dragged position.
        Assert.Equal(2, state.Composite.Points.Count);
    }

    [Fact]
    public void PlotCoordinatesMapZeroOneToTheControlRectAndBackWithinARoundingStep()
    {
        var control = new CurveEditorControl { Width = 240, Height = 180 };
        var tolerance = (X: 1.0 / (control.Width - 1), Y: 1.0 / (control.Height - 1));
        PointD[] samples = [new(0, 0), new(1, 1), new(1, 0), new(0, 1), new(0.5, 0.5), new(0.25, 0.75), new(0.9, 0.1)];

        foreach (var plot in samples)
        {
            var (x, y) = control.ToPixel(plot);
            var roundTripped = control.ToPlot(x, y);

            Assert.True(
                Math.Abs(plot.X - roundTripped.X) <= tolerance.X + 1e-9,
                $"X round-trip for {plot} landed on {roundTripped}"
            );
            Assert.True(
                Math.Abs(plot.Y - roundTripped.Y) <= tolerance.Y + 1e-9,
                $"Y round-trip for {plot} landed on {roundTripped}"
            );
        }
    }

    [Fact]
    public void WithoutAxisBars_TheMappingIsTheControlInsetByThePointReach()
    {
        var control = new CurveEditorControl { Width = 200, Height = 200 };
        int reach = CurveEditorControl.PointReach;
        int last = 200 - reach - 1;

        Assert.Equal((reach, last), control.ToPixel(new PointD(0, 0)));
        Assert.Equal((last, reach), control.ToPixel(new PointD(1, 1)));
    }

    [Fact]
    public void FillWidth_MeasuresASquareAsWideAsOffered()
    {
        var control = new CurveEditorControl { FillWidth = true };

        Assert.Equal(new Size(250, 250), control.Measure(new Size(250, int.MaxValue)));
    }

    [Fact]
    public void WithoutFillWidth_TheAuthoredSizeIsMeasured()
    {
        var control = new CurveEditorControl { Width = 200, Height = 200 };

        Assert.Equal(new Size(200, 200), control.Measure(new Size(250, int.MaxValue)));
    }

    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(0)]
    public void FillWidth_WithNoUsableWidth_MeasuresTheAuthoredSize(int offered)
    {
        var control = new CurveEditorControl
        {
            FillWidth = true,
            Width = 180,
            Height = 160,
        };

        Assert.Equal(new Size(180, 160), control.Measure(new Size(offered, 300)));
    }

    [Fact]
    public void PressingAPoint_SelectsIt()
    {
        var state = new CurvesEditorState();
        var control = new CurveEditorControl
        {
            Model = state,
            Width = 200,
            Height = 200,
        };
        int changed = 0;
        control.SelectionChanged += () => changed++;
        var (x, y) = control.ToPixel(new PointD(1, 1));

        control.MouseDownForTest(MouseButton.Left, x, y);

        Assert.Equal(state.Composite.Points[^1].Id, control.SelectedPoint);
        Assert.Equal(1, changed);
    }

    [Fact]
    public void AddingAPoint_SelectsTheNewOne()
    {
        var state = new CurvesEditorState();
        var control = new CurveEditorControl
        {
            Model = state,
            Width = 200,
            Height = 200,
        };

        control.MouseDownForTest(MouseButton.Left, 100, 100);

        Assert.Equal(state.Composite.Points[1].Id, control.SelectedPoint);
    }

    [Fact]
    public void RemovingTheSelectedPoint_ClearsTheSelection()
    {
        var state = new CurvesEditorState();
        var control = new CurveEditorControl
        {
            Model = state,
            Width = 200,
            Height = 200,
        };
        control.MouseDownForTest(MouseButton.Left, 100, 100);
        control.MouseUpForTest(MouseButton.Left, 100, 100);
        int changed = 0;
        control.SelectionChanged += () => changed++;

        control.MouseDownForTest(MouseButton.Right, 100, 100);

        Assert.Null(control.SelectedPoint);
        Assert.Equal(1, changed);
    }

    [Fact]
    public void EscapingAnAddedPoint_ClearsTheSelection()
    {
        var state = new CurvesEditorState();
        var control = new CurveEditorControl
        {
            Model = state,
            Width = 200,
            Height = 200,
        };
        control.MouseDownForTest(MouseButton.Left, 100, 100);

        control.KeyDownForTest(VkEscape);

        Assert.Null(control.SelectedPoint);
    }

    [Fact]
    public void ANewModel_ClearsTheSelection()
    {
        var control = new CurveEditorControl
        {
            Model = new CurvesEditorState(),
            Width = 200,
            Height = 200,
        };
        control.MouseDownForTest(MouseButton.Left, 100, 100);
        int changed = 0;
        control.SelectionChanged += () => changed++;

        control.Model = new CurvesEditorState();

        Assert.Null(control.SelectedPoint);
        Assert.Equal(1, changed);
    }
}

[Collection("ThemeManager")]
public sealed class CurveEditorControlAxisBarTests
{
    public CurveEditorControlAxisBarTests() => ThemeInitializer.Initialize();

    private static int Band =>
        Math.Max(CurveEditorControl.PointReach, EditorMetrics.CurveAxisBar + ThemeManager.Current.SpacingXs);

    [Fact]
    public void WithAxisBars_ThePlotSitsRightOfAndAboveTheBars()
    {
        var control = new CurveEditorControl
        {
            Width = 200,
            Height = 200,
            AxisBars = true,
        };

        int reach = CurveEditorControl.PointReach;
        int right = 200 - reach - 1;
        int bottom = 200 - Band - 1;

        Assert.Equal((Band, bottom), control.ToPixel(new PointD(0, 0)));
        Assert.Equal((right, reach), control.ToPixel(new PointD(1, 1)));
        var middle = control.ToPlot((Band + right) / 2, (reach + bottom) / 2);
        Assert.Equal(0.5, middle.X, precision: 2);
        Assert.Equal(0.5, middle.Y, precision: 2);
    }

    [Theory]
    [InlineData(false, 0.0)]
    [InlineData(false, 1.0)]
    [InlineData(true, 0.0)]
    [InlineData(true, 1.0)]
    public void AnEndPointHeldAndSelected_PaintsWhollyInsideTheControl(bool axisBars, double end)
    {
        var control = new CurveEditorControl
        {
            Model = new CurvesEditorState(),
            Width = 200,
            Height = 200,
            AxisBars = axisBars,
        };
        var (x, y) = control.ToPixel(new PointD(end, end));
        control.MouseDownForTest(MouseButton.Left, x, y);
        var ctx = new RecordingDrawingContext();

        control.PaintForTest(ctx, new Rectangle(0, 0, 200, 200));

        Assert.NotEmpty(ctx.Ellipses);
        foreach (var e in ctx.Ellipses)
        {
            float half = e.Thickness / 2;
            Assert.True(
                e.X - half >= 0 && e.Y - half >= 0 && e.X + e.W + half <= 200 && e.Y + e.H + half <= 200,
                $"the ellipse at ({e.X}, {e.Y}) size {e.W} reaches outside the 200 x 200 control"
            );
        }
    }

    [Fact]
    public void TheSelectedPoint_WearsAForegroundRingOutsideItsDot()
    {
        var control = new CurveEditorControl
        {
            Model = new CurvesEditorState(),
            Width = 200,
            Height = 200,
        };
        var (x, y) = control.ToPixel(new PointD(1, 1));
        control.MouseDownForTest(MouseButton.Left, x, y);
        control.MouseUpForTest(MouseButton.Left, x, y);
        var ctx = new RecordingDrawingContext();

        control.PaintForTest(ctx, new Rectangle(0, 0, 200, 200));

        // The resting dot's radius is 4 and the ring stands 2 further out: a 12 px circle round the point.
        Assert.Equal(
            new RecordingDrawingContext.Ellipse(x - 6, y - 6, 12, 12, ThemeManager.Current.Foreground, 1.5f, Filled: false),
            Assert.Single(ctx.Ellipses, e => e.Thickness == 1.5f)
        );
    }

    [Theory]
    [InlineData(CurveChannel.Composite)]
    [InlineData(CurveChannel.Red)]
    [InlineData(CurveChannel.Green)]
    [InlineData(CurveChannel.Blue)]
    public void TheCurveLine_IsDrawnInTheActiveChannelsColour(CurveChannel channel)
    {
        var control = new CurveEditorControl
        {
            Model = new CurvesEditorState { ActiveChannel = channel },
            Width = 200,
            Height = 200,
        };
        var ctx = new RecordingDrawingContext();

        control.PaintForTest(ctx, new Rectangle(0, 0, 200, 200));

        var line = Assert.Single(ctx.Paths, p => !p.Filled && p.Thickness == 2f);
        Assert.Equal(CurveChannelColors.Ink(channel, ThemeManager.Current), line.Color);
    }

    [Fact]
    public void TheCompositeCurveLine_StaysReadableOnALightPlot()
    {
        ThemeManager.SetTheme(AppTheme.Light);
        try
        {
            var control = new CurveEditorControl
            {
                Model = new CurvesEditorState(),
                Width = 200,
                Height = 200,
            };
            var ctx = new RecordingDrawingContext();

            control.PaintForTest(ctx, new Rectangle(0, 0, 200, 200));

            var line = Assert.Single(ctx.Paths, p => !p.Filled && p.Thickness == 2f);
            Assert.NotEqual(new Darkraise.Win32UI.Graphics.Color(0xFF, 0xFF, 0xFF), line.Color);
            Assert.Equal(ThemeManager.Current.Foreground, line.Color);
        }
        finally
        {
            ThemeManager.SetTheme(AppTheme.Dark);
        }
    }

    [Fact]
    public void AxisBars_PaintAlongTheLeftAndTheBottom()
    {
        var control = new CurveEditorControl
        {
            Model = new CurvesEditorState(),
            Width = 200,
            Height = 200,
            AxisBars = true,
        };
        var ctx = new RecordingDrawingContext();

        control.PaintForTest(ctx, new Rectangle(0, 0, 200, 200));

        Assert.Contains(ctx.Fills, f => f.X == 0 && f.W == EditorMetrics.CurveAxisBar);
        Assert.Contains(ctx.Fills, f => f.Y >= 200 - EditorMetrics.CurveAxisBar && f.X >= Band);
    }

    [Fact]
    public void AxisBars_RunBetweenBlackAndTheActiveChannelsColour()
    {
        var control = new CurveEditorControl
        {
            Model = new CurvesEditorState { ActiveChannel = CurveChannel.Red },
            Width = 200,
            Height = 200,
            AxisBars = true,
        };
        var ctx = new RecordingDrawingContext();

        control.PaintForTest(ctx, new Rectangle(0, 0, 200, 200));

        // The recorder takes IDrawingContext's gradient fallback: 32 stripes, the first and last rounded and
        // sampled 1/64 in from each stop.
        var nearRed = new Darkraise.Win32UI.Graphics.Color(251, 47, 47);
        var nearBlack = new Darkraise.Win32UI.Graphics.Color(3, 0, 0);
        var output = ctx.RoundedFills.Where(f => f.X == 0 && f.W == EditorMetrics.CurveAxisBar).OrderBy(f => f.Y);
        var input = ctx.RoundedFills.Where(f => f.X == Band && f.Y >= 200 - EditorMetrics.CurveAxisBar).OrderBy(f => f.Y);
        Assert.Equal([nearRed, nearBlack], output.Select(f => f.Color).ToList());
        Assert.Equal([nearBlack, nearRed], input.Select(f => f.Color).ToList());
    }

    [Fact]
    public void AnUnderlay_IsPaintedInTheMutedForeground_BeforeThePointCurve()
    {
        var control = new CurveEditorControl
        {
            Model = new CurvesEditorState(),
            Width = 200,
            Height = 200,
            Underlay = x => x * x,
        };
        var ctx = new RecordingDrawingContext();

        control.PaintForTest(ctx, new Rectangle(0, 0, 200, 200));

        int underlay = ctx.Paths.FindIndex(p => !p.Filled && p.Thickness == 1.5f);
        int curve = ctx.Paths.FindIndex(p => !p.Filled && p.Thickness == 2f);
        Assert.True(underlay >= 0, "no underlay was painted");
        Assert.Equal(ThemeManager.Current.ForegroundMuted, ctx.Paths[underlay].Color);
        Assert.True(underlay < curve, "the underlay was painted over the point curve");
    }

    [Fact]
    public void WithNoUnderlay_NoneIsPainted()
    {
        var control = new CurveEditorControl
        {
            Model = new CurvesEditorState(),
            Width = 200,
            Height = 200,
        };
        var ctx = new RecordingDrawingContext();

        control.PaintForTest(ctx, new Rectangle(0, 0, 200, 200));

        Assert.DoesNotContain(ctx.Paths, p => !p.Filled && p.Thickness == 1.5f);
    }
}

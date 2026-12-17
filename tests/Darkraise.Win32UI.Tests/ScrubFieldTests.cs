using System.Globalization;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public class ScrubFieldTests
{
    private const int PressX = 20;
    private const int PressY = 5;

    private static readonly Rectangle Area = new(0, 0, 200, 22);

    public ScrubFieldTests() => ThemeManager.Initialize();

    private static ScrubField NewField(double value = 50, double max = 100) =>
        new()
        {
            Label = "Size",
            Min = 0,
            Max = max,
            Value = value,
        };

    private static List<string> Log(ScrubField field)
    {
        var log = new List<string>();
        field.ScrubStarted += (_, _) => log.Add("started");
        field.ValueChanged += v => log.Add("value " + v.ToString(CultureInfo.InvariantCulture));
        field.ScrubCompleted += (_, e) => log.Add("completed " + e.Committed);
        return log;
    }

    private static void Press(ScrubField field) => field.OnMouseDown(MouseButton.Left, PressX, PressY);

    private static void Release(ScrubField field, int x) => field.OnMouseUp(MouseButton.Left, x, PressY);

    private static RecordingDrawingContext Paint(ScrubField field)
    {
        var ctx = new RecordingDrawingContext();
        field.PaintContentForTest(ctx, Area);
        return ctx;
    }

    // ── Display state ──

    [Fact]
    public void InDisplayState_TheTextBoxIsHiddenFromThePointer_AndTheStepperIsOff()
    {
        var field = NewField();

        Assert.False(field.IsEditing);
        Assert.False(field.InputBox.Visible);
        Assert.False(field.InputBox.IsHitTestVisible);
        Assert.False(field.ShowStepper);
        Assert.True(field.Focusable);
        Assert.Equal(CursorType.SizeWE, field.Cursor);
    }

    [Theory]
    [InlineData(ScrubFieldSize.Sm, 22)]
    [InlineData(ScrubFieldSize.Md, 26)]
    public void SizeSetsTheHeight(ScrubFieldSize size, int height)
    {
        var field = new ScrubField { Size = size };

        Assert.Equal(height, field.Measure(new Size(400, 400)).Height);
    }

    [Fact]
    public void TheDefaultSizeIsMd() => Assert.Equal(ScrubFieldSize.Md, new ScrubField().Size);

    [Fact]
    public void Escape_EndsTheEdit_AndGoesNoFurther() => Assert.True(new ScrubField().CancelConsumesEscape);

    // ── Scrub ──

    [Fact]
    public void AMoveInsideTheDragThreshold_IsNotAScrub()
    {
        var field = NewField();
        var log = Log(field);

        Press(field);
        field.ScrubMoveForTest(PressX + SystemDragThreshold.X, PressY, shift: false, alt: false);

        Assert.Empty(log);
        Assert.Equal(50, field.Value);
    }

    [Fact]
    public void AMovePastTheThreshold_StartsTheScrub_AndStepsOncePerScrubPixelsPerStep()
    {
        var field = NewField();
        var log = Log(field);

        Press(field);
        field.ScrubMoveForTest(PressX + SystemDragThreshold.X + 1, PressY, shift: false, alt: false);
        Assert.Equal("started", log[0]);

        field.ScrubMoveForTest(PressX + 40, PressY, shift: false, alt: false);
        Assert.Equal(60, field.Value); // 40 px at the default 4 px per step

        field.ScrubMoveForTest(PressX + 41, PressY, shift: false, alt: false);
        Assert.Equal(60, field.Value); // a partial step does nothing

        field.ScrubMoveForTest(PressX + 32, PressY, shift: false, alt: false);
        Assert.Equal(58, field.Value);
    }

    [Fact]
    public void ShiftScrubsTenStepsAtATime_AndAltATenthOfOne()
    {
        var coarse = NewField(max: 1000);
        Press(coarse);
        coarse.ScrubMoveForTest(PressX + 40, PressY, shift: true, alt: false);
        Assert.Equal(150, coarse.Value);

        var fine = NewField();
        Press(fine);
        fine.ScrubMoveForTest(PressX + 40, PressY, shift: false, alt: true);
        Assert.Equal(51, fine.Value, 10);
    }

    [Fact]
    public void ReleasingAScrub_CompletesItCommitted_AfterStartedAndTheSteps()
    {
        var field = NewField();
        var log = Log(field);

        Press(field);
        field.ScrubMoveForTest(PressX + 40, PressY, shift: false, alt: false);
        Release(field, PressX + 40);

        Assert.Equal(["started", "value 60", "completed True"], log);
        Assert.False(field.IsEditing);
    }

    [Fact]
    public void EscapeDuringAScrub_RestoresTheStartValue_AndCompletesUncommitted()
    {
        var field = NewField();
        var log = Log(field);

        Press(field);
        field.ScrubMoveForTest(PressX + 40, PressY, shift: false, alt: false);
        Assert.True(field.KeyDownForTest(VirtualKeys.Escape, shift: false));

        Assert.Equal(["started", "value 60", "value 50", "completed False"], log);

        Release(field, PressX + 40);
        Assert.Equal(4, log.Count);
        Assert.False(field.IsEditing);
    }

    [Fact]
    public void LosingTheCaptureMidScrub_CancelsIt()
    {
        var field = NewField();
        var log = Log(field);

        Press(field);
        field.ScrubMoveForTest(PressX + 40, PressY, shift: false, alt: false);
        field.OnMouseCaptureLost();

        Assert.Equal(50, field.Value);
        Assert.Equal("completed False", log[^1]);
    }

    [Fact]
    public void AVerticalDragPastTheThreshold_NeitherScrubsNorEdits()
    {
        var field = NewField();
        var log = Log(field);

        Press(field);
        field.ScrubMoveForTest(PressX, PressY + SystemDragThreshold.Y + 1, shift: false, alt: false);
        Release(field, PressX);

        Assert.Empty(log);
        Assert.False(field.IsEditing);
    }

    [Fact]
    public void ADisabledFieldIgnoresPresses()
    {
        var field = NewField();
        field.Enabled = false;
        var log = Log(field);

        Press(field);
        field.ScrubMoveForTest(PressX + 40, PressY, shift: false, alt: false);
        Release(field, PressX + 40);

        Assert.Empty(log);
        Assert.False(field.IsEditing);
    }

    // ── Editing ──

    [Fact]
    public void APressAndReleaseWithoutADrag_EntersEditing_WithTheValueSelected()
    {
        var field = NewField();
        var log = Log(field);

        Press(field);
        field.ScrubMoveForTest(PressX + SystemDragThreshold.X, PressY, shift: false, alt: false);
        Release(field, PressX + SystemDragThreshold.X);

        Assert.True(field.IsEditing);
        Assert.True(field.InputBox.Visible);
        Assert.True(field.InputBox.IsHitTestVisible);
        Assert.Equal((0, 2), field.InputBox.PendingSelectionForTest!.Value);
        Assert.Empty(log);
    }

    [Theory]
    [InlineData(VirtualKeys.Return)]
    [InlineData(VirtualKeys.F2)]
    public void EnterOrF2InDisplayState_EntersEditing(int key)
    {
        var field = NewField();

        Assert.True(field.KeyDownForTest(key, shift: false));

        Assert.True(field.IsEditing);
    }

    [Fact]
    public void EnterInTheTextBox_CommitsTheTypedValue_AndReturnsToDisplay()
    {
        var field = NewField();
        field.KeyDownForTest(VirtualKeys.F2, shift: false);
        field.InputBox.OnGotFocus();
        field.InputBox.Text = "75";

        field.InputBox.RaiseSubmittedForTest();

        Assert.Equal(75, field.Value);
        Assert.False(field.IsEditing);
        Assert.False(field.InputBox.Visible);
        Assert.False(field.InputBox.IsHitTestVisible);
    }

    [Fact]
    public void EscapeInTheTextBox_RevertsTheTypedValue_AndReturnsToDisplay()
    {
        var field = NewField();
        field.KeyDownForTest(VirtualKeys.F2, shift: false);
        field.InputBox.OnGotFocus();
        field.InputBox.Text = "75";

        field.InputBox.HandleEscapeKey();

        Assert.Equal(50, field.Value);
        Assert.False(field.IsEditing);
    }

    [Fact]
    public void LosingFocusWhileEditing_Commits()
    {
        var field = NewField();
        field.KeyDownForTest(VirtualKeys.F2, shift: false);
        field.InputBox.OnGotFocus();
        field.InputBox.Text = "80";

        field.InputBox.OnLostFocus();

        Assert.Equal(80, field.Value);
        Assert.False(field.IsEditing);
    }

    // ── Keyboard and wheel in display state ──

    [Fact]
    public void ArrowsStepByStep1_AndShiftByTen()
    {
        var field = NewField();

        field.KeyDownForTest(VirtualKeys.Right, shift: false);
        Assert.Equal(51, field.Value);

        field.KeyDownForTest(VirtualKeys.Down, shift: true);
        Assert.Equal(41, field.Value);
    }

    [Fact]
    public void TheWheelStepsOnlyWhileTheFieldHasFocus()
    {
        var field = NewField();
        IScrollable scrollable = field;

        Assert.False(scrollable.HandleScroll(120, horizontal: false));
        Assert.Equal(50, field.Value);

        field.IsFocused = true;
        Assert.True(scrollable.HandleScroll(120, horizontal: false));
        Assert.Equal(51, field.Value);
    }

    [Fact]
    public void AHorizontalScrollIsIgnored_InDisplayStateAndWhileEditing()
    {
        var field = NewField();
        IScrollable scrollable = field;
        field.IsFocused = true;

        Assert.False(scrollable.HandleScroll(120, horizontal: true));
        Assert.Equal(50, field.Value);

        field.KeyDownForTest(VirtualKeys.F2, shift: false);
        field.InputBox.OnGotFocus();

        Assert.False(scrollable.HandleScroll(120, horizontal: true));
        Assert.Equal(50, field.Value);
    }

    [Fact]
    public void DisablingTheFieldMidEdit_CancelsTheEdit_AndGivesUpFocus()
    {
        var window = new Window { Width = 400, Height = 300 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var field = NewField();
        window.Add(field);
        var log = Log(field);
        field.KeyDownForTest(VirtualKeys.F2, shift: false);
        Assert.Same(field.InputBox, router.FocusedControl); // precondition: the edit took focus
        field.InputBox.Text = "75";

        field.Enabled = false;

        Assert.False(field.IsEditing);
        Assert.False(field.InputBox.Visible);
        Assert.False(field.InputBox.IsHitTestVisible);
        Assert.False(field.InputBox.Enabled);
        Assert.Null(router.FocusedControl);
        Assert.Equal(50, field.Value);
        Assert.Equal("50", field.Text);
        Assert.Empty(log);
    }

    // ── Paint ──

    [Fact]
    public void TheFillRunsFromMinToTheValue_WithAOnePixelEdgeAtTheValue()
    {
        var accent = ThemeManager.Current.Primary.Base;

        var ctx = Paint(NewField());

        var fill = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRectSides");
        Assert.Equal(accent.WithAlpha(36), fill.Color);
        Assert.Equal(0f, fill.X);
        Assert.Equal(100f, fill.W);
        var edge = Assert.Single(ctx.Rects, r => r.Op == "FillRectangle" && r.Color == accent);
        Assert.Equal(100f, edge.X);
        Assert.Equal(1f, edge.W);
        Assert.Equal(22f, edge.H);
    }

    [Fact]
    public void WithAFillOrigin_TheFillRunsFromTheOriginToTheValue()
    {
        var field = new ScrubField
        {
            Min = -100,
            Max = 100,
            Value = -50,
            FillOrigin = 0,
        };

        var ctx = Paint(field);

        var fill = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRectSides");
        Assert.Equal(50f, fill.X);
        Assert.Equal(50f, fill.W);
        var edge = Assert.Single(ctx.Rects, r => r.Op == "FillRectangle");
        Assert.Equal(50f, edge.X);
    }

    [Fact]
    public void WithoutBounds_OrWithEqualBounds_NothingIsFilled()
    {
        var open = Paint(new ScrubField { Value = 5 });
        var flat = Paint(
            new ScrubField
            {
                Min = 10,
                Max = 10,
                Value = 10,
            }
        );

        Assert.DoesNotContain(open.Rects, r => r.Op is "FillRoundedRectSides" or "FillRectangle");
        Assert.DoesNotContain(flat.Rects, r => r.Op is "FillRoundedRectSides" or "FillRectangle");
        Assert.Contains(open.Texts, t => t.Text == "5");
    }

    [Fact]
    public void DisplayPaintsTheLabelMuted_AndTheValueRightAlignedWithItsUnit()
    {
        var tokens = ThemeManager.Current;
        var field = new ScrubField
        {
            Label = "Size",
            Unit = "px",
            Min = 0,
            Max = 100,
            Value = 48,
        };

        var ctx = Paint(field);

        var label = Assert.Single(ctx.Texts, t => t.Text == "Size");
        Assert.Equal(tokens.ForegroundMuted, label.Color);
        var value = Assert.Single(ctx.Texts, t => t.Text == "48 px");
        Assert.Equal(tokens.Foreground, value.Color);
        Assert.Equal(2, value.HAlign);
    }

    [Fact]
    public void ABlankField_PaintsItsLabelButNoValueUnitOrFill()
    {
        var field = new ScrubField
        {
            Label = "Input",
            Unit = "px",
            Min = 0,
            Max = 100,
            Value = 48,
            IsBlank = true,
        };

        var ctx = Paint(field);

        Assert.Contains(ctx.Texts, t => t.Text == "Input");
        Assert.DoesNotContain(ctx.Texts, t => t.Text.Contains("48") || t.Text.Contains("px"));
        Assert.DoesNotContain(ctx.Rects, r => r.Op is "FillRoundedRectSides" or "FillRectangle");
    }

    [Fact]
    public void ALongLabelIsTrimmedToTheRoomTheValueLeaves()
    {
        var tokens = ThemeManager.Current;
        var field = new ScrubField
        {
            Label = "A rather long label",
            Min = 0,
            Max = 100,
            Value = 48,
        };
        var ctx = new RecordingDrawingContext();

        field.PaintContentForTest(ctx, new Rectangle(0, 0, 120, 22));

        var label = Assert.Single(ctx.Texts, t => t.Text == "A rather long label");
        var value = Assert.Single(ctx.Texts, t => t.Text == "48");
        var (valueWidth, _) = ctx.MeasureText("48", tokens.FontFamily, tokens.FontSizeSmall, 0);
        Assert.True(label.Trim);
        Assert.True(label.W + valueWidth + tokens.SpacingSm <= value.W + 0.01f);
    }

    [Theory]
    [InlineData("px", "48 px")]
    [InlineData("%", "48%")]
    [InlineData("°", "48°")]
    [InlineData("", "48")]
    public void TheUnitFollowsTheValue(string unit, string expected) => Assert.Equal(expected, ScrubField.Compose("48", unit));

    [Fact]
    public void WhileEditing_TheFieldPaintsNothingOfItsOwn()
    {
        var field = NewField();
        field.KeyDownForTest(VirtualKeys.F2, shift: false);

        var ctx = Paint(field);

        Assert.Empty(ctx.Texts);
        Assert.DoesNotContain(ctx.Rects, r => r.Op is "FillRoundedRectSides" or "FillRectangle");
    }

    // ── States ──

    [Fact]
    public void HoverScrubAndKeyboardFocus_EachChangeTheChrome()
    {
        var tokens = ThemeManager.Current;
        var field = NewField();
        Assert.Equal<Color?>(tokens.Border, field.CurrentBoxStyle.BorderColor);

        field.IsHovered = true;
        Assert.Equal<Color?>(tokens.BorderHover, field.CurrentBoxStyle.BorderColor);

        Press(field);
        field.ScrubMoveForTest(PressX + 40, PressY, shift: false, alt: false);
        Assert.Equal<Color?>(tokens.BorderFocus, field.CurrentBoxStyle.BorderColor);
        var scrubbing = Paint(field);
        Assert.Equal(
            tokens.Primary.Base.WithAlpha(56),
            Assert.Single(scrubbing.Rects, r => r.Op == "FillRoundedRectSides").Color
        );

        Assert.Null(field.CurrentBoxStyle.FocusRing);
        field.IsFocusVisible = true;
        Assert.NotNull(field.CurrentBoxStyle.FocusRing);
    }

    // ── Plain ──

    private static ScrubField NewPlainField() =>
        new()
        {
            Label = "Size",
            Value = 50,
            IsPlain = true,
        };

    [Fact]
    public void AnIdlePlainField_HasNoBackground_AndATransparentBorderOfTheSameWidth()
    {
        var style = NewPlainField().CurrentBoxStyle;

        Assert.Null(style.Background);
        Assert.Equal<Color?>(Color.Transparent, style.BorderColor);
        Assert.Equal(1f, style.BorderWidth);
    }

    [Fact]
    public void APlainFieldUnderThePointer_ShowsOnlyTheHoverBorder()
    {
        var field = NewPlainField();

        field.IsHovered = true;

        Assert.Null(field.CurrentBoxStyle.Background);
        Assert.Equal<Color?>(ThemeManager.Current.BorderHover, field.CurrentBoxStyle.BorderColor);
        Assert.Equal(1f, field.CurrentBoxStyle.BorderWidth);
    }

    [Fact]
    public void AScrubbingPlainField_ShowsTheFullBox()
    {
        var tokens = ThemeManager.Current;
        var field = NewPlainField();

        Press(field);
        field.ScrubMoveForTest(PressX + 40, PressY, shift: false, alt: false);

        Assert.Equal<Color?>(tokens.SurfaceSunken, field.CurrentBoxStyle.Background);
        Assert.Equal<Color?>(tokens.BorderFocus, field.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void AnEditingPlainField_ShowsTheFullBox()
    {
        var tokens = ThemeManager.Current;
        var field = NewPlainField();

        field.KeyDownForTest(VirtualKeys.F2, shift: false);

        Assert.Equal<Color?>(tokens.SurfaceSunken, field.CurrentBoxStyle.Background);
        Assert.Equal<Color?>(tokens.BorderFocus, field.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void APlainFieldWithAnError_ShowsTheFullBox()
    {
        var tokens = ThemeManager.Current;
        var field = NewPlainField();

        field.HasError = true;

        Assert.Equal<Color?>(tokens.SurfaceSunken, field.CurrentBoxStyle.Background);
        Assert.Equal<Color?>(tokens.Destructive.Base, field.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void AFieldThatIsNotPlain_KeepsItsBoxAtRest()
    {
        var tokens = ThemeManager.Current;
        var field = new ScrubField { Value = 50 };

        Assert.Equal<Color?>(tokens.SurfaceSunken, field.CurrentBoxStyle.Background);
        Assert.Equal<Color?>(tokens.Border, field.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void SettingIsPlainOnALiveField_ChangesItsBoxWithNoOtherTrigger()
    {
        var field = new ScrubField { Value = 50 };
        Assert.NotNull(field.CurrentBoxStyle.Background);

        field.IsPlain = true;
        Assert.Null(field.CurrentBoxStyle.Background);

        field.IsPlain = false;
        Assert.NotNull(field.CurrentBoxStyle.Background);
    }

    [Fact]
    public void AFocusVisiblePlainField_ShowsTheRing_AndStaysBoxless()
    {
        var field = NewPlainField();

        field.IsFocusVisible = true;

        Assert.NotNull(field.CurrentBoxStyle.FocusRing);
        Assert.Null(field.CurrentBoxStyle.Background);
        Assert.Equal<Color?>(Color.Transparent, field.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void ADisabledPlainField_ShowsNoRing_StaysBoxless_AndIgnoresAScrub()
    {
        var field = NewPlainField();
        field.IsFocusVisible = true;

        field.Enabled = false;
        Press(field);
        field.ScrubMoveForTest(PressX + 40, PressY, shift: false, alt: false);

        Assert.Null(field.CurrentBoxStyle.FocusRing);
        Assert.Null(field.CurrentBoxStyle.Background);
        Assert.Equal<Color?>(Color.Transparent, field.CurrentBoxStyle.BorderColor);
        Assert.Equal(50, field.Value);
    }
}

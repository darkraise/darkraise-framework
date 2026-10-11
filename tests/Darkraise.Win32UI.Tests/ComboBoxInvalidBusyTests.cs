namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// S-18 (Task 8.3 Wave 1c): selection.md ComboBox Invalid + Busy rows. Invalid = Destructive 1px
/// border + destructive keyboard halo (message in the wrapping Field); Busy = chevron swaps to a
/// 16px spinner, an open list shows 3 static skeleton rows at row height, trigger keeps focus,
/// input ignored.
/// </summary>
[Collection("ThemeManager")]
public class ComboBoxInvalidBusyTests
{
    private const int VkDown = 0x28;
    private const int VkReturn = 0x0D;

    public ComboBoxInvalidBusyTests() => ThemeManager.Initialize();

    private static ComboBox Make()
    {
        var cb = new ComboBox();
        cb.Items.AddRange(["Alpha", "Beta", "Gamma"]);
        return cb;
    }

    private static RecordingDrawingContext Paint(Control c, int w = 200, int h = 32)
    {
        var ctx = new RecordingDrawingContext();
        c.OnPaintContent(ctx, new Rectangle(0, 0, w, h));
        return ctx;
    }

    // The SpinnerArc strokes at BusySpinner.StrokeWidth (2.5f) — the chevron's icon stroke does not.
    private static int SpinnerStrokes(RecordingDrawingContext ctx) =>
        ctx.Rects.Count(r => r.Op == "StrokePath" && r.Thickness == 2.5f);

    [Fact]
    public void HasError_TurnsBorderDestructive_AndOutranksFocus()
    {
        var t = ThemeManager.Current;
        var cb = Make();
        cb.HasError = true;

        Assert.Equal(t.Destructive.Base, cb.CurrentBoxStyle.BorderColor);

        cb.IsFocused = true;
        cb.OnGotFocus();
        Assert.Equal(t.Destructive.Base, cb.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void HasError_KeyboardHalo_RingsDestructive()
    {
        var t = ThemeManager.Current;
        var cb = Make();
        cb.HasError = true;
        cb.IsFocusVisible = true;

        var ring = cb.CurrentBoxStyle.FocusRing;
        Assert.NotNull(ring);
        Assert.Equal(t.Destructive.Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha)), ring!.Value.Color);
    }

    [Fact]
    public void IsBusy_SwapsChevronForSpinner_KeepsValueText()
    {
        var cb = Make();
        cb.SelectedIndex = 0;

        Assert.Equal(0, SpinnerStrokes(Paint(cb)));

        cb.IsBusy = true;
        var ctx = Paint(cb);
        Assert.Equal(2, SpinnerStrokes(ctx)); // track + arc replace the chevron …
        Assert.Contains(ctx.Texts, tx => tx.Text == "Alpha"); // … the trigger keeps its value
    }

    [Fact]
    public void IsBusy_ClickDoesNotOpen()
    {
        var cb = Make();
        cb.IsBusy = true;

        cb.OnClick();

        Assert.False(cb.IsOpen);
    }

    [Fact]
    public void IsBusy_KeyboardDoesNotOpenOrCycle()
    {
        var cb = Make();
        cb.SelectedIndex = 0;
        cb.IsBusy = true;

        cb.OnKeyDown(VkReturn);
        Assert.False(cb.IsOpen);

        cb.OnKeyDown(VkDown);
        Assert.Equal(0, cb.SelectedIndex); // input ignored — no closed-state value cycling
    }

    [Fact]
    public void IsBusy_OpenList_PaintsThreeStaticSkeletonRows_NoItemText()
    {
        var t = ThemeManager.Current;
        var cb = Make();
        var list = cb.CreateDropdownListForTest();
        cb.IsBusy = true;

        var ctx = Paint(list, 200, t.ControlHeight * 3);

        Assert.Equal(3, ctx.Rects.Count(r => r.Op == "FillRoundedRect" && ColorEq(r.Color, t.Surface3)));
        Assert.Empty(ctx.Texts);
    }

    [Fact]
    public void IsBusy_ListClickCommitsNothing()
    {
        var cb = Make();
        var list = cb.CreateDropdownListForTest();
        list.HighlightedIndex = 1;
        cb.IsBusy = true;

        list.CommitHighlight();

        Assert.Equal(-1, cb.SelectedIndex);
    }

    [Fact]
    public void IsBusy_EmptyList_MeasuresThreeSkeletonRows()
    {
        var t = ThemeManager.Current;
        var cb = new ComboBox(); // no items yet — the busy dropdown must still size for the skeletons
        var list = cb.CreateDropdownListForTest();
        cb.IsBusy = true;

        Assert.Equal(t.ControlHeight * 3, list.MeasureOverride(new Size(400, 400)).Height);
    }

    [Fact]
    public void IsReadOnly_ClickDoesNotOpen()
    {
        var cb = Make();
        cb.IsReadOnly = true;

        cb.OnClick();

        Assert.False(cb.IsOpen);
    }

    [Fact]
    public void IsReadOnly_KeyboardDoesNotOpenOrCycle()
    {
        var cb = Make();
        cb.SelectedIndex = 0;
        cb.IsReadOnly = true;

        cb.OnKeyDown(VkReturn);
        Assert.False(cb.IsOpen);

        cb.OnKeyDown(VkDown);
        Assert.Equal(0, cb.SelectedIndex); // input ignored — no closed-state value cycling
    }

    [Fact]
    public void IsReadOnly_DimsThroughReadOnlyOpacity_NotDisabledOpacity()
    {
        var t = ThemeManager.Current;
        var cb = Make();
        cb.SelectedIndex = 0;
        cb.IsReadOnly = true;
        cb.IsVisualNode = true;

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(cb, ctx, 200, 32);

        // D8: the SAME opacity layer as disabled, but at the lighter ReadOnlyOpacity constant — calmer
        // than the full-opacity enabled ink (border + chevron both paint through this one push), yet
        // distinctly stronger than DisabledOpacity's fade.
        Assert.Contains(ctx.OpacityPushes, o => MathF.Abs(o - ThemeTokens.ReadOnlyOpacity) < 0.001f);
        Assert.DoesNotContain(ctx.OpacityPushes, o => MathF.Abs(o - ThemeTokens.DisabledOpacity) < 0.001f);
    }

    [Fact]
    public void IsReadOnly_StaysFocusable()
    {
        var cb = Make();
        cb.IsReadOnly = true;

        Assert.True(cb.Focusable);
        Assert.True(cb.Enabled); // unlike disabled — hit-testing and tab order are unaffected
        Assert.True(cb.IsHitTestVisible);
    }

    private static bool ColorEq(Color a, Color b) => a.R == b.R && a.G == b.G && a.B == b.B && a.A == b.A;
}

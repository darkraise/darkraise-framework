namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// S-18 (Task 8.3 Wave 1c): selection.md MultiSelect — trigger states "as ComboBox" (Invalid =
/// Destructive border + destructive halo, message in the wrapping Field) and Busy = chevron to
/// 16px spinner + static skeleton rows if open, input ignored, focus kept.
/// </summary>
[Collection("ThemeManager")]
public class MultiSelectInvalidBusyTests
{
    private const int VkReturn = 0x0D;

    public MultiSelectInvalidBusyTests() => ThemeManager.Initialize();

    private static bool ColorEq(Color a, Color b) => a.R == b.R && a.G == b.G && a.B == b.B && a.A == b.A;

    private static MultiSelect Make()
    {
        var ms = new MultiSelect();
        ms.Items.AddRange(["Alpha", "Beta", "Gamma"]);
        return ms;
    }

    private static RecordingDrawingContext Paint(Control c, int w = 200, int h = 32)
    {
        var ctx = new RecordingDrawingContext();
        c.OnPaintContent(ctx, new Rectangle(0, 0, w, h));
        return ctx;
    }

    private static int SpinnerStrokes(RecordingDrawingContext ctx) =>
        ctx.Rects.Count(r => r.Op == "StrokePath" && r.Thickness == 2.5f);

    [Fact]
    public void HasError_TurnsBorderDestructive_AndHaloDestructive()
    {
        var t = ThemeManager.Current;
        var ms = Make();
        ms.HasError = true;

        Assert.Equal(t.Destructive.Base, ms.CurrentBoxStyle.BorderColor);

        ms.IsFocusVisible = true;
        var ring = ms.CurrentBoxStyle.FocusRing;
        Assert.NotNull(ring);
        Assert.Equal(t.Destructive.Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha)), ring!.Value.Color);
    }

    [Fact]
    public void IsBusy_SwapsChevronForSpinner()
    {
        var ms = Make();

        Assert.Equal(0, SpinnerStrokes(Paint(ms)));

        ms.IsBusy = true;
        Assert.Equal(2, SpinnerStrokes(Paint(ms))); // SpinnerArc track + arc replace the chevron
    }

    [Fact]
    public void IsBusy_ClickAndKeyboardDoNotOpen()
    {
        var ms = Make();
        ms.IsBusy = true;

        ms.OnClick();
        Assert.False(ms.IsOpen);

        ms.OnKeyDown(VkReturn);
        Assert.False(ms.IsOpen);
    }

    [Fact]
    public void IsBusy_OpenList_PaintsThreeStaticSkeletonRows_NoRowChrome()
    {
        var t = ThemeManager.Current;
        var ms = Make();
        var list = ms.CreateDropdownListForTest();
        ms.IsBusy = true;

        var ctx = Paint(list, 200, t.ControlHeight * 3);

        Assert.Equal(3, ctx.Rects.Count(r => r.Op == "FillRoundedRect" && ColorEq(r.Color, t.Surface3)));
        Assert.Empty(ctx.Texts); // no option labels …
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder"); // … and no checkbox indicators
    }

    [Fact]
    public void IsBusy_ListToggleCommitsNothing()
    {
        var ms = Make();
        var list = ms.CreateDropdownListForTest();
        list.MoveHighlight(1);
        ms.IsBusy = true;

        list.ToggleHighlighted();

        Assert.Empty(ms.SelectedIndices);
    }

    [Fact]
    public void IsBusy_EmptyList_MeasuresThreeSkeletonRows()
    {
        var t = ThemeManager.Current;
        var ms = new MultiSelect(); // items not loaded yet
        var list = ms.CreateDropdownListForTest();
        ms.IsBusy = true;

        Assert.Equal(t.ControlHeight * 3, list.MeasureOverride(new Size(400, 400)).Height);
    }
}

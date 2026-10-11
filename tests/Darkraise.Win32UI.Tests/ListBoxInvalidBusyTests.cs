namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// S-18 (Task 8.3 Wave 1c): selection.md ListBox Invalid + Busy rows. Invalid = container border
/// <c>Destructive</c> (+ destructive halo; the message belongs to the wrapping Field); Busy = rows
/// replaced by static skeleton rows, container keeps its size and frame, focus preserved, input
/// ignored.
/// </summary>
[Collection("ThemeManager")]
public class ListBoxInvalidBusyTests
{
    private const int VkDown = 0x28;

    public ListBoxInvalidBusyTests() => ThemeManager.Initialize();

    private static bool ColorEq(Color a, Color b) => a.R == b.R && a.G == b.G && a.B == b.B && a.A == b.A;

    private static ListBox Make()
    {
        var lb = new ListBox { Width = 200, Height = 96 };
        lb.Items.AddRange(["Alpha", "Beta", "Gamma"]);
        return lb;
    }

    [Fact]
    public void HasError_TurnsFrameBorderDestructive_AndHaloDestructive()
    {
        var t = ThemeManager.Current;
        var lb = Make();
        lb.HasError = true;

        Assert.Equal(t.Destructive.Base, lb.CurrentBoxStyle.BorderColor);

        lb.IsFocusVisible = true;
        Assert.Equal(t.Destructive.Base, lb.CurrentBoxStyle.BorderColor); // error outranks the focus border
        var ring = lb.CurrentBoxStyle.FocusRing;
        Assert.NotNull(ring);
        Assert.Equal(t.Destructive.Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha)), ring!.Value.Color);
    }

    [Fact]
    public void IsBusy_ReplacesRowsWithStaticSkeletons()
    {
        var t = ThemeManager.Current;
        var lb = Make();
        lb.IsBusy = true;

        var ctx = new RecordingDrawingContext();
        lb.PaintContentForTest(ctx, new Rectangle(0, 0, 200, 96));

        Assert.Empty(ctx.Texts); // item labels are gone …
        var bars = ctx.Rects.Where(r => r.Op == "FillRoundedRect" && ColorEq(r.Color, t.Surface3)).ToList();
        Assert.NotEmpty(bars); // … replaced by Surface3 skeleton bars
    }

    [Fact]
    public void IsBusy_KeepsTheFrame_AndRestoresRowsWhenCleared()
    {
        var t = ThemeManager.Current;
        var lb = Make();
        lb.IsBusy = true;

        Assert.Equal(t.Border, lb.CurrentBoxStyle.BorderColor); // container keeps its border/size

        lb.IsBusy = false;
        var ctx = new RecordingDrawingContext();
        lb.PaintContentForTest(ctx, new Rectangle(0, 0, 200, 96));
        Assert.Contains(ctx.Texts, tx => tx.Text == "Alpha");
    }

    [Fact]
    public void IsBusy_IgnoresKeyboardSelection_AndScroll()
    {
        var lb = Make();
        lb.SelectedIndex = 0;
        lb.IsBusy = true;

        lb.OnKeyDown(VkDown);
        Assert.Equal(0, lb.SelectedIndex); // input ignored, focus preserved

        Assert.False(((IScrollable)lb).HandleScroll(-120, horizontal: false)); // nothing to scroll
    }
}

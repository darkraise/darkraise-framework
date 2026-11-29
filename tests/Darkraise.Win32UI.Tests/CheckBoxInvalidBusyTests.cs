namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// S-18 (Task 8.3 Wave 1c): selection.md CheckBox Invalid + Busy rows. Invalid = indicator stroke
/// <c>Destructive</c> + destructive keyboard halo (the message belongs to the wrapping Field);
/// Busy = the indicator swaps to a 16px spinner in the same footprint, label unchanged, input
/// ignored, focus kept. T-5.1 adds the ReadOnly row: the value stays visible and un-toggleable
/// (click and Space both do nothing), focus is kept, and the indicator's hover/press ladder freezes
/// at rest — mirroring <see cref="ComboBox.IsReadOnly"/>'s shape (T-4.12).
/// </summary>
[Collection("ThemeManager")]
public class CheckBoxInvalidBusyTests
{
    public CheckBoxInvalidBusyTests() => ThemeManager.Initialize();

    private static bool ColorEq(Color a, Color b) => a.R == b.R && a.G == b.G && a.B == b.B && a.A == b.A;

    private static RecordingDrawingContext Paint(CheckBox cb)
    {
        var ctx = new RecordingDrawingContext();
        cb.OnPaintContent(ctx, new Rectangle(0, 0, 120, 24));
        return ctx;
    }

    [Fact]
    public void HasError_TurnsIndicatorStrokeDestructive()
    {
        var t = ThemeManager.Current;
        var cb = new CheckBox { HasError = true };

        var rect = Paint(cb).Rects.Find(r => r.Op == "FillRoundedRectWithBorder");
        Assert.True(ColorEq(rect.BorderColor, t.Destructive.Base));
    }

    [Fact]
    public void HasError_OutranksHoverStroke()
    {
        // The invalid stroke must persist under the pointer — hover feedback stays in the fill.
        var t = ThemeManager.Current;
        var cb = new CheckBox { HasError = true };
        cb.IsHovered = true;

        var rect = Paint(cb).Rects.Find(r => r.Op == "FillRoundedRectWithBorder");
        Assert.True(ColorEq(rect.BorderColor, t.Destructive.Base));
    }

    // The ring rings the indicator only (selection.md Focus-visible row), so it is painted around the box rather than
    // carried by the control's BoxStyle, which would ring the label too.
    [Fact]
    public void HasError_KeyboardHalo_RingsTheIndicatorDestructive()
    {
        var t = ThemeManager.Current;
        var cb = new CheckBox { Text = "Accept", HasError = true };
        cb.IsFocusVisible = true;
        var host = new Panel();
        host.Add(cb);
        host.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(host);
        host.ArrangeOverride(new Rectangle(0, 0, 200, 60));
        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(host, ctx, 200, 60);

        Assert.Null(cb.CurrentBoxStyle.FocusRing);
        var box = Assert.Single(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder");
        var inner = Assert.Single(ctx.Rects, r => r.Op == "DrawRoundedRect" && ColorEq(r.Color, t.Destructive.Base));
        Assert.Equal((box.X, box.Y, box.W, box.H), (inner.X, inner.Y, inner.W, inner.H));
        var haloColor = t.Destructive.Base.WithAlpha((byte)(255 * ThemeTokens.FocusHaloAlpha));
        var halo = Assert.Single(ctx.Rects, r => ColorEq(r.Color, haloColor));
        Assert.Equal((box.X - 2, box.Y - 2, box.W + 4, box.H + 4), (halo.X, halo.Y, halo.W, halo.H));
    }

    [Fact]
    public void IsBusy_SwapsIndicatorForSpinner_KeepsLabel()
    {
        var cb = new CheckBox { Text = "Enable reports", IsBusy = true };

        var ctx = Paint(cb);
        Assert.NotEmpty(ctx.PathPointCounts); // the SpinnerArc path geometry …
        Assert.DoesNotContain(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder"); // … replaces the box
        Assert.Contains(ctx.Texts, tx => tx.Text == "Enable reports"); // footprint and label unchanged
    }

    [Fact]
    public void IsBusy_IgnoresActivation_KeepsFocusAndEnabled()
    {
        var cb = new CheckBox { IsBusy = true };

        cb.OnClick(); // pointer path and the Space synthesis both land here

        Assert.False(cb.IsChecked);
        Assert.True(cb.Enabled); // busy is distinct from disabled — no 45% dim
        Assert.True(cb.Focusable); // focus kept
    }

    [Fact]
    public void IsBusy_CheckStateChange_SnapsWithoutAnimating()
    {
        // The mark is hidden behind the spinner — a programmatic state change while busy must not
        // latch an animation (idle = zero registrations invariant).
        var cb = new CheckBox { IsBusy = true };

        cb.IsChecked = true;

        Assert.Equal(1.0, cb.CheckProgressForTests);
    }

    [Fact]
    public void ClearingBusy_RestoresTheIndicatorBox()
    {
        var cb = new CheckBox { Text = "Enable", IsBusy = true };
        cb.IsBusy = false;

        var ctx = Paint(cb);
        Assert.Empty(ctx.PathPointCounts);
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRectWithBorder");
    }

    private const int VkSpace = 0x20;

    [Fact]
    public void IsReadOnly_Click_LeavesValueUntouched_KeepsFocusAndEnabled()
    {
        var cb = new CheckBox { IsChecked = true, IsReadOnly = true };

        cb.OnClick(); // pointer path and the Space synthesis both land here

        Assert.True(cb.IsChecked); // value stays fixed
        Assert.True(cb.Enabled); // read-only is distinct from disabled — no 45% dim
        Assert.True(cb.Focusable); // stays focusable, unlike RatingGroup.IsReadOnly
    }

    [Fact]
    public void IsReadOnly_Space_NeverArms_NeverToggles()
    {
        var cb = new CheckBox { IsReadOnly = true };

        bool handled = cb.OnKeyDown(VkSpace);
        Assert.False(handled); // ActivatesOnSpace withdrew — the base "unhandled" path
        Assert.False(cb.IsPressed); // never armed, so no PressIn fill either

        cb.OnKeyUp(VkSpace);
        Assert.False(cb.IsChecked); // no OnClick ever fired
    }

    [Fact]
    public void IsReadOnly_CursorDropsToArrow_RestoresOnClear()
    {
        var cb = new CheckBox();
        Assert.Equal(CursorType.Hand, cb.Cursor); // sanity: enabled default is Hand

        cb.IsReadOnly = true;
        Assert.Equal(CursorType.Arrow, cb.Cursor);

        cb.IsReadOnly = false;
        Assert.Equal(CursorType.Hand, cb.Cursor);
    }

    [Fact]
    public void IsReadOnly_FreezesIndicatorLadder_AtRestColors_UnderHoverAndPress()
    {
        var t = ThemeManager.Current;
        var cb = new CheckBox
        {
            IsReadOnly = true,
            IsHovered = true,
            IsPressed = true,
        };

        var rect = Paint(cb).Rects.Find(r => r.Op == "FillRoundedRectWithBorder");
        Assert.True(ColorEq(rect.Color, t.Surface1)); // rest fill, not the hover/press wash
        Assert.True(ColorEq(rect.BorderColor, t.Border)); // rest border, not BorderHover
    }

    [Fact]
    public void IsReadOnly_Checked_FreezesToPrimaryBase_UnderHoverAndPress()
    {
        var t = ThemeManager.Current;
        var cb = new CheckBox
        {
            IsChecked = true,
            IsReadOnly = true,
            IsHovered = true,
            IsPressed = true,
        };

        var rect = Paint(cb).Rects.Find(r => r.Op == "FillRoundedRect");
        Assert.True(ColorEq(rect.Color, t.Primary.Base)); // rest fill, not Primary.Hover/Pressed
    }
}

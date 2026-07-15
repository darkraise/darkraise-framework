namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// S-18 (Task 8.3 Wave 1c): selection.md CheckBox Invalid + Busy rows. Invalid = indicator stroke
/// <c>Destructive</c> + destructive keyboard halo (the message belongs to the wrapping Field);
/// Busy = the indicator swaps to a 16px spinner in the same footprint, label unchanged, input
/// ignored, focus kept.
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

    [Fact]
    public void HasError_KeyboardHalo_RingsDestructive()
    {
        var t = ThemeManager.Current;
        var cb = new CheckBox { HasError = true };
        cb.IsFocusVisible = true;

        var ring = cb.CurrentBoxStyle.FocusRing;
        Assert.NotNull(ring);
        Assert.Equal(t.Destructive.Base.WithAlpha((byte)(255 * t.FocusHaloAlpha)), ring!.Value.Color);
        Assert.Equal(t.Destructive.Base, ring.Value.InnerColor);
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
}

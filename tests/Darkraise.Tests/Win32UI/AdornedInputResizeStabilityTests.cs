using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

/// <summary>
/// <see cref="TextBox.MeasureOverride"/> reads <c>Width</c>, which <see cref="Control.ArrangeOverride"/>
/// already overwrote with the box's previous-pass arranged width once the field sits as
/// <see cref="AdornedInput"/>'s internal <c>DockLayout</c> Fill child. After the field's first
/// layout pass it therefore reports its stale, one-pass-behind arranged width — never the caller's
/// originally authored <c>Width</c>, and never the container's currently available width — and
/// <c>DockLayout.Measure</c>'s Fill branch folds that stale value straight into
/// <see cref="AdornedInput"/>'s own reported size. As a host resizes (e.g. toggling a Dock pane),
/// the suffix-adorned field's reported — and therefore arranged — width lags one resize step behind
/// the container, which is the flicker/resize reported against the demo's "Button suffix (Copy)"
/// TextBox page (<c>View.TextBox().Width(280).Suffix(...)</c>).
/// </summary>
[Collection("ThemeManager")]
public class AdornedInputResizeStabilityTests
{
    public AdornedInputResizeStabilityTests() => ThemeManager.Initialize();

    // Mirrors TextInputDemos.cs's "Button suffix (Copy)" section exactly: the explicit Width lands on
    // the inner TextBox (set before .Suffix() upgrades the builder to an AdornedInput), not on the
    // wrapper — View.TextBox().Placeholder(...).Width(280).Suffix(new Button { Text = "Copy", ... }).
    private static AdornedInput CreateCopyField()
    {
        var input = new AdornedInput(new TextBox { Width = 280 });
        input.IsVisualNode = true; // drive layout headlessly (no HWND)
        input.Suffix = new Button
        {
            Text = "Copy",
            Variant = ButtonVariant.Ghost,
            Height = 32,
        };
        return input;
    }

    private static Size MeasureAndArrange(AdornedInput input, int width)
    {
        var measured = input.Measure(new Size(width, 40));
        input.ArrangeOverride(new Rectangle(0, 0, width, measured.Height));
        return measured;
    }

    [Fact]
    public void MeasuringSameWidthTwiceInARow_AfterAPriorArrange_ReturnsTheSameMeasuredWidth()
    {
        var input = CreateCopyField();
        MeasureAndArrange(input, 280); // establishes an arranged geometry, like the field's first layout pass

        var first = MeasureAndArrange(input, 200);
        var second = MeasureAndArrange(input, 200); // e.g. an idle relayout at an unchanged content width

        // Measure is a pure function of its input: the SAME available width must always report the
        // SAME desired size. RED before the fix: first=216, second=136 — the visible flicker.
        Assert.Equal(first.Width, second.Width);
    }

    [Fact]
    public void ShrinkingThenGrowingBackToTheOriginalWidth_ReportsTheOriginalMeasuredWidthAgain()
    {
        var input = CreateCopyField();
        var initial = MeasureAndArrange(input, 280);

        for (int w = 270; w >= 120; w -= 10)
            MeasureAndArrange(input, w);
        for (int w = 130; w <= 270; w += 10)
            MeasureAndArrange(input, w);
        var final = MeasureAndArrange(input, 280);

        // Toggling a Dock pane back to its original width (shrink then grow) must reproduce the
        // original measured size — a monotonic round trip, not a value stuck one step behind.
        Assert.Equal(initial.Width, final.Width);
    }

    [Fact]
    public void RepeatedMeasureAtAConstantWidth_WithNoResize_StaysStable()
    {
        var input = CreateCopyField();

        var first = MeasureAndArrange(input, 280);
        for (int pass = 0; pass < 4; pass++)
            Assert.Equal(first.Width, MeasureAndArrange(input, 280).Width);
    }
}

namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// A control's DESIRED size must come from what the author set, never from what a parent last
/// arranged it to. <c>ArrangeOverride</c> writes <c>_width</c>/<c>_height</c> directly, so a
/// <c>MeasureOverride</c> that reads the raw <c>Width</c>/<c>Height</c> properties feeds the previous
/// arrangement back in as this pass's desired size — and the authored value is lost for good.
/// </summary>
[Collection("ThemeManager")]
public class AuthoredSizeMeasureTests
{
    public AuthoredSizeMeasureTests() => ThemeManager.Initialize();

    /// <summary>
    /// The reported case: a 32x32 Swap docked Right in the title bar. DockLayout stretches Left/Right
    /// children to the full cross axis, so the Swap is arranged 32x40 — and then re-measures as 32x40,
    /// permanently losing its authored square.
    /// </summary>
    [Fact]
    public void StretchedControlStillMeasuresItsAuthoredSize()
    {
        var swap = new Swap
        {
            IsVisualNode = true,
            Width = 32,
            Height = 32,
        };

        swap.ArrangeOverride(new Rectangle(0, 0, 32, 40));

        Assert.Equal(new Size(32, 32), swap.Measure(new Size(200, 200)));
    }

    [Fact]
    public void DockedRightControlKeepsItsAuthoredSizeAcrossPasses()
    {
        var host = new Panel { IsVisualNode = true };
        var dock = new DockLayout();
        var swap = new Swap
        {
            IsVisualNode = true,
            Width = 32,
            Height = 32,
        };
        dock.SetDockPosition(swap, DockPosition.Right);
        host.Layout = dock;
        host.Add(swap);

        host.ArrangeOverride(new Rectangle(0, 0, 200, 40));
        host.ArrangeOverride(new Rectangle(0, 0, 200, 40));

        // The arranged height still follows the dock (that is DockLayout's contract), but the
        // control's own desired size must remain what the author asked for.
        Assert.Equal(new Size(32, 32), swap.Measure(new Size(200, 200)));
    }

    /// <summary>
    /// The second reported case: a button whose caption changes after it has been laid out once must
    /// re-measure to fit. Buttons are not fixed-width.
    /// </summary>
    [Fact]
    public void ButtonRemeasuresAfterTextChanges()
    {
        var button = new Button { IsVisualNode = true, Text = "Save" };

        int narrow = button.Measure(new Size(400, 100)).Width;
        button.ArrangeOverride(new Rectangle(0, 0, narrow, 32));

        button.Text = "Save changes to this document";
        int wide = button.Measure(new Size(400, 100)).Width;

        Assert.True(wide > narrow, $"expected the button to grow with its text, but {wide} <= {narrow}");
    }

    [Fact]
    public void ButtonShrinksBackWhenTextShortens()
    {
        var button = new Button { IsVisualNode = true, Text = "Save changes to this document" };

        int wide = button.Measure(new Size(400, 100)).Width;
        button.ArrangeOverride(new Rectangle(0, 0, wide, 32));

        button.Text = "Save";
        int narrow = button.Measure(new Size(400, 100)).Width;

        Assert.True(narrow < wide, $"expected the button to shrink with its text, but {narrow} >= {wide}");
    }

    [Fact]
    public void ExplicitButtonWidthIsStillHonoured()
    {
        var button = new Button
        {
            IsVisualNode = true,
            Text = "Save",
            Width = 250,
            Height = 40,
        };

        Assert.Equal(new Size(250, 40), button.Measure(new Size(400, 100)));

        button.Text = "Save changes to this document";
        Assert.Equal(250, button.Measure(new Size(400, 100)).Width);
    }

    [Fact]
    public void AutoSizedControlStillReportsZeroDesiredSize()
    {
        var swap = new Swap { IsVisualNode = true };

        swap.ArrangeOverride(new Rectangle(0, 0, 80, 90));

        Assert.Equal(new Size(0, 0), swap.Measure(new Size(200, 200)));
    }
}

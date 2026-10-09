namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A splitter places its panels from its own model, so the base container pass must not arrange them
/// first. It used to: with no <see cref="ContainerControl.Layout"/> the base pass fills every child to
/// the splitter's whole extent, and the splitter's own pass then moved each one to its pane width — two
/// arranges per layout at two very different widths, both of them recursing the panel's entire subtree.
/// </summary>
[Collection("ThemeManager")]
public class ResizableSingleArrangeTests
{
    public ResizableSingleArrangeTests() => ThemeManager.Initialize();

    private sealed class ArrangeProbe : Panel
    {
        internal readonly List<int> ArrangedWidths = [];

        public override void ArrangeOverride(Rectangle bounds)
        {
            ArrangedWidths.Add(bounds.Width);
            base.ArrangeOverride(bounds);
        }
    }

    private static (ArrangeProbe Left, ArrangeProbe Right) Split(int extent)
    {
        var left = new ArrangeProbe();
        var right = new ArrangeProbe();
        var splitter = new Resizable { HandleSize = 0, Orientation = Orientation.Horizontal };
        splitter.AddPanel(left, size: 25f);
        splitter.AddPanel(right, size: 75f);
        left.ArrangedWidths.Clear();
        right.ArrangedWidths.Clear();
        splitter.IsVisualNode = true;
        splitter.ArrangeOverride(new Rectangle(0, 0, extent, 200));
        return (left, right);
    }

    [Fact]
    public void EachPanelIsArrangedOncePerLayout()
    {
        var (left, right) = Split(800);
        Assert.Single(left.ArrangedWidths);
        Assert.Single(right.ArrangedWidths);
    }

    [Fact]
    public void APanelNeverSeesTheSplittersFullExtent()
    {
        var (left, right) = Split(800);
        Assert.Equal(200, left.ArrangedWidths[0]);
        Assert.Equal(600, right.ArrangedWidths[0]);
    }

    [Fact]
    public void ACollapsedPanelIsStillArranged_AtZeroWidth()
    {
        var left = new ArrangeProbe();
        var splitter = new Resizable { HandleSize = 0, Orientation = Orientation.Horizontal };
        splitter.AddPanel(left, size: 25f);
        splitter.AddPanel(new Panel(), size: 75f);
        splitter.SetPanelCollapsed(0, true);
        left.ArrangedWidths.Clear();
        splitter.IsVisualNode = true;
        splitter.ArrangeOverride(new Rectangle(0, 0, 800, 200));
        Assert.Equal([0], left.ArrangedWidths);
    }
}

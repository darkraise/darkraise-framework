namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class PopoverAnchorRectTests
{
    public PopoverAnchorRectTests() => ThemeManager.Initialize();

    // Visual-node target with no HWND host: avoids the ClientToScreen P/Invoke so the
    // returned coordinates are fully assertable without a real window.
    private static Popover MakePopoverOverTarget()
    {
        var target = new Panel
        {
            Width = 300,
            Height = 200,
            IsVisualNode = true,
        };
        target.X = 40;
        target.Y = 25;
        return new Popover { Target = target };
    }

    [Fact]
    public void NoAnchorRect_UsesWholeTargetBounds()
    {
        var pop = MakePopoverOverTarget();
        var r = pop.GetTriggerScreenRectForTest();
        Assert.Equal(40, r.Left);
        Assert.Equal(25, r.Top);
        Assert.Equal(40 + 300, r.Right);
        Assert.Equal(25 + 200, r.Bottom);
    }

    [Fact]
    public void AnchorRect_OffsetsWithinTarget()
    {
        var pop = MakePopoverOverTarget();
        pop.AnchorRect = new Rectangle(10, 60, 120, 36);
        var r = pop.GetTriggerScreenRectForTest();
        Assert.Equal(40 + 10, r.Left);
        Assert.Equal(25 + 60, r.Top);
        Assert.Equal(40 + 10 + 120, r.Right);
        Assert.Equal(25 + 60 + 36, r.Bottom);
    }
}

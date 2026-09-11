namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// IsPointerWithin follows the pointer over a control and everything inside it. Hover itself tracks only
/// the deepest control, so a panel is left for its own children; chrome that belongs to the whole panel
/// must not go out when the pointer crosses from one child to another.
/// </summary>
[Collection("ThemeManager")]
public class PointerWithinTests
{
    public PointerWithinTests() => ThemeManager.Initialize();

    private sealed class Probe : Control { }

    // A 400x400 window: a 200x200 panel at the origin holding two 50x50 children, and a probe outside it.
    private static (InputRouter Router, Panel Panel, Probe First, Probe Second, Probe Outside) Arrange()
    {
        var window = new Window { Width = 400, Height = 400 };
        var panel = new Panel();
        var first = new Probe();
        var second = new Probe();
        var outside = new Probe();
        panel.Add(first);
        panel.Add(second);
        window.Add(panel);
        window.Add(outside);
        foreach (var control in new Control[] { panel, first, second, outside })
            control.IsVisualNode = true;
        panel.ArrangeOverride(new Rectangle(0, 0, 200, 200));
        first.ArrangeOverride(new Rectangle(10, 10, 50, 50));
        second.ArrangeOverride(new Rectangle(100, 10, 50, 50));
        outside.ArrangeOverride(new Rectangle(300, 300, 50, 50));
        return (new InputRouter(window), panel, first, second, outside);
    }

    [Fact]
    public void MovingOntoAChild_MarksTheChildAndItsAncestors()
    {
        var (router, panel, first, second, outside) = Arrange();

        router.HandleMouseMove(20, 20);

        Assert.True(first.IsPointerWithin);
        Assert.True(panel.IsPointerWithin);
        Assert.False(second.IsPointerWithin);
        Assert.False(outside.IsPointerWithin);
    }

    [Fact]
    public void MovingBetweenTwoChildren_KeepsThePanelWithinWithoutTellingIt()
    {
        var (router, panel, first, second, _) = Arrange();
        router.HandleMouseMove(20, 20);
        int changes = 0;
        panel.PointerWithinChanged += () => changes++;

        router.HandleMouseMove(110, 20);

        Assert.True(panel.IsPointerWithin);
        Assert.Equal(0, changes);
        Assert.False(first.IsPointerWithin);
        Assert.True(second.IsPointerWithin);
    }

    [Fact]
    public void MovingOutOfThePanel_ClearsItOnce()
    {
        var (router, panel, _, _, outside) = Arrange();
        router.HandleMouseMove(20, 20);
        int changes = 0;
        panel.PointerWithinChanged += () => changes++;

        router.HandleMouseMove(310, 310);

        Assert.False(panel.IsPointerWithin);
        Assert.Equal(1, changes);
        Assert.True(outside.IsPointerWithin);
    }

    [Fact]
    public void LeavingTheWindow_ClearsEveryMark()
    {
        var (router, panel, first, _, _) = Arrange();
        router.HandleMouseMove(20, 20);

        router.HandleMouseLeave();

        Assert.False(first.IsPointerWithin);
        Assert.False(panel.IsPointerWithin);
    }

    [Fact]
    public void ARemovedHoverTarget_DoesNotStrandItsOldAncestors()
    {
        var (router, panel, first, _, _) = Arrange();
        router.HandleMouseMove(20, 20);

        panel.Remove(first);
        router.HandleMouseMove(310, 310);

        Assert.False(panel.IsPointerWithin);
    }
}

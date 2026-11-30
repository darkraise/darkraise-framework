namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class FocusMovementTests
{
    const int F6 = 0x75;

    public FocusMovementTests() => ThemeManager.Initialize();

    static (Window Window, InputRouter Router) Hosted(Control content, int width, int height)
    {
        var window = new Window { IsVisualNode = true };
        window.Add(content);
        ContainerControl.PropagateVisualMode(window);
        content.ArrangeOverride(new Rectangle(0, 0, width, height));
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        return (window, router);
    }

    [Fact]
    public void KeyboardFocusRightOfTheView_ScrollsItIntoViewHorizontally()
    {
        var row = new Panel { Layout = new StackLayout(Orientation.Horizontal, 0) };
        var buttons = Enumerable
            .Range(0, 10)
            .Select(i => new Button
            {
                Text = $"B{i}",
                Width = 120,
                Height = 32,
            })
            .ToArray();
        foreach (var button in buttons)
            row.Add(button);
        var viewer = new ScrollViewer
        {
            Width = 300,
            Height = 60,
            Overflow = ScrollOverflow.Both,
        };
        viewer.Add(row);
        var (_, router) = Hosted(viewer, 300, 60);

        router.SetFocus(buttons[8], focusVisible: true);

        Assert.True(viewer.ScrollX > 0);
        Assert.InRange(8 * 120 - viewer.ScrollX, 0, viewer.Width - 120);
    }

    [Fact]
    public void AWindowShortcutAfterAClick_FocusesWithTheRing()
    {
        var first = new Button
        {
            Text = "First",
            Width = 100,
            Height = 32,
        };
        var second = new Button
        {
            Text = "Second",
            Width = 100,
            Height = 32,
        };
        var panel = new Panel { Layout = new StackLayout(Orientation.Horizontal, 0) };
        panel.Add(first);
        panel.Add(second);
        var (window, router) = Hosted(panel, 300, 60);
        window.PreviewKeyDown += chord =>
        {
            if (chord.KeyCode != F6)
                return false;
            window.SetFocus(second, focusVisible: router.LastInputWasKeyboard);
            return true;
        };
        router.HandleMouseDown(MouseButton.Left, 10, 10);

        Assert.True(window.OfferKeyDownToPreview(F6));

        Assert.Same(second, router.FocusedControl);
        Assert.True(second.IsFocusVisible);
    }

    [Fact]
    public void ASegmentTooltip_StartsItsDwellWhenAttachedUnderThePointer()
    {
        var seg = new SegmentedControl { Width = 200 };
        seg.AddItem("One", tooltip: "First segment");
        seg.AddItem("Two", tooltip: "Second segment");
        seg.IsVisualNode = true;
        seg.ArrangeOverride(new Rectangle(0, 0, 200, 36));

        seg.OnMouseMove(50, 18);

        Assert.Equal("First segment", seg.TooltipForTest?.Text);
        Assert.True(seg.TooltipForTest!.IsHoverPendingForTest || seg.TooltipForTest.IsOpen);
    }
}

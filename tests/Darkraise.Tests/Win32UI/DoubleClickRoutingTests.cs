namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class DoubleClickRoutingTests
{
    public DoubleClickRoutingTests() => ThemeManager.Initialize();

    private sealed class ClickProbe : Control
    {
        public int Downs;
        public int DoubleClicks;
        public MouseButton LastDownButton;
        public MouseButton LastDoubleClickButton;

        protected internal override void OnMouseDown(MouseButton b, int x, int y)
        {
            Downs++;
            LastDownButton = b;
        }

        protected internal override void OnMouseDoubleClick(MouseButton b, int x, int y)
        {
            DoubleClicks++;
            LastDoubleClickButton = b;
        }
    }

    private static (ClickProbe Probe, InputRouter Router) Arrange()
    {
        var window = new Window { Width = 400, Height = 300 };
        var probe = new ClickProbe { Width = 100, Height = 100 };
        window.Add(probe);
        probe.IsVisualNode = true;
        probe.ArrangeOverride(new Rectangle(0, 0, 100, 100));
        return (probe, new InputRouter(window));
    }

    [Fact]
    public void DoubleClick_FiresDownThenDoubleClick()
    {
        var (probe, router) = Arrange();

        router.HandleMouseDown(MouseButton.Left, 10, 10); // the plain down that precedes a dblclk
        router.HandleMouseDoubleClick(MouseButton.Left, 10, 10);

        Assert.Equal(1, probe.DoubleClicks);
        Assert.Equal(MouseButton.Left, probe.LastDoubleClickButton);
        Assert.True(probe.Downs >= 1);
    }

    [Fact]
    public void SingleClick_NeverFiresDoubleClick()
    {
        var (probe, router) = Arrange();

        router.HandleMouseDown(MouseButton.Left, 10, 10);
        router.HandleMouseUp(MouseButton.Left, 10, 10);

        Assert.Equal(0, probe.DoubleClicks);
    }

    [Fact]
    public void DoubleClick_OutsideAnyControl_IsNoOp()
    {
        var (probe, router) = Arrange();

        router.HandleMouseDoubleClick(MouseButton.Left, 350, 250); // outside the 100x100 probe

        Assert.Equal(0, probe.DoubleClicks);
    }

    [Fact]
    public void DoubleClick_RespectsCapture_RoutesToTheCapturedControlEvenOffIt()
    {
        var (probe, router) = Arrange();

        router.HandleMouseDown(MouseButton.Left, 10, 10);
        router.Capture(probe);

        // Off the 100x100 probe entirely — without capture this would hit-test to nothing.
        router.HandleMouseDoubleClick(MouseButton.Left, 350, 250);

        Assert.Equal(1, probe.DoubleClicks);
    }
}

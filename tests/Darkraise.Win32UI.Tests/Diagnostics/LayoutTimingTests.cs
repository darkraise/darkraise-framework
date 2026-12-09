using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Diagnostics;

namespace Darkraise.Win32UI.Tests.Diagnostics;

[Collection("ThemeManager")]
public class LayoutTimingTests
{
    private sealed class Probe : ContainerControl
    {
        public Action? OnLayout;

        public override void PerformLayout() => OnLayout?.Invoke();
    }

    private sealed class Plain : ContainerControl;

    private sealed class Subscription : IDisposable
    {
        private readonly Window _window;
        private readonly List<FrameTimings> _frames = [];
        private readonly Action<FrameTimings> _handler;

        public Subscription(Window window)
        {
            _window = window;
            _handler = _frames.Add;
            window.FrameTimed += _handler;
        }

        public FrameTimings NextFrame()
        {
            _window.TimeFrameForTest(false);
            return _frames[^1];
        }

        public void Dispose() => _window.FrameTimed -= _handler;
    }

    private sealed record Tree(Window Window, Probe Probe, Plain Plain, Plain Child);

    private static Tree NewTree(FakeClock clock)
    {
        var window = new Window();
        var probe = new Probe();
        var plain = new Plain();
        var child = new Plain();
        window.Add(probe);
        window.Add(plain);
        probe.Add(child);
        window.FrameTimer.Clock = clock.Read;
        return new Tree(window, probe, plain, child);
    }

    private static Window NewWindow(FakeClock clock, params Control[] children)
    {
        var window = new Window();
        foreach (var child in children)
            window.Add(child);
        window.FrameTimer.Clock = clock.Read;
        return window;
    }

    private static readonly string[] EntryPoints =
    [
        "LayoutHost",
        "BatchHostLayouts",
        "PerformLayout",
        "Add",
        "Remove",
        "ArrangeForHostTest",
    ];

    private static void Enter(string entryPoint, Tree tree)
    {
        switch (entryPoint)
        {
            case "LayoutHost":
                Control.LayoutHost(tree.Probe);
                break;
            case "BatchHostLayouts":
                Control.BatchHostLayouts(() =>
                {
                    Control.LayoutHost(tree.Probe);
                    Control.LayoutHost(tree.Probe);
                });
                break;
            case "PerformLayout":
                tree.Plain.PerformLayout();
                break;
            case "Add":
                tree.Probe.Add(new Plain());
                break;
            case "Remove":
                tree.Probe.Remove(tree.Child);
                break;
            case "ArrangeForHostTest":
                tree.Window.ArrangeForHostTest(960, 640);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(entryPoint), entryPoint, null);
        }
    }

    [Fact]
    public void NestedHostLayout_IsOneOutermostPass()
    {
        var clock = new FakeClock();
        var outer = new Probe();
        var inner = new Probe();
        var window = NewWindow(clock, outer);
        outer.Add(inner);
        inner.OnLayout = () => clock.Advance(20);
        outer.OnLayout = () =>
        {
            clock.Advance(5);
            Control.LayoutHost(inner);
            clock.Advance(5);
        };
        using var subscription = new Subscription(window);

        Control.LayoutHost(outer);

        var frame = subscription.NextFrame();
        Assert.Equal(1, frame.LayoutPasses);
        Assert.Equal(FakeClock.Elapsed(0, 30), frame.Layout);
    }

    [Fact]
    public void ThreePasses_ThenNone()
    {
        var clock = new FakeClock();
        var probe = new Probe { OnLayout = () => clock.Advance(10) };
        var window = NewWindow(clock, probe);
        using var subscription = new Subscription(window);

        Control.LayoutHost(probe);
        Control.LayoutHost(probe);
        Control.LayoutHost(probe);

        var frame = subscription.NextFrame();
        Assert.Equal(3, frame.LayoutPasses);
        Assert.Equal(3 * FakeClock.Elapsed(0, 10), frame.Layout);
        var next = subscription.NextFrame();
        Assert.Equal(0, next.LayoutPasses);
        Assert.Equal(TimeSpan.Zero, next.Layout);
    }

    [Theory]
    [InlineData("LayoutHost")]
    [InlineData("BatchHostLayouts")]
    [InlineData("PerformLayout")]
    [InlineData("Add")]
    [InlineData("Remove")]
    [InlineData("ArrangeForHostTest")]
    public void EachEntryPoint_IsCountedOnce(string entryPoint)
    {
        var clock = new FakeClock();
        var tree = NewTree(clock);
        if (entryPoint == "ArrangeForHostTest")
            tree = tree with { Window = NewWindow(clock, new Probe()) };
        using var subscription = new Subscription(tree.Window);

        Enter(entryPoint, tree);

        Assert.Equal(1, subscription.NextFrame().LayoutPasses);
    }

    [Fact]
    public void AThrowingPass_LeavesTheDepthAtZero()
    {
        var clock = new FakeClock();
        var probe = new Probe { OnLayout = () => throw new InvalidOperationException("layout failed") };
        var window = NewWindow(clock, probe);
        using var subscription = new Subscription(window);

        Assert.Throws<InvalidOperationException>(() => Control.LayoutHost(probe));
        probe.OnLayout = () => clock.Advance(10);
        Control.LayoutHost(probe);

        var frame = subscription.NextFrame();
        Assert.Equal(2, frame.LayoutPasses);
        Assert.Equal(FakeClock.Elapsed(0, 10), frame.Layout);
    }

    [Fact]
    public void WindowWithoutSubscriber_ReadsNoTimestamp()
    {
        var clock = new FakeClock { Step = 7 };
        var tree = NewTree(clock);
        var other = NewWindow(new FakeClock { Step = 7 }, new Probe());
        using var subscription = new Subscription(other);

        foreach (var entryPoint in EntryPoints)
            Enter(entryPoint, tree);

        Assert.Equal(0, clock.Reads);
        Assert.Equal(0, subscription.NextFrame().LayoutPasses);
    }

    [Fact]
    public void SubscriberAddedLater_SeesOnlyLaterPasses()
    {
        var clock = new FakeClock();
        var probe = new Probe { OnLayout = () => clock.Advance(10) };
        var window = NewWindow(clock, probe);
        Control.LayoutHost(probe);
        Control.LayoutHost(probe);
        using var subscription = new Subscription(window);

        Control.LayoutHost(probe);

        Assert.Equal(1, subscription.NextFrame().LayoutPasses);
    }

    [Fact]
    public void ContainerWithoutWindow_IsLeftAlone()
    {
        var other = NewWindow(new FakeClock { Step = 7 }, new Probe());
        using var subscription = new Subscription(other);
        var plain = new Plain();

        plain.Add(new Plain());
        plain.PerformLayout();
        using (FrameTimer.EnterLayout(plain)) { }

        Assert.Equal(0, subscription.NextFrame().LayoutPasses);
    }
}

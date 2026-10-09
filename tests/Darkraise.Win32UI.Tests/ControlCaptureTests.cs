namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class ControlCaptureTests
{
    public ControlCaptureTests() => ThemeManager.Initialize();

    private sealed class Probe : Control { }

    [Fact]
    public void Capture_is_off_by_default() => Assert.False(new Probe().HasMouseCapture);

    [Fact]
    public void Capture_can_be_taken_and_released()
    {
        var c = new Probe();
        c.CaptureMouse();
        Assert.True(c.HasMouseCapture);
        c.ReleaseMouseCapture();
        Assert.False(c.HasMouseCapture);
    }

    [Fact]
    public void Releasing_without_capturing_is_harmless()
    {
        var c = new Probe();
        c.ReleaseMouseCapture();
        Assert.False(c.HasMouseCapture);
    }

    // ── The attach/detach/dispose seam the local fallback flag introduces ──

    [Fact]
    public void Capture_taken_while_detached_is_not_promoted_on_attach()
    {
        var c = new Probe();
        c.CaptureMouse();
        Assert.True(c.HasMouseCapture); // local fallback only — no router exists yet

        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        window.Add(c);

        // A router is reachable now, so HasMouseCapture switches to asking IT — which never
        // captured c, so the pre-attach local flag must not leak through as a false positive.
        Assert.False(c.HasMouseCapture);
        Assert.False(router.IsCapturedBy(c));
    }

    [Fact]
    public void Capture_taken_while_attached_reads_false_once_the_control_is_removed()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var c = new Probe();
        window.Add(c);

        c.CaptureMouse();
        Assert.True(c.HasMouseCapture);
        Assert.True(router.IsCapturedBy(c));

        window.Remove(c); // detaches (nulls OwnerWindow/Parent) and disposes c

        Assert.False(c.HasMouseCapture);
    }

    [Fact]
    public void Disposing_a_detached_captured_control_clears_the_capture_flag()
    {
        var c = new Probe();
        c.CaptureMouse();
        Assert.True(c.HasMouseCapture);

        c.Dispose();

        Assert.False(c.HasMouseCapture);
    }
}

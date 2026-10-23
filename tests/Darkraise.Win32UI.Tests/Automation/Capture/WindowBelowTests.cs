using Darkraise.Win32UI.Automation.Capture;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Tests.Automation.Capture;

public class WindowBelowTests
{
    const nint Overlay = 1;
    const uint Own = 42;
    static readonly AutoRect Full = new(0, 0, 1000, 800);
    static readonly AutoPoint Point = new(100, 100);

    sealed record Fake(
        nint Handle,
        AutoRect Bounds,
        bool Visible = true,
        bool Cloaked = false,
        bool Desktop = false,
        uint Process = 7,
        bool ClickThrough = false
    );

    sealed class FakeWindows(params Fake[] zOrder) : ITopLevelWindows
    {
        Fake Of(nint window) => zOrder.Single(fake => fake.Handle == window);

        public nint Below(nint window)
        {
            var index = Array.FindIndex(zOrder, fake => fake.Handle == window);
            return index + 1 < zOrder.Length ? zOrder[index + 1].Handle : 0;
        }

        public bool IsVisible(nint window) => Of(window).Visible;

        public bool IsCloaked(nint window) => Of(window).Cloaked;

        public bool IsDesktop(nint window) => Of(window).Desktop;

        public bool IsClickThrough(nint window) => Of(window).ClickThrough;

        public uint ProcessId(nint window) => Of(window).Process;

        public AutoRect Bounds(nint window) => Of(window).Bounds;
    }

    static WindowUnder? Below(uint excluded, params Fake[] windows) =>
        CaptureHitTest.WindowBelow(Overlay, Point, new FakeWindows([new Fake(Overlay, Full), .. windows]), excluded);

    [Fact]
    public void TheFirstWindowBelowTheOverlayWhoseBoundsHoldThePoint_IsReturnedWithThem()
    {
        var bounds = new AutoRect(50, 50, 150, 150);
        Assert.Equal(
            new WindowUnder(11, bounds),
            Below(Own, new Fake(10, new AutoRect(200, 200, 300, 300)), new Fake(11, bounds), new Fake(12, Full))
        );
    }

    [Fact]
    public void InvisibleCloakedAndOwnWindows_AreSkipped()
    {
        Assert.Equal(
            new WindowUnder(13, Full),
            Below(
                Own,
                new Fake(10, Full, Visible: false),
                new Fake(11, Full, Cloaked: true),
                new Fake(12, Full, Process: Own),
                new Fake(13, Full)
            )
        );
    }

    [Fact]
    public void AWindowTheMouseClicksThrough_IsSkipped()
    {
        Assert.Equal(new WindowUnder(11, Full), Below(Own, new Fake(10, Full, ClickThrough: true), new Fake(11, Full)));
    }

    [Fact]
    public void ExcludingNoProcess_ReturnsTheCallersOwnWindowsToo()
    {
        Assert.Equal(new WindowUnder(12, Full), Below(0, new Fake(12, Full, Process: Own)));
    }

    [Fact]
    public void OverTheBareDesktop_ThereIsNoWindow()
    {
        Assert.Null(Below(Own, new Fake(20, Full, Desktop: true)));
        Assert.Null(Below(Own));
    }

    [Fact]
    public void AWindowAboveTheOverlay_IsNeverReturned()
    {
        var windows = new FakeWindows(new Fake(5, Full), new Fake(Overlay, Full));
        Assert.Null(CaptureHitTest.WindowBelow(Overlay, Point, windows, Own));
    }
}

namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;

public class ControlCaptureTests
{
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
}

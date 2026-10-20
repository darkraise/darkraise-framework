using System.Diagnostics;
using Darkraise.Win32UI.Automation;
using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Automation.Interop;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Tests.Automation.Support;

namespace Darkraise.Win32UI.Tests.Automation.Input;

[CollectionDefinition("RealMouse", DisableParallelization = true)]
public sealed class RealMouseCollectionDefinition;

public class MouseButtonFlagsTests
{
    [Theory]
    [InlineData(MouseButton.Left, NativeConstants.MOUSEEVENTF_LEFTDOWN, NativeConstants.MOUSEEVENTF_LEFTUP, 0u)]
    [InlineData(MouseButton.Right, NativeConstants.MOUSEEVENTF_RIGHTDOWN, NativeConstants.MOUSEEVENTF_RIGHTUP, 0u)]
    [InlineData(MouseButton.Middle, NativeConstants.MOUSEEVENTF_MIDDLEDOWN, NativeConstants.MOUSEEVENTF_MIDDLEUP, 0u)]
    [InlineData(MouseButton.X1, NativeConstants.MOUSEEVENTF_XDOWN, NativeConstants.MOUSEEVENTF_XUP, NativeConstants.XBUTTON1)]
    [InlineData(MouseButton.X2, NativeConstants.MOUSEEVENTF_XDOWN, NativeConstants.MOUSEEVENTF_XUP, NativeConstants.XBUTTON2)]
    public void GetButtonFlags_MapsEachButton(MouseButton button, uint down, uint up, uint data)
    {
        Assert.Equal((down, up, data), Mouse.GetButtonFlags(button));
    }
}

[Collection("RealMouse")]
public class MousePositionTests
{
    [Fact]
    public void Move_BetweenTwoInteriorPoints_LandsOnEach()
    {
        var center = ScreenInfo.Primary.WorkArea.Center;
        var first = new AutoPoint(center.X - 40, center.Y - 30);
        var second = new AutoPoint(center.X + 40, center.Y + 30);
        var previousOptions = AutomationSettings.Mouse;
        AutomationSettings.Mouse = new MouseOptions { MoveSpeed = 0 };
        var original = Mouse.Position;
        try
        {
            Mouse.Move(first);
            AssertNear(first, Mouse.Position);
            Mouse.Move(second);
            AssertNear(second, Mouse.Position);
        }
        finally
        {
            Mouse.Move(original);
            AutomationSettings.Mouse = previousOptions;
        }
    }

    // DPI virtualization in a process that is not per-monitor aware can round a logical point by a pixel.
    static void AssertNear(AutoPoint expected, AutoPoint actual)
    {
        Assert.InRange(actual.X, expected.X - 2, expected.X + 2);
        Assert.InRange(actual.Y, expected.Y - 2, expected.Y + 2);
    }
}

[Collection("InputSink")]
public class MouseInputTests
{
    [Fact]
    public void Click_MovesThenPressesAndReleases()
    {
        using var sink = new RecordingInputSink();
        Mouse.Click(10, 20);
        Assert.Equal(new[] { "cursor 10,20", "left down", "left up" }, sink.Events);
    }

    [Fact]
    public void DoubleClick_SendsTwoClicks()
    {
        using var sink = new RecordingInputSink();
        Mouse.DoubleClick(10, 20);
        Assert.Equal(new[] { "cursor 10,20", "left down", "left up", "left down", "left up" }, sink.Events);
    }

    [Fact]
    public void ClickWith_X1_UsesTheXButtonData()
    {
        using var sink = new RecordingInputSink();
        Mouse.ClickWith(MouseButton.X1, 5, 6);
        Assert.Equal(new[] { "cursor 5,6", "x1 down", "x1 up" }, sink.Events);
    }

    [Fact]
    public void Drag_PressesMovesAndReleases()
    {
        using var sink = new RecordingInputSink();
        Mouse.Drag(1, 2, 30, 40);
        Assert.Equal(new[] { "cursor 1,2", "left down", "cursor 30,40", "left up" }, sink.Events);
    }

    [Fact]
    public void MoveBy_OffsetsFromTheCurrentPosition()
    {
        using var sink = new RecordingInputSink();
        Mouse.Move(10, 10);
        Mouse.MoveBy(5, -3);
        Assert.Equal(new[] { "cursor 10,10", "cursor 15,7" }, sink.Events);
    }

    [Fact]
    public void Move_Smooth_EndsOnTheTarget()
    {
        using var sink = new RecordingInputSink();
        AutomationSettings.Mouse.MoveSpeed = 50;
        Mouse.Move(300, 200);
        Assert.Equal(new AutoPoint(300, 200), sink.Cursor);
        Assert.Equal("cursor 300,200", sink.Events[^1]);
    }
}

[Collection("InputSink")]
public class MouseCancellationTests
{
    [Fact]
    public void Click_PreCancelled_SendsNothing()
    {
        using var sink = new RecordingInputSink();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => Mouse.Click(10, 20, cts.Token));
        Assert.Empty(sink.Events);
    }

    [Fact]
    public void Click_CancelledWhileHeld_ReleasesTheButtonPromptly()
    {
        using var sink = new RecordingInputSink();
        AutomationSettings.Mouse.ClickHoldTime = 30_000;
        using var cancel = new TimedCancellation(200);
        var watch = Stopwatch.StartNew();
        Assert.ThrowsAny<OperationCanceledException>(() => Mouse.Click(10, 20, cancel.Token));
        Assert.True(watch.ElapsedMilliseconds < 5000, $"took {watch.ElapsedMilliseconds} ms");
        Assert.Equal(new[] { "cursor 10,20", "left down", "left up" }, sink.Events);
    }

    [Fact]
    public void DoubleClick_CancelledBetweenClicks_StopsAfterTheFirst()
    {
        using var sink = new RecordingInputSink();
        using var cts = new CancellationTokenSource();
        sink.AfterEvent = count =>
        {
            if (count == 3)
                cts.Cancel();
        };
        Assert.ThrowsAny<OperationCanceledException>(() => Mouse.DoubleClick(10, 20, cts.Token));
        Assert.Equal(new[] { "cursor 10,20", "left down", "left up" }, sink.Events);
    }

    [Fact]
    public void Drag_CancelledAfterPressing_ReleasesTheButton()
    {
        using var sink = new RecordingInputSink();
        using var cts = new CancellationTokenSource();
        sink.AfterEvent = count =>
        {
            if (count == 2)
                cts.Cancel();
        };
        Assert.ThrowsAny<OperationCanceledException>(() => Mouse.Drag(1, 2, 30, 40, cancellationToken: cts.Token));
        Assert.Equal(new[] { "cursor 1,2", "left down", "left up" }, sink.Events);
    }

    [Fact]
    public void Move_SmoothCancelled_StopsPromptlyShortOfTheTarget()
    {
        using var sink = new RecordingInputSink();
        AutomationSettings.Mouse.MoveSpeed = 30_000;
        using var cancel = new TimedCancellation(200);
        var watch = Stopwatch.StartNew();
        Assert.ThrowsAny<OperationCanceledException>(() => Mouse.Move(500, 500, cancel.Token));
        Assert.True(watch.ElapsedMilliseconds < 5000, $"took {watch.ElapsedMilliseconds} ms");
        Assert.NotEqual(new AutoPoint(500, 500), sink.Cursor);
    }
}

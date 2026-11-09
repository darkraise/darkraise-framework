using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Tools;

public sealed class QuickMaskToggleTests
{
    private static (QuickMaskToggle Toggle, FakeSelectionPort Port, List<string> Reports) NewToggle(
        bool withDocument = true,
        bool stroking = false,
        QuickMaskSettings? settings = null,
        Func<bool>? canToggle = null
    )
    {
        var port = new FakeSelectionPort();
        var reports = new List<string>();
        var toggle = new QuickMaskToggle(
            () => withDocument ? port : null,
            () => settings ?? new QuickMaskSettings(),
            () => stroking,
            reports.Add,
            canToggle
        );
        return (toggle, port, reports);
    }

    [Fact]
    public async Task WithNoPictureOpen_NothingHappens()
    {
        var (toggle, port, reports) = NewToggle(withDocument: false);

        await toggle.ToggleAsync();

        Assert.False(toggle.CanToggle);
        Assert.False(toggle.IsOn);
        Assert.Empty(port.Globals);
        Assert.Empty(reports);
    }

    [Fact]
    public async Task Toggling_EntersWithThePreferencesColourAndOpacity()
    {
        var (toggle, port, _) = NewToggle(settings: new QuickMaskSettings(0, 128, 255, 0.25));

        await toggle.ToggleAsync();

        Assert.Equal(["EnterQuickMask"], port.Globals);
        Assert.Equal((new ColorRgba(0, 128, 255, 255), 0.25f), port.LastOverlay);
        Assert.True(toggle.IsOn);
    }

    [Fact]
    public async Task TogglingAgain_Exits()
    {
        var (toggle, port, _) = NewToggle();
        await toggle.ToggleAsync();

        await toggle.ToggleAsync();

        Assert.Equal(["EnterQuickMask", "ExitQuickMask"], port.Globals);
        Assert.False(toggle.IsOn);
    }

    [Fact]
    public async Task WhileAStrokeIsCommitting_ItWaitsAndSaysSo()
    {
        var (toggle, port, reports) = NewToggle(stroking: true);

        await toggle.ToggleAsync();

        Assert.Empty(port.Globals);
        Assert.Equal([QuickMaskToggle.FinishingStroke], reports);
    }

    [Fact]
    public async Task ASecondToggleWhileTheFirstIsRunning_IsDropped()
    {
        var (toggle, port, reports) = NewToggle();
        var hold = new TaskCompletionSource();
        port.HoldQuickMask = hold.Task;
        var first = toggle.ToggleAsync();

        var second = toggle.ToggleAsync();
        Assert.True(second.IsCompleted);
        hold.SetResult();
        await first;
        await second;

        Assert.Equal(["EnterQuickMask"], port.Globals);
        Assert.True(toggle.IsOn);
        Assert.Empty(reports);
    }

    [Fact]
    public async Task AfterAToggleFinishes_TheNextOneRuns()
    {
        var (toggle, port, _) = NewToggle();
        await toggle.ToggleAsync();

        await toggle.ToggleAsync();

        Assert.Equal(["EnterQuickMask", "ExitQuickMask"], port.Globals);
    }

    [Fact]
    public async Task WhenThePredicateSaysNo_NothingHappens()
    {
        var (toggle, port, reports) = NewToggle(canToggle: () => false);

        await toggle.ToggleAsync();

        Assert.False(toggle.CanToggle);
        Assert.Empty(port.Globals);
        Assert.Empty(reports);
    }

    [Fact]
    public async Task ARefusal_IsReported()
    {
        var (toggle, port, reports) = NewToggle();
        port.NextRefusal = "Quick Mask is already on.";

        await toggle.ToggleAsync();

        Assert.Equal(["Quick Mask is already on."], reports);
        Assert.False(toggle.IsOn);
    }

    [Fact]
    public async Task Toggling_RaisesChanged()
    {
        var (toggle, _, _) = NewToggle();
        int raised = 0;
        toggle.Changed += (_, _) => raised++;

        await toggle.ToggleAsync();

        Assert.Equal(1, raised);
    }

    [Theory]
    [InlineData(ToolId.Brush, true)]
    [InlineData(ToolId.Pencil, true)]
    [InlineData(ToolId.Eraser, true)]
    [InlineData(ToolId.Hand, true)]
    [InlineData(ToolId.Zoom, true)]
    [InlineData(ToolId.Eyedropper, true)]
    [InlineData(ToolId.Move, false)]
    [InlineData(ToolId.MarqueeRect, false)]
    [InlineData(ToolId.Crop, false)]
    [InlineData(ToolId.Clone, false)]
    [InlineData(ToolId.Gradient, false)]
    public void OnlyThePaintingAndViewingTools_WorkInQuickMask(ToolId id, bool allowed)
    {
        Assert.Equal(allowed, QuickMaskToggle.Allows(id));
    }

    private sealed class ManualClock : TimeProvider
    {
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _ticks;

        public void Advance(int milliseconds) => _ticks += TimeSpan.TicksPerMillisecond * milliseconds;
    }

    private const int Q = 0x51;

    [Fact]
    public async Task HoldingQForASecond_TogglesOnce()
    {
        var port = new FakeSelectionPort();
        var clock = new ManualClock();
        var toggle = new QuickMaskToggle(
            () => port,
            () => new QuickMaskSettings(255, 0, 0, 0.5),
            () => false,
            _ => { },
            time: clock
        );

        await toggle.ChordAsync(Q);
        Assert.True(port.IsQuickMask);
        clock.Advance(500);
        for (int repeat = 0; repeat < 15; repeat++)
        {
            await toggle.ChordAsync(Q);
            clock.Advance(33);
        }

        Assert.True(port.IsQuickMask);
    }

    [Fact]
    public async Task ReleasingQ_LetsTheNextPressToggleAgain()
    {
        var port = new FakeSelectionPort();
        var toggle = new QuickMaskToggle(
            () => port,
            () => new QuickMaskSettings(255, 0, 0, 0.5),
            () => false,
            _ => { },
            time: new ManualClock()
        );

        await toggle.ChordAsync(Q);
        toggle.ChordReleased(Q);
        await toggle.ChordAsync(Q);

        Assert.False(port.IsQuickMask);
    }

    [Fact]
    public async Task TheMenuRowAndTheRail_AreNeverTakenForARepeat()
    {
        var port = new FakeSelectionPort();
        var toggle = new QuickMaskToggle(
            () => port,
            () => new QuickMaskSettings(255, 0, 0, 0.5),
            () => false,
            _ => { },
            time: new ManualClock()
        );

        await toggle.ChordAsync(Q);
        await toggle.ToggleAsync();

        Assert.False(port.IsQuickMask);
    }
}

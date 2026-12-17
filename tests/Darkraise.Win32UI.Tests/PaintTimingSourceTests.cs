using Darkraise.Win32UI.Graphics;

namespace Darkraise.Win32UI.Tests;

public class PaintTimingSourceTests
{
    private static readonly PaintStage[] Stages =
    [
        PaintStage.BeginPaint,
        PaintStage.Clear,
        PaintStage.Render,
        PaintStage.EndDraw,
        PaintStage.EndPaint,
    ];

    private static readonly PaintTiming TenToFifty = new(Ms(10), Ms(20), Ms(30), Ms(40), Ms(50), Ms(150));

    [Fact]
    public void EnabledSourceReportsEveryStageOnce()
    {
        var clock = new ScriptedClock(0, 10, 30, 60, 100, 150);
        var source = new PaintTimingSource(clock.Read, 1000) { Enabled = true };
        var records = new List<PaintTiming>();
        source.Completed += records.Add;

        Paint(source);
        source.Complete();

        Assert.Equal([TenToFifty], records);
    }

    [Fact]
    public void DisabledSourceReportsNothing()
    {
        var clock = new ScriptedClock();
        var source = new PaintTimingSource(clock.Read, 1000);
        var records = new List<PaintTiming>();
        source.Completed += records.Add;

        Paint(source);

        Assert.False(source.Enabled);
        Assert.Empty(records);
        Assert.Equal(0, clock.Reads);
    }

    [Fact]
    public void IncompletePaintReportsNothing()
    {
        var withoutBegin = new PaintTimingSource(new ScriptedClock().Read, 1000) { Enabled = true };
        var records = new List<PaintTiming>();
        withoutBegin.Completed += records.Add;
        withoutBegin.Complete();
        Assert.Empty(records);

        var restarted = new PaintTimingSource(new ScriptedClock(0, 5, 15, 35, 65, 105, 155).Read, 1000) { Enabled = true };
        restarted.Completed += records.Add;
        restarted.Begin();
        Paint(restarted);
        Assert.Equal([TenToFifty], records);
    }

    [Fact]
    public void PaintInterruptedByDisablingReportsNothing()
    {
        var source = new PaintTimingSource(new ScriptedClock(0, 10, 500).Read, 1000) { Enabled = true };
        var records = new List<PaintTiming>();
        source.Completed += records.Add;

        source.Begin();
        source.Mark(PaintStage.BeginPaint);
        source.Enabled = false;
        source.Enabled = true;
        source.Mark(PaintStage.Clear);
        source.Complete();

        Assert.Empty(records);
    }

    [Fact]
    public void UnmarkedStageReportsZero()
    {
        var source = new PaintTimingSource(new ScriptedClock(0, 10, 25).Read, 1000) { Enabled = true };
        var records = new List<PaintTiming>();
        source.Completed += records.Add;

        source.Begin();
        source.Mark(PaintStage.BeginPaint);
        source.Mark(PaintStage.EndPaint);
        source.Complete();

        Assert.Equal([new PaintTiming(Ms(10), TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, Ms(15), Ms(25))], records);
    }

    [Fact]
    public void StageSkippedByALaterPaintReportsZero()
    {
        var source = new PaintTimingSource(new ScriptedClock(0, 10, 30, 60, 100, 150, 200, 210, 225).Read, 1000)
        {
            Enabled = true,
        };
        var records = new List<PaintTiming>();
        source.Completed += records.Add;

        Paint(source);
        source.Begin();
        source.Mark(PaintStage.BeginPaint);
        source.Mark(PaintStage.EndPaint);
        source.Complete();

        Assert.Equal([TenToFifty, new PaintTiming(Ms(10), TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, Ms(15), Ms(25))], records);
    }

    private static void Paint(PaintTimingSource source)
    {
        source.Begin();
        foreach (var stage in Stages)
            source.Mark(stage);
        source.Complete();
    }

    private static TimeSpan Ms(int value) => TimeSpan.FromMilliseconds(value);

    private sealed class ScriptedClock(params long[] values)
    {
        public int Reads { get; private set; }

        public long Read() =>
            Reads < values.Length
                ? values[Reads++]
                : throw new InvalidOperationException("The clock was read more often than scripted.");
    }
}

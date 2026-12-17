using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Win32UI.Tests;

public class BenchmarksAndPaintProfileAcceptance
{
    private sealed class Ticks(params long[] values)
    {
        private int _next;

        public int Reads => _next;

        public long Read() => values[_next++];
    }

    private static void PaintOnce(PaintTimingSource source)
    {
        source.Begin();
        source.Mark(PaintStage.BeginPaint);
        source.Mark(PaintStage.Clear);
        source.Mark(PaintStage.Render);
        source.Mark(PaintStage.EndDraw);
        source.Mark(PaintStage.EndPaint);
        source.Complete();
    }

    [Fact]
    public void A13_enabled_each_completed_paint_yields_one_record_with_every_stage_and_the_total()
    {
        var clock = new Ticks(100, 103, 111, 130, 135, 148, 200, 202, 210, 240, 241, 250);
        var source = new PaintTimingSource(clock.Read, 1000) { Enabled = true };
        var records = new List<PaintTiming>();
        source.Completed += records.Add;

        PaintOnce(source);
        Assert.Single(records);
        PaintOnce(source);

        Assert.Equal(2, records.Count);
        Assert.Equal(
            new PaintTiming(
                TimeSpan.FromMilliseconds(3),
                TimeSpan.FromMilliseconds(8),
                TimeSpan.FromMilliseconds(19),
                TimeSpan.FromMilliseconds(5),
                TimeSpan.FromMilliseconds(13),
                TimeSpan.FromMilliseconds(48)
            ),
            records[0]
        );
        Assert.Equal(
            new PaintTiming(
                TimeSpan.FromMilliseconds(2),
                TimeSpan.FromMilliseconds(8),
                TimeSpan.FromMilliseconds(30),
                TimeSpan.FromMilliseconds(1),
                TimeSpan.FromMilliseconds(9),
                TimeSpan.FromMilliseconds(50)
            ),
            records[1]
        );
    }

    [Fact]
    public void A13_enabled_with_the_system_timer_reports_a_total_covering_the_stages()
    {
        var source = new PaintTimingSource { Enabled = true };
        var records = new List<PaintTiming>();
        source.Completed += records.Add;

        PaintOnce(source);

        var record = Assert.Single(records);
        var sum = record.BeginPaint + record.Clear + record.Render + record.EndDraw + record.EndPaint;
        Assert.True(record.Total >= TimeSpan.Zero);
        Assert.True(
            (sum - record.Total).Duration() <= TimeSpan.FromMilliseconds(1),
            $"Stages sum to {sum}, total is {record.Total}."
        );
    }

    [Fact]
    public void A13_timing_is_disabled_by_default_and_a_disabled_source_yields_no_record_and_reads_no_clock()
    {
        Assert.False(new PaintTimingSource().Enabled);
        var clock = new Ticks();
        var source = new PaintTimingSource(clock.Read, 1000);
        Assert.False(source.Enabled);
        var records = new List<PaintTiming>();
        source.Completed += records.Add;

        PaintOnce(source);
        PaintOnce(source);

        Assert.Empty(records);
        Assert.Equal(0, clock.Reads);
    }

    [Fact]
    public void A13_switching_timing_off_stops_the_records()
    {
        var clock = new Ticks(0, 1, 2, 3, 4, 5);
        var source = new PaintTimingSource(clock.Read, 1000) { Enabled = true };
        var records = new List<PaintTiming>();
        source.Completed += records.Add;

        PaintOnce(source);
        source.Enabled = false;
        PaintOnce(source);

        Assert.Single(records);
    }

    [Fact]
    public void A13_a_paint_that_never_completes_yields_no_record()
    {
        var clock = new Ticks(0, 1, 2);
        var source = new PaintTimingSource(clock.Read, 1000) { Enabled = true };
        var records = new List<PaintTiming>();
        source.Completed += records.Add;

        source.Begin();
        source.Mark(PaintStage.BeginPaint);
        source.Mark(PaintStage.EndPaint);

        Assert.Empty(records);
    }

    [Fact]
    public void A13_a_window_exposes_its_timing_source_as_a_read_only_property()
    {
        var property = typeof(Window).GetProperty("PaintTiming");
        Assert.NotNull(property);
        Assert.Equal(typeof(PaintTimingSource), property.PropertyType);
        Assert.Null(property.SetMethod);
    }
}

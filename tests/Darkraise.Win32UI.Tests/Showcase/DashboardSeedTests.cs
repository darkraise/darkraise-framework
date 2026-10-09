namespace Darkraise.Win32UI.Tests.Showcase;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UIShowcase.Dashboard;

/// <summary>The dashboard's deterministic working set (spec §4): literal tables, no clock, no randomness.</summary>
public class DashboardSeedTests
{
    [Fact]
    public void Runs_PadToTwentyEight()
    {
        Assert.Equal(28, DashboardSeed.CreateRuns().Count);
    }

    [Fact]
    public void Runs_LeadWithTheSevenMockupRowsInOrder()
    {
        var runs = DashboardSeed.CreateRuns();

        Assert.Equal(
            [
                "Nightly index rebuild",
                "Sync product catalog",
                "Send digest emails",
                "Retry failed webhooks",
                "Clean temp storage",
                "Import exchange rates",
                "Generate usage report",
            ],
            runs.Take(7).Select(r => r.Job)
        );
        Assert.Equal(
            [
                RunStatus.Running,
                RunStatus.Completed,
                RunStatus.Completed,
                RunStatus.Failed,
                RunStatus.Queued,
                RunStatus.Completed,
                RunStatus.Retrying,
            ],
            runs.Take(7).Select(r => r.Status)
        );
        Assert.Equal(["02:00", "01:47", "01:30", "01:12", "—", "01:00", "00:45"], runs.Take(7).Select(r => r.Started));
        Assert.Equal(
            ["0 2 * * *", "Manual", "30 1 * * *", "Continuation", "0 3 * * 0", "0 1 * * *", "Manual"],
            runs.Take(7).Select(r => r.Trigger)
        );
    }

    [Fact]
    public void Runs_ExactlyOneRunningRow_AtTheFrozenSixtyFourPercent()
    {
        var running = Assert.Single(DashboardSeed.CreateRuns(), r => r.Status == RunStatus.Running);
        Assert.Equal(0.64, running.Progress);
        Assert.Equal("Nightly index rebuild", running.Job);
    }

    [Fact]
    public void Runs_AreDeterministicAcrossCalls()
    {
        Assert.Equal(DashboardSeed.CreateRuns(), DashboardSeed.CreateRuns());
    }

    [Fact]
    public void Runs_QueuedRowsHaveNoDurationAndNoStartTime()
    {
        var queued = DashboardSeed.CreateRuns().Where(r => r.Status == RunStatus.Queued).ToList();
        Assert.NotEmpty(queued);
        Assert.All(queued, r => Assert.Null(r.Duration));
        Assert.All(queued, r => Assert.Equal("—", r.Started));
    }

    [Theory]
    [InlineData(0, 2, 14, "2 m 14 s")]
    [InlineData(0, 0, 48, "48 s")]
    [InlineData(0, 1, 3, "1 m 03 s")]
    [InlineData(0, 3, 40, "3 m 40 s")]
    public void FormatDuration_MatchesTheMockupCells(int h, int m, int s, string expected)
    {
        Assert.Equal(expected, DashboardSeed.FormatDuration(new TimeSpan(h, m, s)));
    }

    [Theory]
    [InlineData("0 3 * * 0", "Starts 03:00")]
    [InlineData("30 1 * * *", "Starts 01:30")]
    [InlineData("Manual", "Queued")]
    [InlineData("Continuation", "Queued")]
    public void QueuedCellText_DerivesTheStartFromCronTriggers(string trigger, string expected)
    {
        Assert.Equal(expected, DashboardSeed.QueuedCellText(trigger));
    }

    [Fact]
    public void ChartRanges_HaveConsistentPointCounts()
    {
        Assert.Equal(3, DashboardSeed.ChartRanges.Count);
        Assert.Equal([13, 7, 30], DashboardSeed.ChartRanges.Select(r => r.XLabels.Length));
        Assert.All(
            DashboardSeed.ChartRanges,
            r =>
            {
                Assert.Equal(r.XLabels.Length, r.Completed.Length);
                Assert.Equal(r.XLabels.Length, r.Failed.Length);
                Assert.True(r.Completed.Concat(r.Failed).All(v => v >= 0 && v <= r.YMax));
            }
        );
    }

    [Fact]
    public void TwentyFourHourRange_MatchesTheMockupSvgDecode()
    {
        var day = DashboardSeed.ChartRanges[0];
        Assert.Equal([40, 34, 42, 66, 86, 109, 125, 144, 118, 128, 99, 77, 86], day.Completed);
        Assert.Equal([6, 5, 8, 10, 14, 11, 18, 12, 22, 16, 19, 13, 16], day.Failed);
        Assert.Equal(160, day.YMax);
        Assert.Equal("00:00", day.XLabels[0]);
        Assert.Equal("14:00", day.XLabels[7]);
        Assert.Equal("24:00", day.XLabels[12]);
    }

    [Fact]
    public void Donut_SlicesSumToTheCenterTotal()
    {
        Assert.Equal(1284, DashboardSeed.DonutValues.Sum());
        Assert.Equal(["Completed", "Failed", "Queued"], DashboardSeed.DonutLabels);
    }

    [Fact]
    public void Stats_AreTheFourMockupCards()
    {
        Assert.Equal(["Runs today", "Running now", "Failed (24 h)", "Queue depth"], DashboardSeed.Stats.Select(s => s.Label));
        Assert.Equal(["1,284", "3", "7", "42"], DashboardSeed.Stats.Select(s => s.Value));
        Assert.Equal(
            [Badge.BadgeVariant.Green, Badge.BadgeVariant.Sky, Badge.BadgeVariant.Destructive, Badge.BadgeVariant.Green],
            DashboardSeed.Stats.Select(s => s.BadgeVariant)
        );
    }
}

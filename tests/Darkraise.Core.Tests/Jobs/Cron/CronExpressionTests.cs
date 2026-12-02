using Darkraise.Jobs.Cron;

namespace Darkraise.Tests.Jobs.Cron;

public class CronExpressionTests
{
    [Fact]
    public void Parse_EveryMinute_Succeeds()
    {
        var cron = CronExpression.Parse("* * * * *");
        Assert.NotNull(cron);
    }

    [Fact]
    public void Parse_Hourly_Succeeds()
    {
        var cron = CronExpression.Parse("0 * * * *");
        Assert.NotNull(cron);
        Assert.True(cron.Minute.Matches(0));
        Assert.False(cron.Minute.Matches(1));
    }

    [Fact]
    public void Parse_SpecificTime_Succeeds()
    {
        var cron = CronExpression.Parse("30 14 * * *");
        Assert.True(cron.Minute.Matches(30));
        Assert.True(cron.Hour.Matches(14));
    }

    [Fact]
    public void Parse_WithSteps_Succeeds()
    {
        var cron = CronExpression.Parse("*/5 * * * *");
        Assert.True(cron.Minute.Matches(0));
        Assert.True(cron.Minute.Matches(5));
        Assert.True(cron.Minute.Matches(10));
        Assert.False(cron.Minute.Matches(1));
    }

    [Fact]
    public void Parse_WithRanges_Succeeds()
    {
        var cron = CronExpression.Parse("0 9-17 * * *");
        Assert.True(cron.Hour.Matches(9));
        Assert.True(cron.Hour.Matches(17));
        Assert.False(cron.Hour.Matches(8));
        Assert.False(cron.Hour.Matches(18));
    }

    [Fact]
    public void Parse_WithList_Succeeds()
    {
        var cron = CronExpression.Parse("0 0 * * 1,3,5");
        Assert.True(cron.DayOfWeek.Matches(1));
        Assert.True(cron.DayOfWeek.Matches(3));
        Assert.True(cron.DayOfWeek.Matches(5));
        Assert.False(cron.DayOfWeek.Matches(0));
        Assert.False(cron.DayOfWeek.Matches(2));
    }

    [Fact]
    public void Parse_InvalidFieldCount_Throws()
    {
        Assert.Throws<FormatException>(() => CronExpression.Parse("* * *"));
        Assert.Throws<FormatException>(() => CronExpression.Parse("* * * * * *"));
    }

    [Fact]
    public void Parse_InvalidValue_Throws()
    {
        Assert.Throws<FormatException>(() => CronExpression.Parse("60 * * * *"));
        Assert.Throws<FormatException>(() => CronExpression.Parse("* 25 * * *"));
    }

    [Fact]
    public void TryParse_ValidExpression_ReturnsTrue()
    {
        Assert.True(CronExpression.TryParse("* * * * *", out var result));
        Assert.NotNull(result);
    }

    [Fact]
    public void TryParse_InvalidExpression_ReturnsFalse()
    {
        Assert.False(CronExpression.TryParse("invalid", out var result));
        Assert.Null(result);
    }

    [Fact]
    public void TryParse_NullOrEmpty_ReturnsFalse()
    {
        Assert.False(CronExpression.TryParse(null, out _));
        Assert.False(CronExpression.TryParse("", out _));
        Assert.False(CronExpression.TryParse("   ", out _));
    }

    [Fact]
    public void Matches_MatchingTime_ReturnsTrue()
    {
        var cron = CronExpression.Parse("30 14 15 6 *");
        var time = new DateTime(2025, 6, 15, 14, 30, 0);
        Assert.True(cron.Matches(time));
    }

    [Fact]
    public void Matches_NonMatchingTime_ReturnsFalse()
    {
        var cron = CronExpression.Parse("30 14 15 6 *");
        var time = new DateTime(2025, 6, 15, 14, 31, 0);
        Assert.False(cron.Matches(time));
    }

    [Fact]
    public void GetNextOccurrence_EveryMinute_ReturnsNextMinute()
    {
        var cron = CronExpression.Parse("* * * * *");
        var now = new DateTime(2025, 1, 1, 12, 0, 0);
        var next = cron.GetNextOccurrence(now);
        Assert.NotNull(next);
        Assert.Equal(new DateTime(2025, 1, 1, 12, 1, 0), next.Value);
    }

    [Fact]
    public void GetNextOccurrence_Hourly_ReturnsNextHour()
    {
        var cron = CronExpression.Parse("0 * * * *");
        var now = new DateTime(2025, 1, 1, 12, 30, 0);
        var next = cron.GetNextOccurrence(now);
        Assert.NotNull(next);
        Assert.Equal(new DateTime(2025, 1, 1, 13, 0, 0), next.Value);
    }

    [Fact]
    public void GetNextOccurrence_Daily_ReturnsNextDay()
    {
        var cron = CronExpression.Parse("0 0 * * *");
        var now = new DateTime(2025, 1, 1, 0, 0, 0);
        var next = cron.GetNextOccurrence(now);
        Assert.NotNull(next);
        Assert.Equal(new DateTime(2025, 1, 2, 0, 0, 0), next.Value);
    }

    [Fact]
    public void GetNextOccurrence_SpecificDayOfWeek_SkipsDays()
    {
        // Monday only (1)
        var cron = CronExpression.Parse("0 0 * * 1");
        // 2025-01-01 is a Wednesday
        var now = new DateTime(2025, 1, 1, 0, 0, 0);
        var next = cron.GetNextOccurrence(now);
        Assert.NotNull(next);
        // Next Monday is January 6, 2025
        Assert.Equal(new DateTime(2025, 1, 6, 0, 0, 0), next.Value);
    }

    [Fact]
    public void GetNextOccurrence_MonthBoundary_CrossesMonth()
    {
        var cron = CronExpression.Parse("0 0 1 * *");
        var now = new DateTime(2025, 1, 15, 0, 0, 0);
        var next = cron.GetNextOccurrence(now);
        Assert.NotNull(next);
        Assert.Equal(new DateTime(2025, 2, 1, 0, 0, 0), next.Value);
    }

    [Fact]
    public void GetNextOccurrence_WithSteps_ReturnsCorrect()
    {
        var cron = CronExpression.Parse("*/15 * * * *");
        var now = new DateTime(2025, 1, 1, 12, 3, 0);
        var next = cron.GetNextOccurrence(now);
        Assert.NotNull(next);
        Assert.Equal(new DateTime(2025, 1, 1, 12, 15, 0), next.Value);
    }

    [Fact]
    public void Predefined_Constants_AreValid()
    {
        Assert.True(CronExpression.TryParse(CronExpression.Predefined.EveryMinute, out _));
        Assert.True(CronExpression.TryParse(CronExpression.Predefined.Every5Minutes, out _));
        Assert.True(CronExpression.TryParse(CronExpression.Predefined.Every15Minutes, out _));
        Assert.True(CronExpression.TryParse(CronExpression.Predefined.Every30Minutes, out _));
        Assert.True(CronExpression.TryParse(CronExpression.Predefined.Hourly, out _));
        Assert.True(CronExpression.TryParse(CronExpression.Predefined.Daily, out _));
        Assert.True(CronExpression.TryParse(CronExpression.Predefined.Weekly, out _));
        Assert.True(CronExpression.TryParse(CronExpression.Predefined.Monthly, out _));
    }
}

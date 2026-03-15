using Darkraise.Jobs.Cron;

namespace Darkraise.Tests.Jobs.Cron;

public class CronFieldTests
{
    [Fact]
    public void Parse_Wildcard_MatchesAll()
    {
        var field = CronField.Parse("*", 0, 59);
        Assert.True(field.IsWildcard);
        Assert.Equal(60, field.AllowedValues.Count);
        for (var i = 0; i <= 59; i++)
            Assert.True(field.Matches(i));
    }

    [Fact]
    public void Parse_ExactValue_MatchesOnlyThatValue()
    {
        var field = CronField.Parse("5", 0, 59);
        Assert.False(field.IsWildcard);
        Assert.Single(field.AllowedValues);
        Assert.True(field.Matches(5));
        Assert.False(field.Matches(4));
        Assert.False(field.Matches(6));
    }

    [Fact]
    public void Parse_Range_MatchesRange()
    {
        var field = CronField.Parse("1-5", 0, 59);
        Assert.Equal(5, field.AllowedValues.Count);
        for (var i = 1; i <= 5; i++)
            Assert.True(field.Matches(i));
        Assert.False(field.Matches(0));
        Assert.False(field.Matches(6));
    }

    [Fact]
    public void Parse_Step_MatchesSteps()
    {
        var field = CronField.Parse("*/15", 0, 59);
        Assert.True(field.Matches(0));
        Assert.True(field.Matches(15));
        Assert.True(field.Matches(30));
        Assert.True(field.Matches(45));
        Assert.False(field.Matches(1));
        Assert.False(field.Matches(14));
    }

    [Fact]
    public void Parse_List_MatchesListedValues()
    {
        var field = CronField.Parse("1,3,5,7", 0, 59);
        Assert.Equal(4, field.AllowedValues.Count);
        Assert.True(field.Matches(1));
        Assert.True(field.Matches(3));
        Assert.True(field.Matches(5));
        Assert.True(field.Matches(7));
        Assert.False(field.Matches(2));
        Assert.False(field.Matches(4));
    }

    [Fact]
    public void Parse_RangeWithStep_MatchesCorrectly()
    {
        var field = CronField.Parse("1-10/3", 0, 59);
        Assert.True(field.Matches(1));
        Assert.True(field.Matches(4));
        Assert.True(field.Matches(7));
        Assert.True(field.Matches(10));
        Assert.False(field.Matches(2));
        Assert.False(field.Matches(3));
    }

    [Fact]
    public void Parse_OutOfRange_Throws()
    {
        Assert.Throws<FormatException>(() => CronField.Parse("60", 0, 59));
        Assert.Throws<FormatException>(() => CronField.Parse("-1", 0, 59));
    }

    [Fact]
    public void Parse_InvalidFormat_Throws()
    {
        Assert.Throws<FormatException>(() => CronField.Parse("abc", 0, 59));
        Assert.Throws<FormatException>(() => CronField.Parse("*/0", 0, 59));
    }

    [Fact]
    public void Parse_StartWithStep_MatchesFromStart()
    {
        // "5/10" means starting at 5, every 10: 5, 15, 25, 35, 45, 55
        var field = CronField.Parse("5/10", 0, 59);
        Assert.True(field.Matches(5));
        Assert.True(field.Matches(15));
        Assert.True(field.Matches(25));
        Assert.False(field.Matches(0));
        Assert.False(field.Matches(10));
    }
}

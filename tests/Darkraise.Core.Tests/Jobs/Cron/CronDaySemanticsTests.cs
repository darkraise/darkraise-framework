using Darkraise.Jobs.Cron;

namespace Darkraise.Tests.Jobs.Cron;

public class CronDaySemanticsTests
{
    private static readonly DateTime MondayMarch9_2026 = new(2026, 3, 9);
    private static readonly DateTime FridayMarch13_2026 = new(2026, 3, 13);
    private static readonly DateTime TuesdayMarch10_2026 = new(2026, 3, 10);

    [Fact]
    public void Matches_BothDayFieldsRestricted_EitherFieldFires()
    {
        var cron = CronExpression.Parse("0 0 13 * 1");

        Assert.True(cron.Matches(MondayMarch9_2026));
        Assert.True(cron.Matches(FridayMarch13_2026));
        Assert.False(cron.Matches(TuesdayMarch10_2026));
    }

    [Fact]
    public void GetNextOccurrence_BothDayFieldsRestricted_FindsEitherMatch()
    {
        var cron = CronExpression.Parse("0 0 13 * 1");

        var next = cron.GetNextOccurrence(new DateTime(2026, 3, 1));

        // First Monday after March 1st wins under OR semantics (not Friday-the-13th).
        Assert.Equal(new DateTime(2026, 3, 2), next!.Value.Date);
    }

    [Fact]
    public void Matches_DayOfWeekWildcard_MatchesOnlyDayOfMonth()
    {
        var cron = CronExpression.Parse("0 0 13 * *");

        Assert.False(cron.Matches(MondayMarch9_2026));
        Assert.True(cron.Matches(FridayMarch13_2026));
    }

    [Fact]
    public void Matches_DayOfMonthWildcard_MatchesOnlyDayOfWeek()
    {
        var cron = CronExpression.Parse("0 0 * * 1");

        Assert.False(cron.Matches(FridayMarch13_2026));
        Assert.True(cron.Matches(MondayMarch9_2026));
    }

    [Fact]
    public void Parse_DayOfWeekSeven_IsSundayAlias()
    {
        var sundayMarch1_2026 = new DateTime(2026, 3, 1);
        var cron = CronExpression.Parse("0 0 * * 7");

        Assert.True(cron.Matches(sundayMarch1_2026));
        Assert.False(cron.Matches(MondayMarch9_2026));
    }

    [Fact]
    public void Parse_DayOfWeekRangeIncludingSeven_WrapsToSunday()
    {
        var sundayMarch1_2026 = new DateTime(2026, 3, 1);
        var saturdayFeb28_2026 = new DateTime(2026, 2, 28);
        var cron = CronExpression.Parse("0 0 * * 5-7");

        Assert.True(cron.Matches(sundayMarch1_2026));
        Assert.True(cron.Matches(saturdayFeb28_2026));
        Assert.False(cron.Matches(TuesdayMarch10_2026));
    }

    [Fact]
    public void GetNextOccurrence_DayOfMonthImpossibleThisMonth_StillFiresOnDayOfWeek()
    {
        // February has no 31st, but under OR semantics every Monday still fires. The
        // month-skip shortcut must not jump past them.
        var cron = CronExpression.Parse("0 0 31 * 1");

        var next = cron.GetNextOccurrence(new DateTime(2026, 2, 1));

        Assert.Equal(new DateTime(2026, 2, 2), next!.Value.Date);
    }

    [Fact]
    public void GetNextOccurrence_AgreesWithMatches_WhenBothDayFieldsRestricted()
    {
        var cron = CronExpression.Parse("0 0 31 * 1");
        var next = cron.GetNextOccurrence(new DateTime(2026, 2, 1));

        Assert.True(cron.Matches(next!.Value));
    }

    [Fact]
    public void Matches_DayOfMonthStep_CountsAsUnrestricted()
    {
        // Vixie cron treats a leading "*" as no restriction, so the day fields combine with
        // AND here: only Mondays that also fall on an odd day of the month fire.
        var cron = CronExpression.Parse("0 0 */2 * 1");

        Assert.True(cron.Matches(MondayMarch9_2026));
        Assert.False(cron.Matches(new DateTime(2026, 3, 2)));
        Assert.False(cron.Matches(TuesdayMarch10_2026));
    }
}

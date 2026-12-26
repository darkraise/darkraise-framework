using System.Globalization;
using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Providers.SqlServer;
using Darkraise.Data.Query;
using Darkraise.Tests.Data.Sql;

namespace Darkraise.Tests.Data.Query;

// Lists past SQL Server's 2,098 parameters, each sent as one JSON parameter.
public sealed class PackedListTests
{
    private const string Where = "SELECT [t0].[Id] FROM [Rows] AS [t0] WHERE ";

    private static readonly SqlServerExpressionContext Context = new(SqlServerOffline.Options<SqlServerExpressionContext>());

    [Fact]
    public void A_list_is_packed_past_the_most_parameters()
    {
        (string sql, IReadOnlyList<object?> values) = Statement(ById(Ids(2098)));
        Assert.StartsWith(Where + "[t0].[Id] IN (@p0, @p1, ", sql, StringComparison.Ordinal);
        Assert.Equal(2098, values.Count);

        (sql, values) = Statement(ById(Ids(2099)));
        Assert.Equal(Where + "[t0].[Id] IN (SELECT [v] FROM OPENJSON(@p0, '$[0]') WITH ([v] int '$'))", sql);
        Assert.Equal("[[" + string.Join(',', Ids(2099)) + "]]", Assert.Single(values));

        Assert.Same(Prepare(ById(Ids(2099))), Prepare(ById(Ids(10_000))));
    }

    [Fact]
    public void The_longest_lists_are_packed_first()
    {
        int[] few = [1, 2, 3];
        int[] many = Ids(3000);
        int above = 7;

        (string sql, IReadOnlyList<object?> values) = Statement(
            Context.Rows.Where(r => few.Contains(r.Age) && many.Contains(r.Id) && r.Id > above).Select(r => r.Id)
        );

        Assert.Equal(
            Where
                + "[t0].[Age] IN (@p1, @p2, @p3, @p4) AND [t0].[Id] IN (SELECT [v] FROM OPENJSON(@p5, '$[0]') WITH "
                + "([v] int '$')) AND [t0].[Id] > @p0",
            sql
        );
        Assert.Equal(new object?[] { 7, 1, 2, 3, 3 }, values.Take(5));
        Assert.Equal(6, values.Count);
    }

    [Fact]
    public void Each_value_is_read_in_its_own_type()
    {
        string[] keys = [.. Ids(2099).Select(i => "k" + i)];
        DateTime[] walls = [.. Ids(2099).Select(i => new DateTime(2026, 12, 17).AddDays(i))];
        decimal[] prices = [.. Ids(2098).Select(i => (decimal)i), 0.0000000000000000000000000001m];

        Assert.Equal(
            Where
                + "([t0].[Key] IN (SELECT CAST([v] COLLATE Cyrillic_General_CI_AS AS varchar(8000)) FROM OPENJSON(@p0, "
                + "'$[0]') WITH ([v] nvarchar(4000) '$')) AND [t0].[Key] IN (SELECT [v] FROM OPENJSON(@p0, '$[0]') WITH "
                + "([v] nvarchar(4000) '$')))",
            Statement(Context.Rows.Where(r => keys.Contains(r.Key)).Select(r => r.Id)).Sql
        );
        Assert.Equal(
            Where + "[t0].[Legacy] IN (SELECT CAST([v] AS datetime) FROM OPENJSON(@p0, '$[0]') WITH ([v] datetime2(7) " + "'$'))",
            Statement(Context.Rows.Where(r => walls.Contains(r.Legacy)).Select(r => r.Id)).Sql
        );
        Assert.Equal(
            Where
                + "([t0].[Price] IN (SELECT [v] FROM OPENJSON(@p0, '$[0]') WITH ([v] decimal(38,9) '$')) OR [t0].[Price] IN "
                + "(SELECT [v] FROM OPENJSON(@p0, '$[1]') WITH ([v] decimal(38,28) '$')))",
            Statement(Context.Rows.Where(r => prices.Contains(r.Price)).Select(r => r.Id)).Sql
        );
    }

    [Fact]
    public void The_text_holds_every_kind()
    {
        Assert.Equal((1, "[[1,0]]"), Packed(list => list.Add(true), list => list.Add(false)));
        Assert.Equal((1, "[[-5,9223372036854775807]]"), Packed(list => list.Add((short)-5), list => list.Add(long.MaxValue)));
        Assert.Equal((1, "[[\"0.1\",\"1E+300\"]]"), Packed(list => list.Add(0.1f), list => list.Add(1e300)));
        Assert.Equal(
            (7, "[[\"79228162514264337593543950335\"],[\"1.0000000001\"],[\"0.0000000000000000001\"]]"),
            Packed(list => list.Add(0.0000000000000000001m), list => list.Add(1.0000000001m), list => list.Add(decimal.MaxValue))
        );
        Assert.Equal(
            (1, "[[\"a\\u0022\\u005c\\u0000é\ud83d\",\"\"]]"),
            Packed(list => list.Add("a\"\\\0é\ud83d"), list => list.Add(""))
        );
        Assert.Equal((2, "[[\"" + new string('x', 4001) + "\"]]"), Packed(list => list.Add(new string('x', 4001))));
        Assert.Equal((1, "[[\"AQID\"]]"), Packed(list => list.Add([1, 2, 3])));
        Assert.Equal(2, Packed(list => list.Add(new byte[8001])).Groups);
        Assert.Equal((1, "[[\"0001-01-01\"]]"), Packed(list => list.Add(DateOnly.MinValue)));
        Assert.Equal(
            (1, "[[\"23:59:59.9999999\",\"01:00:00.0000000\"]]"),
            Packed(list => list.Add(TimeOnly.MaxValue), list => list.Add(TimeSpan.FromHours(1)))
        );
        Assert.Equal(
            (1, "[[\"2026-12-17T01:02:03.0000001\"]]"),
            Packed(list => list.Add(new DateTime(2026, 12, 17, 1, 2, 3).AddTicks(1)))
        );
        Assert.Equal(
            (1, "[[\"2026-12-17T01:02:03.0000000-05:30\"]]"),
            Packed(list => list.Add(new DateTimeOffset(2026, 12, 17, 1, 2, 3, TimeSpan.FromMinutes(-330))))
        );
    }

    [Fact]
    public void The_text_does_not_depend_on_the_culture()
    {
        CultureInfo before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            Assert.Equal((1, "[[\"1.5\",\"-2.5\"]]"), Packed(list => list.Add(1.5f), list => list.Add(-2.5)));
            Assert.Equal((1, "[[\"1.5\"]]"), Packed(list => list.Add(1.5m)));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void Values_the_server_would_change_are_refused()
    {
        foreach (double value in new[] { double.NaN, double.PositiveInfinity, double.Epsilon })
            Assert.Throws<NotSupportedException>(() => new SqlServerJsonList().Add(value));
        Assert.Throws<NotSupportedException>(() => new SqlServerJsonList().Add(float.Epsilon));
        Assert.Throws<ArgumentException>(() => new SqlServerJsonList().Add(TimeSpan.FromDays(1)));
    }

    private static (int Groups, string Text) Packed(params Action<ParameterWriter>[] values)
    {
        var list = new SqlServerJsonList();
        foreach (Action<ParameterWriter> add in values)
            add(list);
        return (list.Groups, list.Text);
    }

    private static int[] Ids(int length) => [.. Enumerable.Range(0, length)];

    private static IQueryable<int> ById(int[] ids) => Context.Rows.Where(r => ids.Contains(r.Id)).Select(r => r.Id);

    private static (string Sql, IReadOnlyList<object?> Values) Statement(IQueryable<int> query) =>
        Assert.Single(Context.QueryProvider.StatementsForTest(query.Expression, TerminalOperator.ToList));

    private static QueryText Prepare(IQueryable<int> query) =>
        Context.QueryProvider.Executor.Prepare<int, List<int>>(query.Expression, TerminalOperator.ToList, out _);
}

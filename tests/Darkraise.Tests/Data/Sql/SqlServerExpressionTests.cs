using Darkraise.Data;
using Darkraise.Data.Query;

namespace Darkraise.Tests.Data.Sql;

// Every text here was run on SQL Server 2022 and 2025 when it was written.
public sealed class SqlServerExpressionTests
{
    private static readonly SqlServerExpressionContext Context = new(SqlServerOffline.Options<SqlServerExpressionContext>());

    private static IQueryable<SqlServerRow> Rows => Context.Rows;

    private static readonly int N = 3;
    private static readonly int? Maybe = 3;
    private static readonly decimal D = 1.5m;
    private static readonly string S = "a[%";
    private static readonly DateTime Utc = new(2026, 12, 13, 10, 11, 12, DateTimeKind.Utc);
    private static readonly DateTime Wall = new(2026, 12, 13, 10, 11, 12, DateTimeKind.Unspecified);

    [Fact]
    public void Booleans()
    {
        Check(
            "SELECT [t0].[Id] FROM [Rows] AS [t0] WHERE [t0].[Flag] = CAST(1 AS bit)",
            Rows.Where(r => r.Flag).Select(r => r.Id)
        );
        Check(
            "SELECT [t0].[Id] FROM [Rows] AS [t0] WHERE NOT ([t0].[Flag] = CAST(1 AS bit))",
            Rows.Where(r => !r.Flag).Select(r => r.Id)
        );
        Check("SELECT [t0].[Flag] FROM [Rows] AS [t0]", Rows.Select(r => r.Flag));
        Check(
            "SELECT [t0].[Id] FROM [Rows] AS [t0] WHERE ([t0].[Flag] = CAST(1 AS bit) OR [t0].[Age] > @p0) AND "
                + "[t0].[Name] = @p1",
            Rows.Where(r => (r.Flag || r.Age > N) && r.Name == S).Select(r => r.Id)
        );
        Check(
            "SELECT CAST(CASE WHEN [t0].[Age] > @p0 THEN 1 ELSE 0 END AS bit) FROM [Rows] AS [t0]",
            Rows.Select(r => r.Age > N)
        );
        Check(
            "SELECT CAST(CASE WHEN [t0].[MaybeAge] > @p0 THEN 1 ELSE 0 END AS bit) FROM [Rows] AS [t0]",
            Rows.Select(r => r.MaybeAge > N)
        );
        Check(
            "SELECT [t0].[Id] FROM [Rows] AS [t0] WHERE [t0].[Flag] = CAST(CASE WHEN [t0].[Age] > @p0 THEN 1 "
                + "ELSE 0 END AS bit)",
            Rows.Where(r => r.Flag == (r.Age > N)).Select(r => r.Id)
        );
        Check(
            "SELECT CASE WHEN [t0].[Flag] = CAST(1 AS bit) THEN [t0].[Age] ELSE @p0 END FROM [Rows] AS [t0]",
            Rows.Select(r => r.Flag ? r.Age : N)
        );
        Check("SELECT [t0].[Id] FROM [Rows] AS [t0] WHERE @p0 = CAST(1 AS bit)", Rows.Where(r => false).Select(r => r.Id));
        Check(
            "SELECT [t0].[Id] FROM [Rows] AS [t0] ORDER BY CAST(CASE WHEN [t0].[Age] > @p0 THEN 1 ELSE 0 END AS " + "bit)",
            Rows.OrderBy(r => r.Age > N).Select(r => r.Id)
        );
    }

    [Fact]
    public void Equality()
    {
        Check(
            "SELECT [t0].[Id] FROM [Rows] AS [t0] WHERE [t0].[Nick] IS NOT DISTINCT FROM [t0].[Other]",
            Rows.Where(r => r.Nick == r.Other).Select(r => r.Id)
        );
        Check(
            "SELECT [t0].[Id] FROM [Rows] AS [t0] WHERE [t0].[MaybeAge] = @p0",
            Rows.Where(r => r.MaybeAge == Maybe).Select(r => r.Id)
        );
        Check("SELECT [t0].[Id] FROM [Rows] AS [t0] WHERE [t0].[Name] = @p0", Rows.Where(r => r.Name == S).Select(r => r.Id));
        Check("SELECT [t0].[Id] FROM [Rows] AS [t0] WHERE [t0].[Code] = @p0", Rows.Where(r => r.Code == S).Select(r => r.Id));
        Check(
            "SELECT [t0].[Id] FROM [Rows] AS [t0] WHERE [t0].[Key] = CAST(@p0 COLLATE Cyrillic_General_CI_AS AS "
                + "varchar(8000)) AND [t0].[Key] = @p0",
            Rows.Where(r => r.Key == S).Select(r => r.Id)
        );
        Check(
            "SELECT [t0].[Id] FROM [Rows] AS [t0] WHERE [t0].[Key] = CAST(@p0 COLLATE Cyrillic_General_CI_AS AS "
                + "varchar(8000)) AND [t0].[Key] = @p0 OR [t0].[Age] = @p1",
            Rows.Where(r => r.Key == S || r.Age == N).Select(r => r.Id)
        );
        Check(
            "SELECT [t0].[Id] FROM [Mapped] AS [t0] WHERE [t0].[Body] = @p0",
            Context.Mapped.Where(r => r.Body == S).Select(r => r.Id)
        );
        Check("SELECT [t0].[Id] FROM [Rows] AS [t0] WHERE [t0].[Key] <> @p0", Rows.Where(r => r.Key != S).Select(r => r.Id));
        Check(
            "SELECT [t0].[Id] FROM [Rows] AS [t0] WHERE [t0].[MaybeKey] = CAST(@p0 COLLATE "
                + "Cyrillic_General_CI_AS AS varchar(8000)) AND [t0].[MaybeKey] = @p0",
            Rows.Where(r => r.MaybeKey == S).Select(r => r.Id)
        );
        Check(
            "SELECT [t0].[Id] FROM [Rows] AS [t0] WHERE [t0].[Key] LIKE @p0 ESCAPE N'\\'",
            Rows.Where(r => r.Key.StartsWith(S)).Select(r => r.Id)
        );
        Check(
            "SELECT [t0].[Id] FROM [Rows] AS [t0] WHERE [t0].[Legacy] = CAST(@p0 AS datetime)",
            Rows.Where(r => r.Legacy == Wall).Select(r => r.Id)
        );
        Check(
            "SELECT [t0].[Id] FROM [Rows] AS [t0] WHERE [t0].[Legacy] <> CAST(@p0 AS datetime)",
            Rows.Where(r => r.Legacy != Wall).Select(r => r.Id)
        );
        Check(
            "SELECT [t0].[Id] FROM [Rows] AS [t0] WHERE [t0].[Legacy] > @p0",
            Rows.Where(r => r.Legacy > Wall).Select(r => r.Id)
        );
        Check("SELECT [t0].[Id] FROM [Rows] AS [t0] WHERE [t0].[At] = @p0", Rows.Where(r => r.At == Utc).Select(r => r.Id));
        Check(
            "SELECT [t0].[Id] FROM [Rows] AS [t0] WHERE CAST(CAST([t0].[Legacy] AS date) AS datetime) = CAST(@p0 "
                + "AS datetime)",
            Rows.Where(r => r.Legacy.Date == Wall).Select(r => r.Id)
        );
        Check(
            "SELECT [t0].[Id] FROM [Rows] AS [t0] WHERE [t0].[Nick] IS NULL OR CAST(DATALENGTH(CAST([t0].[Nick] "
                + "AS nvarchar(max))) / 2 AS int) = 0",
            Rows.Where(r => string.IsNullOrEmpty(r.Nick)).Select(r => r.Id)
        );
    }

    [Fact]
    public void Lists()
    {
        int[] ages = [1, 2, 3];
        string[] keys = ["a", "b"];
        DateTime[] walls = [Wall, Wall.AddDays(1)];
        Check(
            "SELECT [t0].[Id] FROM [Rows] AS [t0] WHERE [t0].[Age] IN (@p1, @p2, @p3, @p4) AND [t0].[Id] > @p0",
            Rows.Where(r => ages.Contains(r.Age) && r.Id > N).Select(r => r.Id)
        );
        Check(
            "SELECT CAST(CASE WHEN [t0].[Age] IN (@p0, @p1, @p2, @p3) THEN 1 ELSE 0 END AS bit) FROM [Rows] AS " + "[t0]",
            Rows.Select(r => ages.Contains(r.Age))
        );
        Check(
            "SELECT [t0].[Id] FROM [Rows] AS [t0] WHERE 1 = 0",
            Rows.Where(r => Array.Empty<int>().Contains(r.Age)).Select(r => r.Id)
        );
        Check(
            "SELECT [t0].[Id] FROM [Rows] AS [t0] WHERE NOT (([t0].[Key] IN (CAST(@p0 COLLATE "
                + "Cyrillic_General_CI_AS AS varchar(8000)), CAST(@p1 COLLATE Cyrillic_General_CI_AS AS "
                + "varchar(8000))) AND [t0].[Key] IN (@p0, @p1)))",
            Rows.Where(r => !keys.Contains(r.Key)).Select(r => r.Id)
        );
        Check(
            "SELECT [t0].[Id] FROM [Rows] AS [t0] WHERE [t0].[Legacy] IN (CAST(@p0 AS datetime), CAST(@p1 AS " + "datetime))",
            Rows.Where(r => walls.Contains(r.Legacy)).Select(r => r.Id)
        );
    }

    [Fact]
    public void Paging()
    {
        int skip = 2;
        int take = 5;
        Check(
            "SELECT TOP(@p0) [t0].[Id] FROM [Rows] AS [t0] ORDER BY [t0].[Name]",
            Rows.OrderBy(r => r.Name).Take(take).Select(r => r.Id)
        );
        Check("SELECT TOP(@p0) [t0].[Id] FROM [Rows] AS [t0]", Rows.Take(take).Select(r => r.Id));
        Check(
            "SELECT [t0].[Id] FROM [Rows] AS [t0] ORDER BY [t0].[Nick] DESC OFFSET @p0 ROWS",
            Rows.OrderByDescending(r => r.Nick).Skip(skip).Select(r => r.Id)
        );
        Check(
            "SELECT [t0].[Id] FROM [Rows] AS [t0] WHERE [t0].[Flag] = CAST(1 AS bit) AND @p0 > 0 ORDER BY "
                + "[t0].[Id] OFFSET @p1 ROWS FETCH NEXT CASE WHEN @p0 > 0 THEN @p0 ELSE 1 END ROWS ONLY",
            Rows.Where(r => r.Flag).OrderBy(r => r.Id).Skip(skip).Take(take).Select(r => r.Id)
        );
        Check(
            "SELECT [t0].[Id] FROM [Rows] AS [t0] WHERE @p0 > 0 ORDER BY (SELECT 1) OFFSET @p1 ROWS FETCH NEXT "
                + "CASE WHEN @p0 > 0 THEN @p0 ELSE 1 END ROWS ONLY",
            Rows.Skip(skip).Take(take).Select(r => r.Id)
        );
        Check(
            "SELECT [d].[c0] AS [Age] FROM (SELECT DISTINCT [t0].[Age] AS [c0] FROM [Rows] AS [t0]) AS [d] WHERE "
                + "@p0 > 0 ORDER BY (SELECT 1) OFFSET @p1 ROWS FETCH NEXT CASE WHEN @p0 > 0 THEN @p0 ELSE 1 END ROWS "
                + "ONLY",
            Rows.Select(r => r.Age).Distinct().Skip(skip).Take(take)
        );
        Check(
            "SELECT [t1].[c0] FROM (SELECT TOP(@p0) [t0].[Id] AS [c0], [t0].[Age] AS [c1], [t0].[At] AS [c2], "
                + "[t0].[Cash] AS [c3], [t0].[Code] AS [c4], [t0].[Flag] AS [c5], [t0].[Key] AS [c6], [t0].[Legacy] AS "
                + "[c7], [t0].[MaybeAge] AS [c8], [t0].[MaybeKey] AS [c9], [t0].[Name] AS [c10], [t0].[Nick] AS [c11], "
                + "[t0].[Other] AS [c12], [t0].[Price] AS [c13], [t0].[Seen] AS [c14], [t0].[Tiny] AS [c15] FROM "
                + "[Rows] AS [t0] ORDER BY [t0].[Age]) AS [t1] WHERE [t1].[c5] = CAST(1 AS bit) ORDER BY [t1].[c1]",
            Rows.OrderBy(r => r.Age).Take(take).Where(r => r.Flag).Select(r => r.Id)
        );
        Check(
            "SELECT [t0].[Id] FROM [Rows] AS [t0] ORDER BY [t0].[Age]",
            Rows.OrderBy(r => r.Age).ThenBy(r => r.Age).Select(r => r.Id)
        );
        Check(
            "SELECT [t0].[Id] FROM [Rows] AS [t0] ORDER BY [t0].[Id]",
            Rows.OrderBy(r => N).ThenBy(r => r.Id).Select(r => r.Id)
        );
        Check(
            "SELECT TOP(1) [t0].[Id] FROM [Rows] AS [t0] ORDER BY [t0].[Id]",
            Rows.OrderBy(r => r.Id).Select(r => r.Id),
            TerminalOperator.First
        );
        Check(
            "SELECT [t2].[c0] FROM ((SELECT * FROM (SELECT TOP(@p0) [t0].[Id] AS [c0] FROM [Rows] AS [t0] ORDER "
                + "BY [t0].[Id]) AS [d]) UNION (SELECT [t1].[Age] AS [c0] FROM [Rows] AS [t1])) AS [t2]",
            Rows.OrderBy(r => r.Id).Take(take).Select(r => r.Id).Union(Rows.Select(r => r.Age))
        );
    }

    [Fact]
    public void Strings()
    {
        Check(
            "SELECT CAST([t0].[Name] AS nvarchar(max)) + @p0 + COALESCE([t0].[Nick], '') + @p1 FROM [Rows] AS " + "[t0]",
            Rows.Select(r => r.Name + "-" + r.Nick + S)
        );
        Check(
            "SELECT CAST(DATALENGTH(CAST([t0].[Name] AS nvarchar(max))) / 2 AS int) FROM [Rows] AS [t0]",
            Rows.Select(r => r.Name.Length)
        );
        Check(
            "SELECT [t0].[Id] FROM [Rows] AS [t0] WHERE CHARINDEX(@p0, [t0].[Name]) > CASE DATALENGTH(@p0) WHEN "
                + "0 THEN -1 ELSE 0 END",
            Rows.Where(r => r.Name.Contains(S)).Select(r => r.Id)
        );
        Check(
            "SELECT [t0].[Id] FROM [Rows] AS [t0] WHERE [t0].[Name] LIKE @p0 ESCAPE N'\\'",
            Rows.Where(r => r.Name.StartsWith(S)).Select(r => r.Id),
            pattern: @"a\[\%%"
        );
        Check(
            "SELECT [t0].[Id] FROM [Rows] AS [t0] WHERE CHARINDEX([t0].[Code], [t0].[Name]) = CASE "
                + "DATALENGTH([t0].[Code]) WHEN 0 THEN 0 ELSE 1 END",
            Rows.Where(r => r.Name.StartsWith(r.Code)).Select(r => r.Id)
        );
        Check(
            "SELECT [t0].[Id] FROM [Rows] AS [t0] WHERE CHARINDEX([t0].[Code], [t0].[Name], LEN(CAST([t0].[Name] "
                + "AS nvarchar(max)) + N'.') - LEN(CAST([t0].[Code] AS nvarchar(max)) + N'.') + 1) > CASE "
                + "DATALENGTH([t0].[Code]) WHEN 0 THEN -1 ELSE 0 END",
            Rows.Where(r => r.Name.EndsWith(r.Code)).Select(r => r.Id)
        );
#pragma warning disable CA1304, CA1311 // the expression is translated, never run
        Check(
            "SELECT LOWER([t0].[Name]), UPPER([t0].[Name]), TRIM(@p0 FROM [t0].[Name]) FROM [Rows] AS [t0]",
            Rows.Select(r => new
            {
                A = r.Name.ToLower(),
                B = r.Name.ToUpper(),
                C = r.Name.Trim(),
            })
        );
#pragma warning restore CA1304, CA1311
    }

    [Fact]
    public void Numbers()
    {
        Check("SELECT [t0].[Age] / @p0 FROM [Rows] AS [t0]", Rows.Select(r => r.Age / N));
        Check("SELECT (-[t0].[Age]) * @p0 - (-[t0].[Id]) FROM [Rows] AS [t0]", Rows.Select(r => -r.Age * N - -r.Id));
        Check("SELECT [t0].[Price] * @p0 FROM [Rows] AS [t0]", Rows.Select(r => r.Price * D));
        Check(
            "SELECT [t0].[Id] FROM [Mapped] AS [t0] WHERE CAST([t0].[Whole] AS decimal(10,0)) / "
                + "CAST([t0].[Loose] AS decimal(38,18)) > @p0",
            Context.Mapped.Where(r => r.Whole / r.Loose > D).Select(r => r.Id)
        );
        Check("SELECT [t0].[Price] * CAST([t0].[Age] AS decimal(10,0)) FROM [Rows] AS [t0]", Rows.Select(r => r.Price * r.Age));
        Check(
            "SELECT CAST([t0].[Cash] AS decimal(19,4)) * CAST([t0].[Cash] AS decimal(19,4)) FROM [Rows] AS [t0]",
            Rows.Select(r => r.Cash * r.Cash)
        );
        Check("SELECT CAST([t0].[Tiny] AS int) + [t0].[Age] FROM [Rows] AS [t0]", Rows.Select(r => r.Tiny + r.Age));
        Check(
            "SELECT CAST(COALESCE(SUM([t0].[Age]), 0) AS int) FROM [Rows] AS [t0]",
            Rows.Select(r => r.Age),
            TerminalOperator.Sum
        );
        Check("SELECT COALESCE(SUM([t0].[Price]), 0) FROM [Rows] AS [t0]", Rows.Select(r => r.Price), TerminalOperator.Sum);
        Check("SELECT AVG(CAST([t0].[Age] AS float)) FROM [Rows] AS [t0]", Rows.Select(r => r.Age), TerminalOperator.Average);
        Check("SELECT AVG([t0].[Price]) FROM [Rows] AS [t0]", Rows.Select(r => r.Price), TerminalOperator.Average);
        Check(
            "SELECT AVG(CAST([t0].[Cash] AS decimal(19,4))) FROM [Rows] AS [t0]",
            Rows.Select(r => r.Cash),
            TerminalOperator.Average
        );
        Check(
            "SELECT COALESCE(SUM(CAST([t0].[Whole] AS decimal(10,0))), 0) FROM [Mapped] AS [t0]",
            Context.Mapped.Select(r => r.Whole),
            TerminalOperator.Sum
        );
        Check(
            "SELECT COALESCE(SUM(CAST([t0].[Loose] AS decimal(38,18))), 0) FROM [Mapped] AS [t0]",
            Context.Mapped.Select(r => r.Loose),
            TerminalOperator.Sum
        );
        Check(
            "SELECT COALESCE(SUM([t1].[c0]), 0) FROM (SELECT DISTINCT CASE WHEN [t0].[Flag] = CAST(1 AS bit) THEN "
                + "CAST([t0].[Cash] AS decimal(19,4)) ELSE CAST([t0].[Cash] AS decimal(19,4)) * @p0 END AS [c0] FROM [Rows] "
                + "AS [t0]) AS [t1]",
            Rows.Select(r => r.Flag ? r.Cash : r.Cash * D).Distinct(),
            TerminalOperator.Sum
        );
        Check(
            "SELECT AVG([t1].[c0]) FROM (SELECT DISTINCT COALESCE(CAST([t0].[MaybeWhole] AS decimal(10,0)), @p0) AS [c0] "
                + "FROM [Mapped] AS [t0]) AS [t1]",
            Context.Mapped.Select(r => r.MaybeWhole ?? D).Distinct(),
            TerminalOperator.Average
        );
        Check(
            "SELECT COUNT_BIG(*) FROM [Rows] AS [t0] WHERE [t0].[Flag] = CAST(1 AS bit)",
            Rows.Where(r => r.Flag),
            TerminalOperator.Count
        );
        Check(
            "SELECT COUNT_BIG(*) FROM [Rows] AS [t0] WHERE [t0].[Flag] = CAST(1 AS bit)",
            Rows.Where(r => r.Flag),
            TerminalOperator.LongCount
        );
    }

    [Fact]
    public void Dates()
    {
        Check(
            "SELECT DATEPART(year, [t0].[At]), DATEPART(month, [t0].[At]), DATEPART(day, [t0].[At]), "
                + "DATEPART(dayofyear, [t0].[At]), ((DATEPART(weekday, [t0].[At]) + @@DATEFIRST - 1) % 7), "
                + "DATEPART(hour, [t0].[At]), DATEPART(minute, [t0].[At]), DATEPART(second, [t0].[At]), "
                + "CAST(CAST([t0].[At] AS date) AS datetime2(7)) FROM [Rows] AS [t0]",
            Rows.Select(r => new
            {
                r.At.Year,
                r.At.Month,
                r.At.Day,
                r.At.DayOfYear,
                r.At.DayOfWeek,
                r.At.Hour,
                r.At.Minute,
                r.At.Second,
                r.At.Date,
            })
        );
        Check(
            "SELECT DATEPART(hour, [t0].[Seen]), CAST(CAST(CAST([t0].[Seen] AS date) AS datetime2(7)) AS date) FROM [Rows] "
                + "AS [t0]",
            Rows.Select(r => new { r.Seen.Hour, r.Seen.Date })
        );
        Check("SELECT CAST(CAST([t0].[Legacy] AS date) AS datetime) FROM [Rows] AS [t0]", Rows.Select(r => r.Legacy.Date));
        Check("SELECT CAST([t0].[At] AS date) FROM [Rows] AS [t0]", Rows.Select(r => DateOnly.FromDateTime(r.At)));
    }

    [Fact]
    public void A_date_beside_another_value_takes_its_type()
    {
        const string Date = "CAST(CAST([t0].[Seen] AS date) AS datetime2(7))";
        const string Flag = "[t0].[Flag] = CAST(1 AS bit)";
        Check(
            $"SELECT CASE WHEN {Flag} THEN CAST({Date} AS datetime2(7)) ELSE [t0].[At] END FROM [Rows] AS [t0]",
            Rows.Select(r => r.Flag ? r.Seen.Date : r.At)
        );
        Check(
            $"SELECT CASE WHEN {Flag} THEN [t0].[At] ELSE CAST({Date} AS datetime2(7)) END FROM [Rows] AS [t0]",
            Rows.Select(r => r.Flag ? r.At : r.Seen.Date)
        );
        Check(
            $"SELECT CASE WHEN {Flag} THEN CAST({Date} AS datetime) ELSE [t0].[Legacy] END FROM [Rows] AS [t0]",
            Rows.Select(r => r.Flag ? r.Seen.Date : r.Legacy)
        );
        Check(
            $"SELECT CASE WHEN {Flag} THEN CAST({Date} AS datetime2(7)) ELSE @p0 END FROM [Rows] AS [t0]",
            Rows.Select(r => r.Flag ? r.Seen.Date : Utc)
        );
        Check(
            $"SELECT CASE WHEN {Flag} THEN CAST({Date} AS datetime2(7)) ELSE @p0 END FROM [Rows] AS [t0]",
            Rows.Select(r => r.Flag ? r.Seen.Date : Wall)
        );
        Check(
            $"SELECT DISTINCT [t1].[c0] FROM (SELECT TOP(@p0) CASE WHEN {Flag} THEN CAST({Date} AS datetime2(7)) ELSE "
                + "[t0].[At] END AS [c0] FROM [Rows] AS [t0]) AS [t1]",
            Rows.Select(r => r.Flag ? r.Seen.Date : r.At).Take(N).Distinct()
        );
        Check(
            $"SELECT CASE WHEN {Flag} THEN CAST({Date} AS date) ELSE CAST({Date} AS date) END FROM [Rows] AS [t0]",
            Rows.Select(r => r.Flag ? r.Seen.Date : r.Seen.Date)
        );
        Check(
            $"SELECT DISTINCT CAST([t1].[c0] AS date) AS [c0] FROM (SELECT TOP(@p0) CASE WHEN {Flag} THEN {Date} ELSE @p1 END AS "
                + "[c0] FROM [Rows] AS [t0]) AS [t1]",
            Rows.Select(r => r.Flag ? (DateTime?)r.Seen.Date : null).Take(N).Distinct()
        );
    }

    [Fact]
    public void A_subquery_with_a_default_is_read_once()
    {
        const string Others = " FROM [Rows] AS [t1] WHERE [t1].[Age] = [t0].[Id])";
        Check(
            "SELECT ISNULL((SELECT TOP(1) [t1].[Age]" + Others + ", 0) FROM [Rows] AS [t0]",
            Rows.Select(r => Context.Rows.Where(o => o.Age == r.Id).Select(o => o.Age).FirstOrDefault())
        );
        Check(
            "SELECT ISNULL((SELECT TOP(1) [t1].[Flag]" + Others + ", CAST(0 AS bit)) FROM [Rows] AS [t0]",
            Rows.Select(r => Context.Rows.Where(o => o.Age == r.Id).Select(o => o.Flag).FirstOrDefault())
        );
        Check(
            "SELECT [t0].[Id] FROM [Rows] AS [t0] WHERE ISNULL((SELECT TOP(1) [t1].[Age]" + Others + ", 0) > @p0",
            Rows.Where(r => Context.Rows.Where(o => o.Age == r.Id).Select(o => o.Age).FirstOrDefault() > N).Select(r => r.Id)
        );
        Check(
            "SELECT ISNULL(CAST((SELECT TOP(1) [t1].[Loose] FROM [Mapped] AS [t1] WHERE [t1].[Id] = [t0].[Id]) AS "
                + "decimal(38,18)), 0) FROM [Rows] AS [t0]",
            Rows.Select(r => Context.Mapped.Where(o => o.Id == r.Id).Select(o => o.Loose).FirstOrDefault())
        );
    }

    [Fact]
    public void Groups_and_subqueries()
    {
        Check(
            "SELECT [t0].[Age], COALESCE(SUM([t0].[Price]), 0) FROM [Rows] AS [t0] GROUP BY [t0].[Age] HAVING "
                + "CAST(COUNT_BIG(*) AS int) > @p0 ORDER BY [t0].[Age]",
            Rows.GroupBy(r => r.Age)
                .Where(g => g.Count() > N)
                .OrderBy(g => g.Key)
                .Select(g => new { g.Key, Sum = g.Sum(r => r.Price) })
        );
        Check(
            "SELECT CAST(COUNT_BIG(*) AS int) FROM (SELECT [t0].[Id] AS [c0], [t0].[Age] AS [c1], [t0].[At] AS "
                + "[c2], [t0].[Cash] AS [c3], [t0].[Code] AS [c4], [t0].[Flag] AS [c5], [t0].[Key] AS [c6], "
                + "[t0].[Legacy] AS [c7], [t0].[MaybeAge] AS [c8], [t0].[MaybeKey] AS [c9], [t0].[Name] AS [c10], "
                + "[t0].[Nick] AS [c11], [t0].[Other] AS [c12], [t0].[Price] AS [c13], [t0].[Seen] AS [c14], "
                + "[t0].[Tiny] AS [c15], @p0 AS [c16] FROM [Rows] AS [t0]) AS [t1] GROUP BY [t1].[c16]",
            Rows.GroupBy(r => N).Select(g => g.Count())
        );
        Check(
            "SELECT ((DATEPART(weekday, [t0].[At]) + @@DATEFIRST - 1) % 7), CAST(COUNT_BIG(*) AS int) FROM "
                + "[Rows] AS [t0] GROUP BY ((DATEPART(weekday, [t0].[At]) + @@DATEFIRST - 1) % 7)",
            Rows.GroupBy(r => r.At.DayOfWeek).Select(g => new { g.Key, Count = g.Count() })
        );
        Check(
            "SELECT [t1].[c1] FROM (SELECT [t0].[Age] AS [c0], CAST(COALESCE(SUM([t3].[c0]), 0) AS int) AS [c1] "
                + "FROM [Rows] AS [t0] CROSS APPLY (SELECT (SELECT CAST(COUNT_BIG(*) AS int) FROM [Rows] AS [t2] WHERE "
                + "[t2].[Age] = [t0].[Id]) AS [c0]) AS [t3] GROUP BY [t0].[Age]) AS [t1]",
            Rows.GroupBy(r => r.Age).Select(g => g.Sum(r => Context.Rows.Count(o => o.Age == r.Id)))
        );
        Check(
            "SELECT [t0].[Id] FROM [Rows] AS [t0] WHERE EXISTS (SELECT 1 FROM [Rows] AS [t1] WHERE [t1].[Age] = " + "[t0].[Id])",
            Rows.Where(r => Context.Rows.Any(o => o.Age == r.Id)).Select(r => r.Id)
        );
        Check(
            "SELECT CAST(CASE WHEN EXISTS (SELECT 1 FROM [Rows] AS [t1] WHERE [t1].[Age] = [t0].[Id]) THEN 1 "
                + "ELSE 0 END AS bit) FROM [Rows] AS [t0]",
            Rows.Select(r => Context.Rows.Any(o => o.Age == r.Id))
        );
        Check(
            "SELECT [t2].[c0] FROM ((SELECT [t0].[Name] AS [c0] FROM [Rows] AS [t0]) UNION (SELECT [t1].[Nick] "
                + "AS [c0] FROM [Rows] AS [t1])) AS [t2]",
            Rows.Select(r => r.Name).Union(Rows.Select(r => r.Nick!))
        );
    }

    private static void Check(
        string expected,
        IQueryable query,
        TerminalOperator terminal = TerminalOperator.ToList,
        string? pattern = null
    )
    {
        (string sql, IReadOnlyList<object?> values) = Assert.Single(
            Context.QueryProvider.StatementsForTest(query.Expression, terminal)
        );
        Assert.Equal(expected, sql);
        if (pattern is not null)
            Assert.Equal(pattern, Assert.Single(values));
    }
}

public sealed class SqlServerRow
{
    public int Id { get; set; }

    public int Age { get; set; }

    public int? MaybeAge { get; set; }

    public short Tiny { get; set; }

    public bool Flag { get; set; }

    public string Name { get; set; } = "";

    public string? Nick { get; set; }

    public string? Other { get; set; }

    public string Code { get; set; } = "";

    public string Key { get; set; } = "";

    public string? MaybeKey { get; set; }

    public decimal Price { get; set; }

    public decimal Cash { get; set; }

    public DateTime At { get; set; }

    public DateTime Legacy { get; set; }

    public DateTimeOffset Seen { get; set; }
}

// Store types that are not their property's own.
public sealed class SqlServerMapped
{
    public int Id { get; set; }

    public decimal Whole { get; set; }

    public decimal? MaybeWhole { get; set; }

    public decimal Loose { get; set; }

    public string Body { get; set; } = "";
}

public sealed class SqlServerExpressionContext(DbContextOptions options) : DbContext(options)
{
    public DbSet<SqlServerRow> Rows => Set<SqlServerRow>();

    public DbSet<SqlServerMapped> Mapped => Set<SqlServerMapped>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SqlServerMapped>(mapped =>
        {
            mapped.Property(m => m.Whole).HasColumnType("int");
            mapped.Property(m => m.MaybeWhole).HasColumnType("int");
            mapped.Property(m => m.Loose).HasColumnType("float");
            mapped.Property(m => m.Body).HasColumnType("varchar(max)").UseCollation("Cyrillic_General_CI_AS");
        });
        modelBuilder.Entity<SqlServerRow>(row =>
        {
            row.Property(r => r.Tiny).HasColumnType("tinyint");
            row.Property(r => r.Code).HasColumnType("varchar(20)");
            row.Property(r => r.Key).HasColumnType("varchar(20)").UseCollation("Cyrillic_General_CI_AS");
            row.Property(r => r.MaybeKey).HasColumnType("varchar(20)").UseCollation("Cyrillic_General_CI_AS");
            row.Property(r => r.Cash).HasColumnType("money");
            row.Property(r => r.Legacy).HasColumnType("datetime");
        });
    }
}

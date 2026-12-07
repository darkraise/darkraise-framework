using System.Linq.Expressions;
using Darkraise.Data;
using Darkraise.Data.Query;
using Darkraise.Data.Testing.Query;
using Led = Darkraise.Data.Testing.Model.Grouping;

namespace Darkraise.Tests.Data.Query;

public sealed class DateMemberGoldenTests
{
    private const string From = " FROM \"Order\" AS \"t0\"";

    private const string PlacedOn = "\"t0\".\"PlacedOn\" AT TIME ZONE 'UTC'";

    private const string Stamped = "\"t0\".\"Stamped\" AT TIME ZONE 'UTC'";

    private const string LocalStamp = "\"t0\".\"LocalStamp\"";

    private const string Day = "\"t0\".\"Day\"";

    private const string At = "\"t0\".\"At\"";

    private static readonly Dictionary<string, (LambdaExpression Selector, string Sql)> MemberCases = BuildMemberCases();

    public static TheoryData<string> MemberNames => [.. MemberCases.Keys];

    [Theory]
    [MemberData(nameof(MemberNames))]
    public void Members(string name)
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        (LambdaExpression selector, string sql) = MemberCases[name];
        Expression select = Expression.Call(
            typeof(Queryable),
            nameof(Queryable.Select),
            [typeof(Led.Order), selector.ReturnType],
            ((IQueryable)ledger.Orders).Expression,
            Expression.Quote(selector)
        );

        (string generated, IReadOnlyList<object?> values) = ledger.QueryProvider.TranslateForTest(
            select,
            TerminalOperator.ToList
        );

        Assert.Equal("SELECT " + sql + From, generated);
        Assert.Empty(values);
    }

    [Fact]
    public void Date_compared_with_a_value()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        DateTime utc = new(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc);
        DateTime unspecified = new(2026, 12, 7);

        (string sql, IReadOnlyList<object?> values) = ledger.QueryProvider.TranslateForTest(
            ledger.Orders.Where(o => o.PlacedOn.Date == utc).Expression,
            TerminalOperator.Count
        );
        Assert.Equal("SELECT COUNT(*)" + From + " WHERE date_trunc('day', \"t0\".\"PlacedOn\", 'UTC') = $1", sql);
        Assert.Equal([utc], values);

        (string local, IReadOnlyList<object?> localValues) = ledger.QueryProvider.TranslateForTest(
            ledger.Orders.Where(o => o.LocalStamp.Date == unspecified).Expression,
            TerminalOperator.Count
        );
        Assert.Equal("SELECT COUNT(*)" + From + " WHERE date_trunc('day', \"t0\".\"LocalStamp\") = $1", local);
        Assert.Equal([unspecified], localValues);

        Assert.Throws<ArgumentException>(() =>
            ledger.QueryProvider.Executor.Prepare<Led.Order, int>(
                ledger.Orders.Where(o => o.PlacedOn.Date == unspecified).Expression,
                TerminalOperator.Count,
                out _
            )
        );
        Assert.Throws<ArgumentException>(() =>
            ledger.QueryProvider.Executor.Prepare<Led.Order, int>(
                ledger.Orders.Where(o => o.LocalStamp.Date == utc).Expression,
                TerminalOperator.Count,
                out _
            )
        );
        Assert.Throws<ArgumentException>(() =>
            ledger.QueryProvider.Executor.Prepare<Led.Order, int>(
                ledger.Orders.Where(o => o.Stamped.Date == utc).Expression,
                TerminalOperator.Count,
                out _
            )
        );
    }

    [Fact]
    public void Refused_members()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        Expression[] refused =
        [
            ledger.Orders.Select(o => o.PlacedOn.AddDays(1)).Expression,
            ledger.Orders.Select(o => o.PlacedOn.Millisecond).Expression,
            ledger.Orders.Select(o => o.PlacedOn.Ticks).Expression,
            ledger.Orders.Select(o => o.PlacedOn.TimeOfDay).Expression,
        ];
        foreach (Expression tree in refused)
        {
            // A translation that throws caches no text, so the second attempt translates, and throws, again.
            for (int attempt = 0; attempt < 2; attempt++)
            {
                NotSupportedException refusal = Assert.Throws<NotSupportedException>(() =>
                    ledger.QueryProvider.Executor.Prepare<Led.Order, object>(tree, TerminalOperator.ToList, out _)
                );
                Assert.StartsWith("o.PlacedOn.", refusal.Message, StringComparison.Ordinal);
                Assert.EndsWith(": the expression cannot be translated to SQL.", refusal.Message, StringComparison.Ordinal);
            }
        }

        IQueryable<DayOfWeek> days = ledger.Orders.Select(o => o.PlacedOn.DayOfWeek);
        ShapeKey key = ShapeKey.Capture(days.Expression, TerminalOperator.ToList);
        Assert.True(key.TryMatch(days.Expression, TerminalOperator.ToList, out object?[] slots));
        TranslatedQuery translated = QueryTranslator.Translate(
            key,
            NullPattern.Of(key.Slots, slots),
            ledger.GetModel(),
            ledger.GetRowTypes(),
            ledger.Options.Provider!.Dialect,
            sensitive: false
        );
        Assert.Equal(typeof(DayOfWeek), Assert.IsType<ScalarProjection>(translated.Projection).ResultType);
    }

    private static Dictionary<string, (LambdaExpression, string)> BuildMemberCases()
    {
        Dictionary<string, (LambdaExpression, string)> cases = new()
        {
            ["PlacedOn.Date"] = (Lambda(o => o.PlacedOn.Date), "date_trunc('day', \"t0\".\"PlacedOn\", 'UTC')"),
            ["LocalStamp.Date"] = (Lambda(o => o.LocalStamp.Date), "date_trunc('day', \"t0\".\"LocalStamp\")"),
            ["Stamped.Date"] = (Lambda(o => o.Stamped.Date), "date_trunc('day', " + Stamped + ")"),
            ["FromDateTime(PlacedOn)"] = (Lambda(o => DateOnly.FromDateTime(o.PlacedOn)), "(" + PlacedOn + ")::date"),
            ["FromDateTime(LocalStamp)"] = (Lambda(o => DateOnly.FromDateTime(o.LocalStamp)), LocalStamp + "::date"),
            ["PlacedOn nullable .Value.Year"] = (
                Lambda(o => ((DateTime?)o.PlacedOn).Value.Year),
                "EXTRACT(YEAR FROM " + PlacedOn + ")::integer"
            ),
        };
        (string Member, string Field)[] fields =
        [
            ("Year", "YEAR"),
            ("Month", "MONTH"),
            ("Day", "DAY"),
            ("DayOfYear", "DOY"),
            ("DayOfWeek", "DOW"),
            ("Hour", "HOUR"),
            ("Minute", "MINUTE"),
        ];
        foreach ((string member, string field) in fields)
        {
            cases["PlacedOn." + member] = (Member(o => o.PlacedOn, member), Part(field, PlacedOn));
            cases["LocalStamp." + member] = (Member(o => o.LocalStamp, member), Part(field, LocalStamp));
            cases["Stamped." + member] = (Member(o => o.Stamped, member), Part(field, Stamped));
            if (member is "Hour" or "Minute")
                cases["At." + member] = (Member(o => o.At, member), Part(field, At));
            else
                cases["Day." + member] = (Member(o => o.Day, member), Part(field, Day));
        }
        cases["PlacedOn.Second"] = (Member(o => o.PlacedOn, "Second"), Second(PlacedOn));
        cases["LocalStamp.Second"] = (Member(o => o.LocalStamp, "Second"), Second(LocalStamp));
        cases["Stamped.Second"] = (Member(o => o.Stamped, "Second"), Second(Stamped));
        cases["At.Second"] = (Member(o => o.At, "Second"), Second(At));
        return cases;
    }

    private static Expression<Func<Led.Order, T>> Lambda<T>(Expression<Func<Led.Order, T>> selector) => selector;

    // o => column.Member, built from the column's lambda so every row reads the member its name says.
    private static LambdaExpression Member<T>(Expression<Func<Led.Order, T>> column, string member) =>
        Expression.Lambda(Expression.PropertyOrField(column.Body, member), column.Parameters);

    private static string Part(string field, string operand) => $"EXTRACT({field} FROM {operand})::integer";

    private static string Second(string operand) => $"EXTRACT(SECOND FROM date_trunc('second', {operand}))::integer";
}

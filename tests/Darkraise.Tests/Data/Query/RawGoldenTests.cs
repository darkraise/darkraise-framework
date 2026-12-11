using System.Linq.Expressions;
using Darkraise.Data;
using Darkraise.Data.Providers.Postgres;
using Darkraise.Data.Query;
using Darkraise.Data.Testing.Query;
using Darkraise.Tests.Data.Saving.Fakes;

namespace Darkraise.Tests.Data.Query;

public sealed class RawGoldenTests
{
    private const string Raw = "(SELECT * FROM \"Patrons\" WHERE \"Age\" > $1) AS \"t0\"";

    private static readonly string Entity = OperatorGoldenTests.Entity;

    [Fact]
    public void Uncomposed_is_text_alone()
    {
        using QueryShop shop = QueryShop.Offline();
        int y = 30;

        (string repeated, IReadOnlyList<object?> repeatedValues) = Sql(
            shop,
            shop.Patrons.FromSqlRaw("SELECT * FROM \"Patrons\" WHERE \"Age\" > {0} AND \"Age\" < {0} + 10", y)
        );
        (string interpolated, IReadOnlyList<object?> interpolatedValues) = Sql(
            shop,
            shop.Patrons.FromSql($"SELECT * FROM \"Patrons\" WHERE \"Age\" > {y} AND \"Name\" = {"Ada"}").AsNoTracking()
        );
        (string scalar, IReadOnlyList<object?> scalarValues) = Sql(
            shop,
            shop.Database.SqlQuery<int>($"SELECT \"Age\" AS \"Value\" FROM \"Patrons\" WHERE '{{x}}' <> {"y"}")
        );

        Assert.Equal("SELECT * FROM \"Patrons\" WHERE \"Age\" > $1 AND \"Age\" < $1 + 10", repeated);
        Assert.Equal([30], repeatedValues);
        Assert.Equal("SELECT * FROM \"Patrons\" WHERE \"Age\" > $1 AND \"Name\" = $2", interpolated);
        Assert.Equal([30, "Ada"], interpolatedValues);
        Assert.Equal("SELECT \"Age\" AS \"Value\" FROM \"Patrons\" WHERE '{x}' <> $1", scalar);
        Assert.Equal(["y"], scalarValues);
    }

    [Theory]
    [InlineData("where")]
    [InlineData("order-skip-take")]
    [InlineData("select")]
    [InlineData("first")]
    [InlineData("count")]
    [InlineData("any")]
    [InlineData("scalar-where")]
    public void Composed_wraps(string name)
    {
        using QueryShop shop = QueryShop.Offline();
        int y = 30;
        int m = 50;
        IQueryable<Patron> raw = shop.Patrons.FromSql($"SELECT * FROM \"Patrons\" WHERE \"Age\" > {y}");
        (IQueryable Query, TerminalOperator Terminal, string Sql, object?[] Values) row = name switch
        {
            "where" => (
                raw.Where(p => p.Age < m),
                TerminalOperator.ToList,
                $"SELECT {Entity} FROM {Raw} WHERE \"t0\".\"Age\" < $2",
                new object?[] { 30, 50 }
            ),
            "order-skip-take" => (
                raw.OrderBy(p => p.Id).Skip(1).Take(2),
                TerminalOperator.ToList,
                $"SELECT {Entity} FROM {Raw} ORDER BY \"t0\".\"Id\" LIMIT $2 OFFSET $3",
                new object?[] { 30, 2L, 1L }
            ),
            "select" => (
                raw.Select(p => p.Age),
                TerminalOperator.ToList,
                $"SELECT \"t0\".\"Age\" FROM {Raw}",
                new object?[] { 30 }
            ),
            "first" => (raw, TerminalOperator.First, $"SELECT {Entity} FROM {Raw} LIMIT 1", new object?[] { 30 }),
            "count" => (raw, TerminalOperator.Count, $"SELECT COUNT(*) FROM {Raw}", new object?[] { 30 }),
            "any" => (raw, TerminalOperator.Any, $"SELECT EXISTS (SELECT 1 FROM {Raw})", new object?[] { 30 }),
            _ => (
                shop.Database.SqlQuery<int>($"SELECT \"Age\" AS \"Value\" FROM \"Patrons\" WHERE \"Age\" > {y}")
                    .Where(v => v < m),
                TerminalOperator.ToList,
                "SELECT \"t0\".\"Value\" FROM (SELECT \"Age\" AS \"Value\" FROM \"Patrons\" WHERE \"Age\" > $1) AS \"t0\" WHERE \"t0\".\"Value\" < $2",
                new object?[] { 30, 50 }
            ),
        };

        (string actual, IReadOnlyList<object?> written) = shop.QueryProvider.TranslateForTest(row.Query.Expression, row.Terminal);

        Assert.Equal(row.Sql, actual);
        Assert.Equal(row.Values, written);
    }

    [Fact]
    public void Raw_hole_has_no_cast()
    {
        using QueryShop shop = QueryShop.Offline();
        int low = 1;
        int high = 9;

        (string sql, _) = Sql(
            shop,
            shop.Patrons.FromSql($"SELECT * FROM \"Patrons\" WHERE \"Units\" > {low}").Where(p => p.Units < high)
        );

        Assert.StartsWith($"SELECT {Entity} FROM (SELECT * FROM \"Patrons\" WHERE \"Units\" > $1) AS \"t0\" WHERE ", sql);
        Assert.EndsWith("\"t0\".\"Units\" < $2::numeric", sql);
    }

    [Fact]
    public void Paging_warning_names_T()
    {
        using QueryShop shop = QueryShop.Offline();
        Expression tree = shop.Database.SqlQuery<int>($"SELECT 1 AS \"Value\"").Take(1).Expression;
        ShapeKey key = ShapeKey.Capture(tree, TerminalOperator.ToList);
        Assert.True(key.TryMatch(tree, TerminalOperator.ToList, out object?[] values));

        TranslatedQuery translated = QueryTranslator.Translate(
            key,
            NullPattern.Of(key.Slots, values),
            shop.GetModel(),
            shop.GetRowTypes(),
            PostgresSqlDialect.Instance,
            sensitive: false
        );

        Assert.Equal(
            "Take without OrderBy in a query of Int32: which rows it returns is not determined.",
            translated.PagingWarning
        );
        Assert.True(translated.Composed);
    }

    [Theory]
    [InlineData("List<int>")]
    [InlineData("Local DateTime")]
    public async Task Hole_refusals_before_rent(string name)
    {
        var source = new ScriptedSource();
        await using QueryShop shop = new(
            new DbContextOptionsBuilder<QueryShop>().UseProvider(new ScriptedProvider(source)).Options
        );

        if (name == "List<int>")
        {
            IQueryable<Patron> query = shop.Patrons.FromSqlRaw(
                "SELECT * FROM \"Patrons\" WHERE \"Id\" = ANY({0})",
                new List<int> { 1 }
            );
            NotSupportedException error = await Assert.ThrowsAsync<NotSupportedException>(() =>
                query.ToListAsync(TestContext.Current.CancellationToken)
            );
            Assert.Equal(
                "Hole 0 of the SQL text is a List<Int32>, which is not a supported parameter type; pass a scalar, an enum or an array of them (a List<T> as .ToArray()).",
                error.Message
            );
        }
        else
        {
            IQueryable<Patron> query = shop.Patrons.FromSql($"SELECT * FROM \"Patrons\" WHERE \"Created\" > {DateTime.Now}");
            ArgumentException error = await Assert.ThrowsAsync<ArgumentException>(() =>
                query.ToListAsync(TestContext.Current.CancellationToken)
            );
            Assert.Equal(
                "Hole 0 of the SQL text: a DateTime of Kind Local cannot be sent; convert it with ToUniversalTime() or give it Kind Unspecified.",
                error.Message
            );
        }

        Assert.Equal(0, source.Rented);
    }

    private static (string Sql, IReadOnlyList<object?> Values) Sql<T>(QueryShop shop, IQueryable<T> query) =>
        shop.QueryProvider.TranslateForTest(query.Expression, TerminalOperator.ToList);
}

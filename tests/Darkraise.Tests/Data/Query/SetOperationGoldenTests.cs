using System.Linq.Expressions;
using Darkraise.Data;
using Darkraise.Data.Providers.Postgres;
using Darkraise.Data.Query;
using Darkraise.Data.Testing.Query;
using Led = Darkraise.Data.Testing.Model.Grouping;

namespace Darkraise.Tests.Data.Query;

public sealed class SetOperationGoldenTests
{
    private const string Offline = "Host=localhost;Username=none;Database=none";

    private const string Names = "(SELECT \"t0\".\"Name\" AS \"c0\" FROM \"Customer\" AS \"t0\")";

    private const string Above = "(SELECT \"t1\".\"Name\" AS \"c0\" FROM \"Customer\" AS \"t1\" WHERE \"t1\".\"MinTotal\" > $1)";

    public sealed class Named
    {
        public int Id { get; set; }

        public string Name { get; set; } = "";
    }

    public sealed class Shelf
    {
        public int Id { get; set; }

        public string Code { get; set; } = "";

        public string Label { get; set; } = "";

        public Led.OrderStatus Text { get; set; }

        public Led.OrderStatus Number { get; set; }
    }

    public sealed class ShelfContext(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Shelf>().Property(s => s.Code).HasColumnType("varchar(20)");
            modelBuilder.Entity<Shelf>().Property(s => s.Text).HasConversion<string>();
        }
    }

    [Fact]
    public void Operations()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        decimal m = 100m;
        IQueryable<string> names = ledger.Customers.Select(c => c.Name);
        IQueryable<string> above = ledger.Customers.Where(c => c.MinTotal > m).Select(c => c.Name);

        foreach (
            (string keyword, IQueryable<string> query) in new[]
            {
                ("UNION", names.Union(above)),
                ("UNION ALL", names.Concat(above)),
                ("INTERSECT", names.Intersect(above)),
                ("EXCEPT", names.Except(above)),
            }
        )
        {
            Writes(
                ("SELECT \"t2\".\"c0\" FROM (" + Names + " " + keyword + " " + Above + ") AS \"t2\"", [100m]),
                Statement(ledger, query)
            );
        }

        IQueryable<Led.Customer> entities = ledger.Customers.Where(c => c.MinTotal > m).Union(ledger.Customers);
        Writes(
            (
                "SELECT \"t2\".\"c0\", \"t2\".\"c1\", \"t2\".\"c2\" FROM ((SELECT \"t0\".\"Id\" AS \"c0\", \"t0\".\"MinTotal\" AS \"c1\","
                    + " \"t0\".\"Name\" AS \"c2\" FROM \"Customer\" AS \"t0\" WHERE \"t0\".\"MinTotal\" > $1) UNION (SELECT \"t1\".\"Id\" AS \"c0\","
                    + " \"t1\".\"MinTotal\" AS \"c1\", \"t1\".\"Name\" AS \"c2\" FROM \"Customer\" AS \"t1\")) AS \"t2\"",
                [100m]
            ),
            Statement(ledger, entities)
        );
        Assert.IsType<EntityProjection>(Translate(ledger, entities.Expression).Projection);

        Writes(
            (
                "SELECT \"t2\".\"c0\", \"t2\".\"c1\" FROM ((SELECT \"t0\".\"Id\" AS \"c0\", \"t0\".\"Name\" AS \"c1\" FROM \"Customer\" AS \"t0\")"
                    + " UNION (SELECT \"t1\".\"Id\" AS \"c0\", \"t1\".\"Note\" AS \"c1\" FROM \"Order\" AS \"t1\")) AS \"t2\"",
                []
            ),
            Statement(
                ledger,
                ledger.Customers.Select(c => new { c.Id, c.Name }).Union(ledger.Orders.Select(o => new { o.Id, Name = o.Note! }))
            )
        );
        Writes(
            (
                "SELECT \"t2\".\"c0\", \"t2\".\"c1\" FROM ((SELECT \"t0\".\"Id\" AS \"c0\", \"t0\".\"Name\" AS \"c1\" FROM \"Customer\" AS \"t0\")"
                    + " UNION (SELECT \"t1\".\"Id\" AS \"c0\", \"t1\".\"Name\" AS \"c1\" FROM \"Customer\" AS \"t1\")) AS \"t2\"",
                []
            ),
            Statement(
                ledger,
                ledger
                    .Customers.Select(c => new Named { Id = c.Id, Name = c.Name })
                    .Union(ledger.Customers.Select(c => new Named { Name = c.Name, Id = c.Id }))
            )
        );
    }

    [Fact]
    public void Operands()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        int n = 3;
        string skipped = "Ann";
        int k = 5;
        IQueryable<string> paged = ledger.Customers.OrderBy(c => c.Name).Take(n).Select(c => c.Name);
        IQueryable<string> ordered = ledger.Customers.OrderBy(c => c.Name).Select(c => c.Name);
        const string Set =
            "((SELECT \"t0\".\"Name\" AS \"c0\" FROM \"Customer\" AS \"t0\" ORDER BY \"t0\".\"Name\" LIMIT $1)"
            + " UNION (SELECT \"t1\".\"Name\" AS \"c0\" FROM \"Customer\" AS \"t1\")) AS \"t2\"";

        Writes(("SELECT \"t2\".\"c0\" FROM " + Set, [3L]), Statement(ledger, paged.Union(ordered)));
        Writes(
            ("SELECT \"t2\".\"c0\" FROM " + Set + " WHERE \"t2\".\"c0\" <> $2 ORDER BY \"t2\".\"c0\" LIMIT $3", [3L, "Ann", 5L]),
            Statement(ledger, paged.Union(ordered).Where(x => x != skipped).OrderBy(x => x).Take(k))
        );
        Writes(("SELECT COUNT(*) FROM " + Set, [3L]), Statement(ledger, paged.Union(ordered), TerminalOperator.Count));

        Writes(
            (
                "SELECT \"t2\".\"c0\" FROM ((SELECT \"t0\".\"CustomerId\" AS \"c0\" FROM \"Order\" AS \"t0\" GROUP BY \"t0\".\"CustomerId\")"
                    + " UNION (SELECT \"t1\".\"CustomerId\" AS \"c0\" FROM \"Order\" AS \"t1\")) AS \"t2\"",
                []
            ),
            Statement(
                ledger,
                ledger.Orders.GroupBy(o => o.CustomerId).Select(g => g.Key).Union(ledger.Orders.Select(o => o.CustomerId))
            )
        );

        using var shelves = new ShelfContext(new DbContextOptionsBuilder<ShelfContext>().UsePostgres(Offline).Options);
        Writes(
            (
                "SELECT \"t2\".\"c0\" FROM ((SELECT \"t0\".\"Code\"::text AS \"c0\" FROM \"Shelf\" AS \"t0\")"
                    + " UNION (SELECT \"t1\".\"Label\"::text AS \"c0\" FROM \"Shelf\" AS \"t1\")) AS \"t2\"",
                []
            ),
            Statement(shelves, shelves.Set<Shelf>().Select(s => s.Code).Union(shelves.Set<Shelf>().Select(s => s.Label)))
        );

        Writes(
            (
                "SELECT (SELECT COUNT(*)::integer FROM ((SELECT \"t1\".\"Total\" AS \"c0\" FROM \"Order\" AS \"t1\""
                    + " WHERE \"t1\".\"CustomerId\" = \"t0\".\"Id\") UNION (SELECT \"t0\".\"MinTotal\" AS \"c0\" FROM \"Order\" AS \"t2\""
                    + " WHERE \"t2\".\"CustomerId\" = \"t0\".\"Id\")) AS \"t3\") FROM \"Customer\" AS \"t0\"",
                []
            ),
            Statement(
                ledger,
                ledger.Customers.Select(c => c.Orders.Select(o => o.Total).Union(c.Orders.Select(o => c.MinTotal)).Count())
            )
        );
    }

    [Fact]
    public void Include_and_tracking()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        decimal m = 100m;

        (string included, _) = Statement(
            ledger,
            ledger.Customers.Where(c => c.MinTotal > m).Union(ledger.Customers).Include(c => c.Orders)
        );
        Assert.Contains(
            ") AS \"t2\" LEFT JOIN \"Order\" AS \"t3\" ON \"t2\".\"c0\" = \"t3\".\"CustomerId\"",
            included,
            StringComparison.Ordinal
        );

        // UNION ALL keeps both copies of a customer: each is numbered so that its orders are not merged into one.
        (string concatenated, _) = Statement(ledger, ledger.Customers.Concat(ledger.Customers).Include(c => c.Orders));
        Assert.Contains(", ROW_NUMBER() OVER () AS \"c3\" FROM ((SELECT", concatenated, StringComparison.Ordinal);
        Assert.EndsWith(
            ") AS \"t3\" LEFT JOIN \"Order\" AS \"t4\" ON \"t3\".\"c0\" = \"t4\".\"CustomerId\" ORDER BY \"t3\".\"c3\", \"t3\".\"c0\", \"t4\".\"Id\"",
            concatenated,
            StringComparison.Ordinal
        );

        IQueryable<Led.Customer> raw = ledger.Database.SqlQuery<Led.Customer>($"SELECT * FROM \"Customer\"");
        Assert.True(Translate(ledger, ledger.Customers.Union(raw).Expression).Untracked);
        Assert.True(Translate(ledger, raw.Union(ledger.Customers).Expression).Untracked);
        Assert.False(Translate(ledger, ledger.Customers.Union(ledger.Customers).Expression).Untracked);
    }

    [Fact]
    public void Refusals()
    {
        using Led.LedgerContext ledger = LedgerOf<SetOperationGoldenTests>.Offline();
        using var shelves = new ShelfContext(new DbContextOptionsBuilder<ShelfContext>().UsePostgres(Offline).Options);
        QueryCache cache = ledger.GetQueries();
        IReadOnlyList<int> before = cache.TextsPerShape();

        NotSupportedException enums = Refused(
            shelves,
            shelves.Set<Shelf>().Select(s => s.Text).Union(shelves.Set<Shelf>().Select(s => s.Number))
        );
        Assert.EndsWith(
            ": the operands of Union differ: s.Text (text) and s.Number (integer).",
            enums.Message,
            StringComparison.Ordinal
        );
        Assert.Equal(
            "Customer.Cast(): Cast is not supported by Darkraise.Data queries.",
            Refused(ledger, ledger.Customers.Cast<object>().Union(ledger.Orders)).Message
        );
        Assert.Equal(
            "Customer.Union(Customer.Select(c => new Customer() { Id = c.Id })): the operands of Union differ: an entity Customer and new Customer() { Id = c.Id }.",
            Refused(ledger, ledger.Customers.Union(ledger.Customers.Select(c => new Led.Customer { Id = c.Id }))).Message
        );
        NotSupportedException members = Refused(
            ledger,
            ledger.Customers.Select(c => new Named { Id = c.Id }).Union(ledger.Customers.Select(c => new Named { Name = c.Name }))
        );
        Assert.Contains("sets Id", members.Message, StringComparison.Ordinal);
        Assert.Equal(
            "Customer.Select(c => c.Name).Union(Customer.Select(c => c.Name), <IEqualityComparer<String>>): the overload taking an index, a comparer or a Range is not supported.",
            Refused(
                ledger,
                ledger.Customers.Select(c => c.Name).Union(ledger.Customers.Select(c => c.Name), StringComparer.Ordinal)
            ).Message
        );
        Assert.Equal(
            "<IEnumerable<String>>: the second operand of Union must be a query of this context.",
            Refused(ledger, ledger.Customers.Select(c => c.Name).Union(new List<string> { "Ann" })).Message
        );
        NotSupportedException include = Refused(ledger, ledger.Customers.Include(c => c.Orders).Union(ledger.Customers));
        Assert.EndsWith(": Include applies after the set operation.", include.Message, StringComparison.Ordinal);
        NotSupportedException right = Refused(ledger, ledger.Customers.Union(ledger.Customers.Include(c => c.Orders)));
        Assert.EndsWith(": Include applies after the set operation.", right.Message, StringComparison.Ordinal);

        Assert.Equal(before, cache.TextsPerShape());

        // The shape translates; the foreign root is found after its text is cached, as for any query.
        using Led.LedgerContext other = LedgerOracle.Offline();
        Assert.Throws<InvalidOperationException>(() =>
            ledger.QueryProvider.Executor.Prepare<Led.Customer, Led.Customer>(
                ledger.Customers.Union(other.Customers).Expression,
                TerminalOperator.ToList,
                out _
            )
        );
    }

    private static (string Sql, object?[] Values) Statement(
        DbContext context,
        IQueryable query,
        TerminalOperator terminal = TerminalOperator.ToList
    )
    {
        (string sql, IReadOnlyList<object?> values) = Assert.Single(
            context.QueryProvider.StatementsForTest(query.Expression, terminal)
        );
        return (sql, [.. values]);
    }

    // A tuple compares its object?[] by reference, so the text and the values are asserted apart.
    private static void Writes((string Sql, object?[] Values) expected, (string Sql, object?[] Values) actual)
    {
        Assert.Equal(expected.Sql, actual.Sql);
        Assert.Equal(expected.Values, actual.Values);
    }

    private static NotSupportedException Refused(DbContext context, IQueryable query) =>
        Assert.Throws<NotSupportedException>(() =>
            context.QueryProvider.Executor.Prepare<object, object>(query.Expression, TerminalOperator.ToList, out _)
        );

    private static TranslatedQuery Translate(DbContext context, Expression tree)
    {
        ShapeKey key = ShapeKey.Capture(tree, TerminalOperator.ToList);
        Assert.True(key.TryMatch(tree, TerminalOperator.ToList, out object?[] values));
        return QueryTranslator.Translate(
            key,
            NullPattern.Of(key.Slots, values),
            context.GetModel(),
            context.GetRowTypes(),
            PostgresSqlDialect.Instance,
            sensitive: false
        );
    }
}

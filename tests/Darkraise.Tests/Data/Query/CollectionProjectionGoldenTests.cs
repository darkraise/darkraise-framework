#pragma warning disable CA1304, CA1311 // the expression trees under test call the culture-sensitive string members on purpose
using System.Linq.Expressions;
using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Providers.Postgres;
using Darkraise.Data.Query;
using Darkraise.Data.Testing.Query;
using Led = Darkraise.Data.Testing.Model.Grouping;
using Rel = Darkraise.Data.Testing.Model.Relationships;

namespace Darkraise.Tests.Data.Query;

public sealed class CollectionProjectionGoldenTests
{
    private const string Offline = "Host=localhost;Username=none;Database=none";

    private const string Shape =
        ": a collection in a projection holds entities or scalars, and is a direct member of the result.";

    private const string Carried = " cannot follow a Select whose result holds a collection or a joined element.";

    private const string Operand = ": an operand of a set operation cannot hold a collection or a joined element.";

    private static readonly string[] OrderColumns =
    [
        "Id",
        "At",
        "BackupId",
        "CustomerId",
        "Day",
        "LocalStamp",
        "Note",
        "PlacedOn",
        "Reference",
        "Stamped",
        "Status",
        "Total",
    ];

    [Fact]
    public void Two_collections()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        IQueryable query = ledger
            .Customers.OrderBy(c => c.Name)
            .Select(c => new
            {
                c.Name,
                Orders = c.Orders.OrderBy(o => o.PlacedOn).ToList(),
                Totals = c.Orders.Select(o => o.Total).ToArray(),
            });

        Writes(
            (
                "SELECT \"t0\".\"Name\", "
                    + Columns("t2", 12)
                    + ", \"t4\".\"c0\", \"t4\".\"c1\", \"t0\".\"Id\" FROM \"Customer\" AS \"t0\" LEFT JOIN (SELECT "
                    + Aliased("t1")
                    + " FROM \"Order\" AS \"t1\") AS \"t2\" ON \"t0\".\"Id\" = \"t2\".\"c3\" LEFT JOIN (SELECT \"t3\".\"Total\" AS \"c0\","
                    + " \"t3\".\"Id\" AS \"c1\", \"t3\".\"CustomerId\" AS \"c2\" FROM \"Order\" AS \"t3\") AS \"t4\""
                    + " ON \"t0\".\"Id\" = \"t4\".\"c2\" ORDER BY \"t0\".\"Name\", \"t0\".\"Id\", \"t2\".\"c7\", \"t2\".\"c0\", \"t4\".\"c1\"",
                []
            ),
            Statement(ledger, query)
        );

        TranslatedQuery translated = Translate(ledger, query.Expression);
        NewProjection result = Assert.IsType<NewProjection>(translated.Projection);
        Identifies(15, result.Identity);
        CollectionProjection orders = Assert.IsType<CollectionProjection>(result.Arguments[1]);
        Assert.Equal(CollectionKind.List, orders.Kind);
        Assert.IsType<EntityProjection>(orders.Element);
        Identifies(1, orders.Identity);
        CollectionProjection totals = Assert.IsType<CollectionProjection>(result.Arguments[2]);
        Assert.Equal(CollectionKind.Array, totals.Kind);
        Assert.IsType<ScalarProjection>(totals.Element);
        Identifies(14, totals.Identity);

        const string warning =
            "The query projects the collections Orders, Totals side by side, which multiplies rows; load one collection per query.";
        Assert.Equal(warning, translated.CollectionWarning);
        IQueryable split = ledger
            .Customers.AsSplitQuery()
            .Select(c => new
            {
                c.Name,
                Orders = c.Orders.ToList(),
                Totals = c.Orders.Select(o => o.Total).ToArray(),
            });
        Assert.Equal(warning, Translate(ledger, split.Expression).CollectionWarning);
        Assert.Single(ledger.QueryProvider.StatementsForTest(split.Expression, TerminalOperator.ToList));
        Assert.Null(Translate(ledger, ledger.Customers.Select(c => new { c.Name, c.Orders }).Expression).CollectionWarning);
        Assert.Equal(
            "AsSplitQuery does not split the projected collection Orders: it loads in the same statement.",
            Translate(ledger, ledger.Customers.AsSplitQuery().Select(c => new { c.Name, c.Orders }).Expression).CollectionWarning
        );
    }

    [Fact]
    public void Bare_and_composed()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        decimal t = 100m;
        string n = "Ada";

        IQueryable bare = ledger.Customers.Select(c => c.Orders);
        Writes(
            (
                "SELECT "
                    + Read("t1")
                    + ", \"t0\".\"Id\" FROM \"Customer\" AS \"t0\" LEFT JOIN \"Order\" AS \"t1\" ON \"t0\".\"Id\" = \"t1\".\"CustomerId\""
                    + " ORDER BY \"t0\".\"Id\", \"t1\".\"Id\"",
                []
            ),
            Statement(ledger, bare)
        );
        CollectionProjection whole = Assert.IsType<CollectionProjection>(Translate(ledger, bare.Expression).Projection);
        Assert.Equal(CollectionKind.Navigation, whole.Kind);
        Assert.Equal(nameof(Led.Customer.Orders), whole.Navigation?.Name);
        Identifies(12, whole.Result);
        Identifies(0, whole.Identity);

        Writes(
            (
                "SELECT \"t2\".\"c0\", \"t2\".\"c1\", \"t0\".\"Id\" FROM \"Customer\" AS \"t0\" LEFT JOIN (SELECT \"t1\".\"Note\" AS \"c0\","
                    + " \"t1\".\"Id\" AS \"c1\", \"t1\".\"CustomerId\" AS \"c2\" FROM \"Order\" AS \"t1\" WHERE \"t1\".\"Total\" > $1) AS \"t2\""
                    + " ON \"t0\".\"Id\" = \"t2\".\"c2\" ORDER BY \"t0\".\"Id\", \"t2\".\"c1\"",
                [100m]
            ),
            Statement(ledger, ledger.Customers.Select(c => c.Orders.Where(o => o.Total > t).Select(o => o.Note)))
        );

        Writes(
            (
                "SELECT "
                    + Columns("t2", 12)
                    + ", \"t0\".\"Id\" FROM \"Customer\" AS \"t0\" LEFT JOIN (SELECT "
                    + Aliased("t1")
                    + ", ROW_NUMBER() OVER (PARTITION BY \"t1\".\"CustomerId\" ORDER BY \"t1\".\"Id\", \"t1\".\"Id\") AS \"rn\""
                    + " FROM \"Order\" AS \"t1\") AS \"t2\" ON \"t0\".\"Id\" = \"t2\".\"c3\" AND \"t2\".\"rn\" > $1"
                    + " AND \"t2\".\"rn\" <= $1 + $2 ORDER BY \"t0\".\"Id\", \"t2\".\"c0\"",
                [1L, 2L]
            ),
            Statement(ledger, ledger.Customers.Select(c => c.Orders.OrderBy(o => o.Id).Skip(1).Take(2).ToList()))
        );

        Writes(
            (
                "SELECT \"t3\".\"c0\", \"t3\".\"c1\", \"t0\".\"Id\" FROM \"Customer\" AS \"t0\" LEFT JOIN (SELECT \"t2\".\"Name\" AS \"c0\","
                    + " \"t1\".\"Id\" AS \"c1\", \"t1\".\"CustomerId\" AS \"c2\" FROM \"Order\" AS \"t1\" LEFT JOIN \"Customer\" AS \"t2\""
                    + " ON \"t1\".\"BackupId\" = \"t2\".\"Id\" WHERE \"t2\".\"Name\" = $1) AS \"t3\" ON \"t0\".\"Id\" = \"t3\".\"c2\""
                    + " ORDER BY \"t0\".\"Id\", \"t3\".\"c1\"",
                ["Ada"]
            ),
            Statement(ledger, ledger.Customers.Select(c => c.Orders.Where(o => o.Backup!.Name == n).Select(o => o.Backup!.Name)))
        );

        Writes(
            (
                "SELECT "
                    + Read("t1")
                    + ", \"t0\".\"Id\" FROM \"Customer\" AS \"t0\" LEFT JOIN \"Order\" AS \"t1\" ON \"t0\".\"Id\" = \"t1\".\"CustomerId\""
                    + " AND \"t1\".\"Total\" > \"t0\".\"MinTotal\" ORDER BY \"t0\".\"Id\", \"t1\".\"Id\"",
                []
            ),
            Statement(ledger, ledger.Customers.Select(c => c.Orders.Where(o => o.Total > c.MinTotal)))
        );
        // The Select applies over the joined rows, whose columns the ON reads.
        Writes(
            (
                "SELECT \"t1\".\"Note\", \"t1\".\"Id\", \"t0\".\"Id\" FROM \"Customer\" AS \"t0\" LEFT JOIN \"Order\" AS \"t1\""
                    + " ON \"t0\".\"Id\" = \"t1\".\"CustomerId\" AND \"t1\".\"Total\" > \"t0\".\"MinTotal\" ORDER BY \"t0\".\"Id\", \"t1\".\"Id\"",
                []
            ),
            Statement(ledger, ledger.Customers.Select(c => c.Orders.Where(o => o.Total > c.MinTotal).Select(o => o.Note)))
        );
        Writes(
            (
                "SELECT \"t2\".\"Name\", \"t1\".\"Id\", \"t0\".\"Id\" FROM \"Customer\" AS \"t0\" LEFT JOIN \"Order\" AS \"t1\""
                    + " ON \"t0\".\"Id\" = \"t1\".\"CustomerId\" AND \"t1\".\"Total\" > \"t0\".\"MinTotal\" LEFT JOIN \"Customer\" AS \"t2\""
                    + " ON \"t1\".\"BackupId\" = \"t2\".\"Id\" ORDER BY \"t0\".\"Id\", \"t1\".\"Id\"",
                []
            ),
            Statement(
                ledger,
                ledger.Customers.Select(c => c.Orders.Where(o => o.Total > c.MinTotal).Select(o => o.Backup!.Name).ToList())
            )
        );

        using var blog = new Rel.BlogContext(new DbContextOptionsBuilder<Rel.BlogContext>().UsePostgres(Offline).Options);
        Writes(
            (
                "SELECT \"t2\".\"Id\", \"t2\".\"Label\", \"t0\".\"Id\" FROM \"Post\" AS \"t0\" LEFT JOIN (\"PostTag\" AS \"t1\""
                    + " INNER JOIN \"Tag\" AS \"t2\" ON \"t1\".\"TagsId\" = \"t2\".\"Id\") ON \"t0\".\"Id\" = \"t1\".\"PostsId\""
                    + " ORDER BY \"t0\".\"Id\", \"t2\".\"Id\"",
                []
            ),
            Statement(blog, blog.Set<Rel.Post>().Select(p => p.Tags))
        );
        Writes(
            (
                "SELECT \"t3\".\"c0\", \"t3\".\"c1\", \"t0\".\"Id\" FROM \"Post\" AS \"t0\" LEFT JOIN (SELECT \"t2\".\"Id\" AS \"c0\","
                    + " \"t2\".\"Label\" AS \"c1\", \"t1\".\"PostsId\" AS \"c2\", \"t1\".\"TagsId\" AS \"c3\" FROM \"PostTag\" AS \"t1\""
                    + " INNER JOIN \"Tag\" AS \"t2\" ON \"t1\".\"TagsId\" = \"t2\".\"Id\") AS \"t3\" ON \"t0\".\"Id\" = \"t3\".\"c2\""
                    + " ORDER BY \"t0\".\"Id\", \"t3\".\"c1\", \"t3\".\"c0\"",
                []
            ),
            Statement(blog, blog.Set<Rel.Post>().Select(p => p.Tags.OrderBy(tag => tag.Label).ToList()))
        );
    }

    [Fact]
    public void Identity()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        string joined = " LEFT JOIN \"Order\" AS \"t{0}\" ON \"t{1}\".\"c1\" = \"t{0}\".\"CustomerId\"";

        Writes(
            (
                "SELECT \"t2\".\"c0\", "
                    + Read("t3")
                    + ", \"t2\".\"c2\" FROM (SELECT \"t0\".\"Name\" AS \"c0\", \"t0\".\"Id\" AS \"c1\", ROW_NUMBER() OVER () AS \"c2\""
                    + " FROM \"Customer\" AS \"t0\" INNER JOIN \"Order\" AS \"t1\" ON \"t0\".\"Id\" = \"t1\".\"CustomerId\") AS \"t2\""
                    + string.Format(null, joined, 3, 2)
                    + " ORDER BY \"t2\".\"c2\", \"t3\".\"Id\"",
                []
            ),
            Statement(
                ledger,
                ledger
                    .Customers.Join(ledger.Orders, c => c.Id, o => o.CustomerId, (c, o) => c)
                    .Select(c => new { c.Name, c.Orders })
            )
        );

        Writes(
            (
                "SELECT \"t1\".\"c0\", "
                    + Read("t2")
                    + ", \"t1\".\"c2\" FROM (SELECT \"t0\".\"Name\" AS \"c0\", \"t0\".\"Id\" AS \"c1\", ROW_NUMBER() OVER () AS \"c2\""
                    + " FROM \"Customer\" AS \"t0\") AS \"t1\""
                    + string.Format(null, joined, 2, 1)
                    + " ORDER BY \"t1\".\"c2\", \"t2\".\"Id\"",
                []
            ),
            Statement(ledger, ledger.Customers.Select(c => new { C = c, c.Name }).Select(x => new { x.Name, x.C.Orders }))
        );

        Writes(
            (
                "SELECT \"t1\".\"c2\", "
                    + Read("t2")
                    + ", \"t1\".\"c0\" FROM (SELECT DISTINCT \"t0\".\"Id\" AS \"c0\", \"t0\".\"MinTotal\" AS \"c1\", \"t0\".\"Name\" AS \"c2\""
                    + " FROM \"Customer\" AS \"t0\") AS \"t1\" LEFT JOIN \"Order\" AS \"t2\" ON \"t1\".\"c0\" = \"t2\".\"CustomerId\""
                    + " ORDER BY \"t1\".\"c0\", \"t2\".\"Id\"",
                []
            ),
            Statement(ledger, ledger.Customers.Distinct().Select(c => new { c.Name, c.Orders }))
        );

        Writes(
            (
                "SELECT \"t2\".\"c0\", "
                    + Read("t3")
                    + ", \"t2\".\"c2\" FROM (SELECT \"t1\".\"c3\" AS \"c0\", \"t1\".\"c0\" AS \"c1\", ROW_NUMBER() OVER () AS \"c2\""
                    + " FROM (SELECT DISTINCT \"t0\".\"Id\" AS \"c0\", \"t0\".\"MinTotal\" AS \"c1\", \"t0\".\"Name\" AS \"c2\","
                    + " \"t0\".\"Name\" AS \"c3\" FROM \"Customer\" AS \"t0\") AS \"t1\") AS \"t2\""
                    + string.Format(null, joined, 3, 2)
                    + " ORDER BY \"t2\".\"c2\", \"t3\".\"Id\"",
                []
            ),
            Statement(
                ledger,
                ledger.Customers.Select(c => new { C = c, c.Name }).Distinct().Select(x => new { x.Name, x.C.Orders })
            )
        );

        // UNION ALL repeats a root as a join does, and so does a derived table over either: the rows are numbered.
        string customers(int alias) =>
            $"SELECT \"t{alias}\".\"Id\" AS \"c0\", \"t{alias}\".\"MinTotal\" AS \"c1\", \"t{alias}\".\"Name\" AS \"c2\" FROM \"Customer\" AS \"t{alias}\"";
        string numbered(string inner) =>
            "SELECT \"t3\".\"c0\", "
            + Read("t4")
            + ", \"t3\".\"c2\" FROM (SELECT \"t2\".\"c2\" AS \"c0\", \"t2\".\"c0\" AS \"c1\", ROW_NUMBER() OVER () AS \"c2\" FROM "
            + inner
            + ") AS \"t3\""
            + string.Format(null, joined, 4, 3)
            + " ORDER BY \"t3\".\"c2\", \"t4\".\"Id\"";
        Writes(
            (numbered("((" + customers(0) + ") UNION ALL (" + customers(1) + ")) AS \"t2\""), []),
            Statement(ledger, ledger.Customers.Concat(ledger.Customers).Select(c => new { c.Name, c.Orders }))
        );
        Writes(
            (
                numbered(
                    "("
                        + customers(0)
                        + " INNER JOIN \"Order\" AS \"t1\" ON \"t0\".\"Id\" = \"t1\".\"CustomerId\" LIMIT $1) AS \"t2\" WHERE \"t2\".\"c0\" > $2"
                ),
                [5L, 0]
            ),
            Statement(
                ledger,
                ledger
                    .Customers.Join(ledger.Orders, c => c.Id, o => o.CustomerId, (c, o) => c)
                    .Take(5)
                    .Where(c => c.Id > 0)
                    .Select(c => new { c.Name, c.Orders })
            )
        );

        IQueryable paged = ledger.Customers.OrderBy(c => c.Id).Take(3).Select(c => new { c.Name, c.Orders });
        string page(string limit) =>
            "SELECT \"t1\".\"c0\", "
            + Read("t2")
            + ", \"t1\".\"c1\" FROM (SELECT \"t0\".\"Name\" AS \"c0\", \"t0\".\"Id\" AS \"c1\" FROM \"Customer\" AS \"t0\""
            + " ORDER BY \"t0\".\"Id\" LIMIT "
            + limit
            + ") AS \"t1\""
            + string.Format(null, joined, 2, 1)
            + " ORDER BY \"t1\".\"c1\", \"t2\".\"Id\"";
        Writes((page("$1"), [3L]), Statement(ledger, paged));
        (string first, IReadOnlyList<object?> values) = Assert.Single(
            ledger.QueryProvider.StatementsForTest(
                ledger.Customers.OrderBy(c => c.Id).Select(c => new { c.Name, c.Orders }).Expression,
                TerminalOperator.First
            )
        );
        Assert.Equal(page("1"), first);
        Assert.Empty(values);
    }

    [Fact]
    public void One_element()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        string expected =
            "SELECT \"t0\".\"Name\", "
            + Columns("t2", 12)
            + " FROM \"Customer\" AS \"t0\" LEFT JOIN (SELECT "
            + Aliased("t1")
            + ", ROW_NUMBER() OVER (PARTITION BY \"t1\".\"CustomerId\" ORDER BY \"t1\".\"PlacedOn\" DESC, \"t1\".\"Id\") AS \"rn\""
            + " FROM \"Order\" AS \"t1\") AS \"t2\" ON \"t0\".\"Id\" = \"t2\".\"c3\" AND \"t2\".\"rn\" <= 1";

        IQueryable[] queries =
        [
            ledger.Customers.Select(c => new { c.Name, Latest = c.Orders.OrderByDescending(o => o.PlacedOn).FirstOrDefault() }),
            ledger.Customers.Select(c => new { c.Name, Latest = c.Orders.OrderByDescending(o => o.PlacedOn).First() }),
        ];
        foreach (IQueryable query in queries)
        {
            Writes((expected, []), Statement(ledger, query));
            TranslatedQuery translated = Translate(ledger, query.Expression);
            NewProjection result = Assert.IsType<NewProjection>(translated.Projection);
            Assert.Null(result.Identity);
            EntityProjection latest = Assert.IsType<EntityProjection>(result.Arguments[1]);
            Assert.True(latest.Optional);
            Assert.Equal([.. Enumerable.Range(1, 12)], latest.Ordinals);
            Assert.Null(translated.CollectionWarning);
        }
    }

    [Fact]
    public void Refusals()
    {
        using Led.LedgerContext ledger = LedgerOf<CollectionProjectionGoldenTests>.Offline();
        QueryCache cache = ledger.GetQueries();
        IReadOnlyList<int> before = cache.TextsPerShape();

        Assert.Equal(
            "c.Orders.Select(o => new { Id = o.Id }).ToList()" + Shape,
            Refused(ledger, ledger.Customers.Select(c => c.Orders.Select(o => new { o.Id }).ToList())).Message
        );
        Assert.Equal(
            "c.Orders.Select(o => o.Status).ToList()" + Shape,
            Refused(ledger, ledger.Customers.Select(c => c.Orders.Select(o => o.Status).ToList())).Message
        );
        Assert.Equal(
            "c.Orders.Select(o => o.Lines).ToList()" + Shape,
            Refused(ledger, ledger.Customers.Select(c => c.Orders.Select(o => o.Lines).ToList())).Message
        );
        Assert.Equal(
            "c.Orders" + Shape,
            Refused(ledger, ledger.Customers.Select(c => new { c.Name, Inner = new { c.Orders } })).Message
        );
        Assert.Equal(
            "ledger.Orders.Where(o => o.CustomerId == ((Nullable<Int32>)c.Id)).ToList(): the expression cannot be translated to SQL.",
            Refused(ledger, ledger.Customers.Select(c => ledger.Orders.Where(o => o.CustomerId == c.Id).ToList())).Message
        );
        Assert.Equal(
            "x.g.ToList(): the expression cannot be translated to SQL.",
            Refused(
                ledger,
                ledger
                    .Customers.GroupJoin(ledger.Orders, c => c.Id, o => o.CustomerId, (c, g) => new { c, g })
                    .Select(x => x.g.ToList())
            ).Message
        );
        Assert.Equal(
            "c.Orders.Single(): Single of an entity is read through one of its members, such as First().Total.",
            Refused(ledger, ledger.Customers.Select(c => new { c.Name, One = c.Orders.Single() })).Message
        );
        Assert.Equal(
            "c.Orders.AsQueryable().Include(o => o.Lines).ToList(): the expression cannot be translated to SQL.",
            Refused(ledger, ledger.Customers.Select(c => c.Orders.AsQueryable().Include(o => o.Lines).ToList())).Message
        );
        Assert.EndsWith(
            ": a paged sequence that reads the outer row needs LATERAL, which this module does not write.",
            Refused(ledger, ledger.Customers.Select(c => c.Orders.Where(o => o.Total > c.MinTotal).Take(2).ToList())).Message,
            StringComparison.Ordinal
        );
        Assert.Equal(
            "c.Orders: a collection navigation is read as a sequence reduced to a value, or as a member of a Select's result.",
            Refused(ledger, ledger.Customers.GroupBy(c => c.Orders).Select(g => g.Count())).Message
        );

        Assert.Equal(before, cache.TextsPerShape());
    }

    [Fact]
    public void Operators_after_the_Select()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        string n = "Ada";
        IQueryable query = ledger
            .Customers.Select(c => new { c.Name, Orders = c.Orders.OrderBy(o => o.Id).ToList() })
            .Where(x => x.Name != n)
            .OrderBy(x => x.Name)
            .Skip(1)
            .Take(2)
            .Select(x => new { x.Orders, Upper = x.Name.ToUpper() });

        Writes(
            (
                "SELECT "
                    + Columns("t3", 12)
                    + ", \"t1\".\"c1\", \"t1\".\"c0\" FROM (SELECT \"t0\".\"Id\" AS \"c0\", upper(\"t0\".\"Name\") AS \"c1\","
                    + " \"t0\".\"Name\" AS \"c2\" FROM \"Customer\" AS \"t0\" WHERE \"t0\".\"Name\" <> $1 ORDER BY \"t0\".\"Name\""
                    + " LIMIT $2 OFFSET $3) AS \"t1\" LEFT JOIN (SELECT "
                    + Aliased("t2")
                    + " FROM \"Order\" AS \"t2\") AS \"t3\" ON \"t1\".\"c0\" = \"t3\".\"c3\""
                    + " ORDER BY \"t1\".\"c2\", \"t1\".\"c0\", \"t3\".\"c0\"",
                [n, 2L, 1L]
            ),
            Statement(ledger, query)
        );

        NewProjection result = Assert.IsType<NewProjection>(Translate(ledger, query.Expression).Projection);
        Assert.IsType<CollectionProjection>(result.Arguments[0]);
        Assert.IsType<ScalarProjection>(result.Arguments[1]);
        Assert.NotNull(result.Identity);
    }

    [Fact]
    public void Dropped_collections()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        var selected = ledger.Customers.Select(c => new { c.Name, Orders = c.Orders.OrderBy(o => o.Id).ToList() });

        string count = Single(ledger, selected, TerminalOperator.Count);
        string paged = Single(ledger, selected.OrderBy(x => x.Name).Skip(1), TerminalOperator.Count);
        string any = Single(ledger, selected.Where(x => x.Name != ""), TerminalOperator.Any);
        string name = Single(ledger, selected.Select(x => x.Name), TerminalOperator.ToList);
        Assert.Equal("SELECT COUNT(*) FROM \"Customer\" AS \"t0\"", count);
        Assert.Equal(
            "SELECT COUNT(*) FROM (SELECT \"t0\".\"Name\" AS \"c0\" FROM \"Customer\" AS \"t0\" ORDER BY \"t0\".\"Name\" OFFSET $1)"
                + " AS \"t1\"",
            paged
        );
        Assert.Equal("SELECT EXISTS (SELECT 1 FROM \"Customer\" AS \"t0\" WHERE \"t0\".\"Name\" <> $1)", any);
        Assert.Equal("SELECT \"t0\".\"Name\" FROM \"Customer\" AS \"t0\"", name);
        Assert.IsType<ScalarProjection>(Translate(ledger, selected.Select(x => x.Name).Expression).Projection);
    }

    [Fact]
    public void Tracking_after_the_Select()
    {
        using Led.LedgerContext ledger = LedgerOracle.Offline();
        var selected = ledger.Customers.Select(c => new { c.Name, Orders = c.Orders.ToList() });
        IQueryable untracked = selected.AsNoTracking();

        Writes(Statement(ledger, selected), Statement(ledger, untracked));
        Assert.True(ShapeKey.Capture(selected.Expression, TerminalOperator.ToList).Tracking);
        Assert.False(ShapeKey.Capture(untracked.Expression, TerminalOperator.ToList).Tracking);
    }

    [Fact]
    public void Refused_after_the_Select()
    {
        using Led.LedgerContext ledger = LedgerOf<CollectionProjectionGoldenTests>.Offline();
        QueryCache cache = ledger.GetQueries();
        IReadOnlyList<int> before = cache.TextsPerShape();
        var selected = ledger.Customers.Select(c => new { c.Name, Orders = c.Orders.ToList() });

        IQueryable[] refused =
        [
            selected.Distinct(),
            selected.GroupBy(x => x.Name),
            selected.Join(ledger.Orders, x => x.Name, o => o.Note, (x, o) => o.Id),
            selected.GroupJoin(ledger.Orders, x => x.Name, o => o.Note, (x, g) => g.Count()),
            selected.SelectMany(x => x.Orders),
            selected.Union(selected),
        ];
        foreach (IQueryable query in refused)
        {
            string name = query.Expression is MethodCallExpression call ? call.Method.Name : "";
            Assert.EndsWith(
                name == nameof(Queryable.Union) ? Operand : $": {name}{Carried}",
                Refused(ledger, query).Message,
                StringComparison.Ordinal
            );
        }
        Assert.Equal(
            "x.Orders: filter on the navigation before the Select.",
            Refused(ledger, selected.Where(x => x.Orders.Any())).Message
        );
        Assert.Equal(
            "x.Orders: filter on the navigation before the Select.",
            Refused(ledger, selected.Where(x => x.Orders.Count > 1)).Message
        );

        Assert.Equal("x.Orders" + Shape, Refused(ledger, selected.Select(x => new { x.Name, Inner = new { x.Orders } })).Message);
        Assert.Equal("x" + Shape, Refused(ledger, selected.Select(x => new { x.Name, Inner = x })).Message);

        var plain = ledger.Orders.Select(o => new { Name = o.Note!, Last = o });
        var joined = ledger.Customers.Select(c => new { c.Name, Last = c.Orders.OrderBy(o => o.Id).FirstOrDefault()! });
        Assert.Equal(
            "Customer.Select(c => new { Name = c.Name, Last = c.Orders.OrderBy(o => o.Id).FirstOrDefault() })" + Operand,
            Refused(ledger, plain.Union(joined)).Message
        );
        Assert.EndsWith(Operand, Refused(ledger, joined.Union(plain)).Message, StringComparison.Ordinal);

        Assert.Equal(before, cache.TextsPerShape());
    }

    private static string Single(DbContext context, IQueryable query, TerminalOperator terminal) =>
        Assert.Single(context.QueryProvider.StatementsForTest(query.Expression, terminal)).Item1;

    // A RowIdentity compares its arrays by reference: one Int32 key column at the ordinal.
    private static void Identifies(int ordinal, RowIdentity? identity)
    {
        Assert.NotNull(identity);
        Assert.Equal([ordinal], identity.Ordinals);
        Assert.Equal([ScalarKind.Int32], identity.Kinds);
    }

    private static string Read(string alias) => string.Join(", ", OrderColumns.Select(column => $"\"{alias}\".\"{column}\""));

    private static string Aliased(string alias) =>
        string.Join(", ", OrderColumns.Select((column, i) => $"\"{alias}\".\"{column}\" AS \"c{i}\""));

    private static string Columns(string alias, int count) =>
        string.Join(", ", Enumerable.Range(0, count).Select(i => $"\"{alias}\".\"c{i}\""));

    private static NotSupportedException Refused(DbContext context, IQueryable query) =>
        Assert.Throws<NotSupportedException>(() =>
            context.QueryProvider.Executor.Prepare<object, object>(query.Expression, TerminalOperator.ToList, out _)
        );

    private static (string Sql, object?[] Values) Statement(DbContext context, IQueryable query)
    {
        (string sql, IReadOnlyList<object?> values) = Assert.Single(
            context.QueryProvider.StatementsForTest(query.Expression, TerminalOperator.ToList)
        );
        return (sql, [.. values]);
    }

    // A tuple compares its object?[] by reference, so the text and the values are asserted apart.
    private static void Writes((string Sql, object?[] Values) expected, (string Sql, object?[] Values) actual)
    {
        Assert.Equal(expected.Sql, actual.Sql);
        Assert.Equal(expected.Values, actual.Values);
    }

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

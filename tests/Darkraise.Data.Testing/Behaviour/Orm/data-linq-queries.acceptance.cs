#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
#pragma warning disable CA1304, CA1309, CA1310, CA1311, CA1862 // the oracle compares ordinal strings and the translated side calls the culture members the module maps
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Testing.Query;

namespace Darkraise.Data.Testing.Behaviour.Orm;

public sealed record AqsView(int Id, string Name);

public sealed class AqsBook
{
    public int Id { get; set; }

    public string Title { get; set; } = "";

    public int Year { get; set; }

    public decimal? Price { get; set; }
}

public sealed class AqsLibrary(DbContextOptions<AqsLibrary> options) : DbContext(options)
{
    public DbSet<AqsBook> Books => Set<AqsBook>();
}

public sealed record AqsListing(string Title, int Year);

// Acceptance tests of the data-linq-queries spec that need a server, written from its Acceptance section. Each runs over
// QueryOracle's seeded Patrons table (its own schema) and compares the query with the same operators applied to
// QuerySeed.Rows by LINQ to Objects over delegates; no query here builds an anonymous type or an initializer, because
// the suite allows one suppressed method per such form (A28) and those belong to the plan's projection tests.
public static class LinqQueriesServerAcceptance
{
    private static IReadOnlyList<Patron> Rows => QuerySeed.Rows;

    private static async Task Ordered<T>(
        string what,
        IEnumerable<T> expected,
        IQueryable<T> query,
        CancellationToken cancellation
    ) => QueryOracle.SameOrder(expected, await query.ToListAsync(cancellation).ConfigureAwait(false), what);

    private static async Task Multiset<T>(
        string what,
        IEnumerable<T> expected,
        IQueryable<T> query,
        CancellationToken cancellation
    ) => QueryOracle.SameRows(expected, await query.ToListAsync(cancellation).ConfigureAwait(false), what);

    private static async Task Ids(
        string what,
        IEnumerable<Patron> expected,
        IQueryable<Patron> query,
        CancellationToken cancellation
    ) =>
        QueryOracle.SameOrder(
            expected.Select(p => p.Id),
            (await query.AsNoTracking().OrderBy(p => p.Id).ToListAsync(cancellation).ConfigureAwait(false)).Select(p => p.Id),
            what
        );

    private static string Describe(Patron p) =>
        $"{p.Id}|{p.Name}|{p.Nickname}|{p.Age}|{p.Qty}|{p.Points}|{p.Balance:0.######}|{p.Discount:0.######}|{p.IsActive}|{p.Level}|{p.Tier}|{p.Rank}|{p.Mood}";

    private static void Near(double expected, double actual, string what) =>
        Check.True(Math.Abs(expected - actual) < 1e-9, $"{what}: expected {expected}, actual {actual}");

    // ---------------------------------------------------------------- A2

    public static async Task a2_every_operator_group_returns_what_linq_to_objects_returns(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using QueryShop shop = oracle.Context();
        IQueryable<Patron> patrons = shop.Patrons;
        int age = 30;

        await Ids(
                "Where",
                Rows.Where(p => p.Age > age && p.IsActive),
                patrons.Where(p => p.Age > age && p.IsActive),
                cancellation
            )
            .ConfigureAwait(false);
        await Ids(
                "Where over enums stored as integer and as text",
                Rows.Where(p => p.Level == Status.Gold || p.Tier == Status.Silver),
                patrons.Where(p => p.Level == Status.Gold || p.Tier == Status.Silver),
                cancellation
            )
            .ConfigureAwait(false);
        await Ordered(
                "OrderByDescending then ThenBy",
                Rows.OrderByDescending(p => p.Age).ThenBy(p => p.Id).Select(p => p.Id),
                patrons.OrderByDescending(p => p.Age).ThenBy(p => p.Id).Select(p => p.Id),
                cancellation
            )
            .ConfigureAwait(false);
        await Ordered(
                "OrderBy over a nullable column puts NULL first",
                Rows.OrderBy(p => p.Discount).ThenBy(p => p.Id).Select(p => p.Id),
                patrons.OrderBy(p => p.Discount).ThenBy(p => p.Id).Select(p => p.Id),
                cancellation
            )
            .ConfigureAwait(false);
        await Ordered(
                "OrderByDescending over a nullable column puts NULL last",
                Rows.OrderByDescending(p => p.Discount).ThenByDescending(p => p.Id).Select(p => p.Id),
                patrons.OrderByDescending(p => p.Discount).ThenByDescending(p => p.Id).Select(p => p.Id),
                cancellation
            )
            .ConfigureAwait(false);
        await Ordered(
                "OrderBy over a nullable enum",
                Rows.OrderBy(p => p.Rank).ThenBy(p => p.Id).Select(p => p.Id),
                patrons.OrderBy(p => p.Rank).ThenBy(p => p.Id).Select(p => p.Id),
                cancellation
            )
            .ConfigureAwait(false);
        await Ordered(
                "Skip then Take",
                Rows.OrderBy(p => p.Id).Skip(1).Take(3).Select(p => p.Id),
                patrons.OrderBy(p => p.Id).Skip(1).Take(3).Select(p => p.Id),
                cancellation
            )
            .ConfigureAwait(false);
        await Multiset("Distinct", Rows.Select(p => p.Age).Distinct(), patrons.Select(p => p.Age).Distinct(), cancellation)
            .ConfigureAwait(false);
        await Ordered(
                "Select over arithmetic and a widened short",
                Rows.OrderBy(p => p.Id).Select(p => p.Age * 2 + p.Qty),
                patrons.OrderBy(p => p.Id).Select(p => p.Age * 2 + p.Qty),
                cancellation
            )
            .ConfigureAwait(false);

        Check.Equal(
            Rows.Count(p => p.IsActive),
            await patrons.CountAsync(p => p.IsActive, cancellation).ConfigureAwait(false),
            "CountAsync"
        );
        Check.Equal((long)Rows.Count, await patrons.LongCountAsync(cancellation).ConfigureAwait(false), "LongCountAsync");
        Check.Equal(
            Rows.Any(p => p.Age > 60),
            await patrons.AnyAsync(p => p.Age > 60, cancellation).ConfigureAwait(false),
            "AnyAsync"
        );
        Check.Equal(
            Rows.All(p => p.Age > 17),
            await patrons.AllAsync(p => p.Age > 17, cancellation).ConfigureAwait(false),
            "AllAsync"
        );
        Check.Equal(Rows.Sum(p => p.Age), await patrons.SumAsync(p => p.Age, cancellation).ConfigureAwait(false), "SumAsync");
        Check.Equal(Rows.Min(p => p.Age), await patrons.MinAsync(p => p.Age, cancellation).ConfigureAwait(false), "MinAsync");
        Check.Equal(
            Rows.Max(p => p.Points),
            await patrons.MaxAsync(p => p.Points, cancellation).ConfigureAwait(false),
            "MaxAsync"
        );
        Near(
            Rows.Average(p => p.Age),
            await patrons.AverageAsync(p => p.Age, cancellation).ConfigureAwait(false),
            "AverageAsync"
        );
        Check.Equal(
            Rows.OrderBy(p => p.Id).First(p => p.Age > age).Id,
            (await patrons.OrderBy(p => p.Id).FirstAsync(p => p.Age > age, cancellation).ConfigureAwait(false)).Id,
            "FirstAsync"
        );
        Check.Equal(3, (await patrons.SingleAsync(p => p.Id == 3, cancellation).ConfigureAwait(false)).Id, "SingleAsync");
        Check.True(
            await patrons.SingleOrDefaultAsync(p => p.Id == 99, cancellation).ConfigureAwait(false) is null,
            "SingleOrDefaultAsync"
        );
        Check.Equal(
            Rows.OrderBy(p => p.Id).Select(p => p.Id).ToArray().Length,
            (await patrons.Select(p => p.Id).ToArrayAsync(cancellation).ConfigureAwait(false)).Length,
            "ToArrayAsync"
        );
    }

    // ---------------------------------------------------------------- A3

    // ---------------------------------------------------------------- A6

    private static System.Linq.Expressions.Expression<Func<Patron, bool>> OlderThan(int years) => p => p.Age > years;

    public static async Task a6_one_closure_applied_twice_and_two_closures_of_one_lambda_return_linq_rows(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using QueryShop shop = oracle.Context();
        Func<Patron, bool> olderThanThirty = p => p.Age > 30;
        Func<Patron, bool> olderThanFifty = p => p.Age > 50;
        System.Linq.Expressions.Expression<Func<Patron, bool>> thirty = OlderThan(30);
        System.Linq.Expressions.Expression<Func<Patron, bool>> fifty = OlderThan(50);

        await Ids(
                "Where(p).Where(p)",
                Rows.Where(olderThanThirty).Where(olderThanThirty),
                shop.Patrons.Where(thirty).Where(thirty),
                cancellation
            )
            .ConfigureAwait(false);
        await Ids(
                "Where(p1).Where(p2)",
                Rows.Where(olderThanThirty).Where(olderThanFifty),
                shop.Patrons.Where(thirty).Where(fifty),
                cancellation
            )
            .ConfigureAwait(false);
        await Ids(
                "Where(p2).Where(p1)",
                Rows.Where(olderThanFifty).Where(olderThanThirty),
                shop.Patrons.Where(fifty).Where(thirty),
                cancellation
            )
            .ConfigureAwait(false);
        Check.True(
            Rows.Where(olderThanThirty).Count() != Rows.Where(olderThanFifty).Count(),
            "the two bounds select different rows"
        );
    }

    // ---------------------------------------------------------------- A10

    public static async Task a10_projections_return_the_values_linq_to_objects_returns_and_a_null_target_throws(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using QueryShop shop = oracle.Context();
        IQueryable<Patron> ordered = shop.Patrons.OrderBy(p => p.Id);
        IEnumerable<Patron> expected = Rows.OrderBy(p => p.Id);

        List<Patron> entities = await ordered.ToListAsync(cancellation).ConfigureAwait(false);
        Check.Equal(Rows.Count, entities.Count, "entities returned");
        Check.True(entities.All(e => shop.Entry(e).State == EntityState.Unchanged), "entities are tracked as Unchanged");
        QueryOracle.SameOrder(expected.Select(p => Describe(p)), entities.Select(p => Describe(p)), "entity columns");

        await Ordered("int", expected.Select(p => p.Id), ordered.Select(p => p.Id), cancellation).ConfigureAwait(false);
        await Ordered("string", expected.Select(p => p.Name), ordered.Select(p => p.Name), cancellation).ConfigureAwait(false);
        await Ordered("string?", expected.Select(p => p.Nickname), ordered.Select(p => p.Nickname), cancellation)
            .ConfigureAwait(false);
        await Ordered("short", expected.Select(p => p.Qty), ordered.Select(p => p.Qty), cancellation).ConfigureAwait(false);
        await Ordered("long", expected.Select(p => p.Points), ordered.Select(p => p.Points), cancellation).ConfigureAwait(false);
        await Ordered("decimal", expected.Select(p => p.Balance), ordered.Select(p => p.Balance), cancellation)
            .ConfigureAwait(false);
        await Ordered("decimal?", expected.Select(p => p.Discount), ordered.Select(p => p.Discount), cancellation)
            .ConfigureAwait(false);
        await Ordered("double", expected.Select(p => p.Score), ordered.Select(p => p.Score), cancellation).ConfigureAwait(false);
        await Ordered("float", expected.Select(p => p.Ratio), ordered.Select(p => p.Ratio), cancellation).ConfigureAwait(false);
        await Ordered("bool", expected.Select(p => p.IsActive), ordered.Select(p => p.IsActive), cancellation)
            .ConfigureAwait(false);
        await Ordered("enum stored as integer", expected.Select(p => p.Level), ordered.Select(p => p.Level), cancellation)
            .ConfigureAwait(false);
        await Ordered("enum stored as text", expected.Select(p => p.Tier), ordered.Select(p => p.Tier), cancellation)
            .ConfigureAwait(false);
        await Ordered("nullable enum stored as integer", expected.Select(p => p.Rank), ordered.Select(p => p.Rank), cancellation)
            .ConfigureAwait(false);
        await Ordered(
                "nullable enum of a PostgreSQL enum type",
                expected.Select(p => p.Mood),
                ordered.Select(p => p.Mood),
                cancellation
            )
            .ConfigureAwait(false);
        await Ordered("Guid", expected.Select(p => p.ExternalId), ordered.Select(p => p.ExternalId), cancellation)
            .ConfigureAwait(false);
        await Ordered("numeric-mapped int", expected.Select(p => p.Units), ordered.Select(p => p.Units), cancellation)
            .ConfigureAwait(false);
        await Ordered(
                "record",
                expected.Select(p => new AqsView(p.Id, p.Name)),
                ordered.Select(p => new AqsView(p.Id, p.Name)),
                cancellation
            )
            .ConfigureAwait(false);

        List<DateTime> created = await ordered.Select(p => p.Created).ToListAsync(cancellation).ConfigureAwait(false);
        List<DateTime> stamps = await ordered.Select(p => p.Stamp).ToListAsync(cancellation).ConfigureAwait(false);
        List<DateTime> days = await ordered.Select(p => p.Day).ToListAsync(cancellation).ConfigureAwait(false);
        Check.True(
            created.SequenceEqual(expected.Select(p => p.Created)) && created.All(c => c.Kind == DateTimeKind.Utc),
            "timestamptz as UTC"
        );
        Check.True(
            stamps.SequenceEqual(expected.Select(p => p.Stamp)) && stamps.All(c => c.Kind == oracle.WallClockKind),
            "timestamp in the provider's wall-clock Kind"
        );
        Check.True(days.SequenceEqual(expected.Select(p => p.Day)), "date");
        List<byte[]?> photos = await ordered.Select(p => p.Photo).ToListAsync(cancellation).ConfigureAwait(false);
        Check.Equal(
            string.Join(",", expected.Select(p => p.Photo is null ? "null" : Convert.ToHexString(p.Photo))),
            string.Join(",", photos.Select(p => p is null ? "null" : Convert.ToHexString(p))),
            "bytea"
        );

        InvalidOperationException value = await Check
            .ThrowsAsync<InvalidOperationException>(
                async () => await ordered.Select(p => p.Discount!.Value).ToListAsync(cancellation).ConfigureAwait(false),
                ".Value of a NULL"
            )
            .ConfigureAwait(false);
        Check.True(
            value.Message.Contains("Discount", StringComparison.Ordinal),
            "the message names the member: " + value.Message
        );
        InvalidOperationException length = await Check
            .ThrowsAsync<InvalidOperationException>(
                async () => await ordered.Select(p => p.Nickname!.Length).ToListAsync(cancellation).ConfigureAwait(false),
                ".Length of a NULL"
            )
            .ConfigureAwait(false);
        Check.True(
            length.Message.Contains("Nickname", StringComparison.Ordinal),
            "the message names the source: " + length.Message
        );
    }

    // ---------------------------------------------------------------- A12

    public static async Task a12_terminal_operators_over_empty_and_boundary_results_follow_linq(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using QueryShop shop = oracle.Context();
        IQueryable<Patron> none = shop.Patrons.Where(p => p.Id > 1000);

        InvalidOperationException first = await Check
            .ThrowsAsync<InvalidOperationException>(
                async () => await none.FirstAsync(cancellation).ConfigureAwait(false),
                "FirstAsync of nothing"
            )
            .ConfigureAwait(false);
        Check.Equal("Sequence contains no elements", first.Message, "FirstAsync message");
        InvalidOperationException single = await Check
            .ThrowsAsync<InvalidOperationException>(
                async () => await none.SingleAsync(cancellation).ConfigureAwait(false),
                "SingleAsync of nothing"
            )
            .ConfigureAwait(false);
        Check.Equal("Sequence contains no elements", single.Message, "SingleAsync message");
        InvalidOperationException two = await Check
            .ThrowsAsync<InvalidOperationException>(
                async () => await shop.Patrons.SingleAsync(cancellation).ConfigureAwait(false),
                "SingleAsync of many"
            )
            .ConfigureAwait(false);
        Check.Equal("Sequence contains more than one element", two.Message, "SingleAsync message for two rows");
        await Check
            .ThrowsAsync<InvalidOperationException>(
                async () => await shop.Patrons.SingleOrDefaultAsync(cancellation).ConfigureAwait(false),
                "SingleOrDefaultAsync of many"
            )
            .ConfigureAwait(false);
        Check.True(await none.FirstOrDefaultAsync(cancellation).ConfigureAwait(false) is null, "FirstOrDefaultAsync of nothing");
        Check.True(
            await none.SingleOrDefaultAsync(cancellation).ConfigureAwait(false) is null,
            "SingleOrDefaultAsync of nothing"
        );

        Check.Equal(0, await none.SumAsync(p => p.Age, cancellation).ConfigureAwait(false), "SumAsync of an empty set (int)");
        Check.Equal(
            0m,
            await none.SumAsync(p => p.Balance, cancellation).ConfigureAwait(false),
            "SumAsync of an empty set (decimal)"
        );
        Check.Equal(
            0m,
            await none.SumAsync(p => p.Discount, cancellation).ConfigureAwait(false) ?? -1m,
            "SumAsync of an empty set (decimal?)"
        );
        await Check
            .ThrowsAsync<InvalidOperationException>(
                async () => await none.MinAsync(p => p.Age, cancellation).ConfigureAwait(false),
                "MinAsync of nothing"
            )
            .ConfigureAwait(false);
        await Check
            .ThrowsAsync<InvalidOperationException>(
                async () => await none.MaxAsync(p => p.Age, cancellation).ConfigureAwait(false),
                "MaxAsync of nothing"
            )
            .ConfigureAwait(false);
        await Check
            .ThrowsAsync<InvalidOperationException>(
                async () => await none.AverageAsync(p => p.Age, cancellation).ConfigureAwait(false),
                "AverageAsync of nothing"
            )
            .ConfigureAwait(false);
        Check.True(
            await none.MaxAsync(p => p.Discount, cancellation).ConfigureAwait(false) is null,
            "MaxAsync of nothing, nullable"
        );
        Check.True(
            await none.MinAsync(p => p.Discount, cancellation).ConfigureAwait(false) is null,
            "MinAsync of nothing, nullable"
        );
        Check.True(
            await none.AverageAsync(p => p.Discount, cancellation).ConfigureAwait(false) is null,
            "AverageAsync of nothing, nullable"
        );

        double average = await shop.Patrons.AverageAsync(p => p.Age, cancellation).ConfigureAwait(false);
        Check.Equal(Rows.Average(p => p.Age), average, "AverageAsync of int is LINQ's double");

        DateTime max = await shop.Patrons.MaxAsync(p => p.Stamp, cancellation).ConfigureAwait(false);
        Check.Equal(Rows.Max(p => p.Stamp), max, "MaxAsync over a timestamp returns the stored value");
        Check.Equal(oracle.WallClockKind, max.Kind, "the Kind of a timestamp maximum");
        DateTime min = await shop.Patrons.MinAsync(p => p.Stamp, cancellation).ConfigureAwait(false);
        Check.Equal(Rows.Min(p => p.Stamp), min, "MinAsync over a timestamp returns the stored value");

        await Check
            .ThrowsAsync<NotSupportedException>(
                async () => await shop.Patrons.MinAsync(p => p.Level, cancellation).ConfigureAwait(false),
                "MinAsync of an enum"
            )
            .ConfigureAwait(false);
        await Check
            .ThrowsAsync<NotSupportedException>(
                async () => await shop.Patrons.MaxAsync(p => p.Tier, cancellation).ConfigureAwait(false),
                "MaxAsync of an enum"
            )
            .ConfigureAwait(false);
    }

    // ---------------------------------------------------------------- A13

    public static async Task a13_wrapped_queries_return_what_linq_to_objects_returns(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using QueryShop shop = oracle.Context();
        IQueryable<Patron> patrons = shop.Patrons;
        int n = 4;
        int a = 1;
        int b = 2;

        Check.Equal(
            Rows.Select(p => p.Age).Distinct().Count(),
            await patrons.Select(p => p.Age).Distinct().CountAsync(cancellation).ConfigureAwait(false),
            "Distinct then CountAsync"
        );
        Check.Equal(
            Rows.Count,
            await patrons.Distinct().CountAsync(cancellation).ConfigureAwait(false),
            "Distinct of entities then CountAsync"
        );
        await Ordered(
                "OrderBy then Take then Where",
                Rows.OrderBy(p => p.Id).Take(n).Where(p => p.Age > 30).Select(p => p.Id),
                patrons.OrderBy(p => p.Id).Take(n).Where(p => p.Age > 30).Select(p => p.Id),
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal(
            Rows.OrderBy(p => p.Id).Skip(n).Count(),
            await patrons.OrderBy(p => p.Id).Skip(n).CountAsync(cancellation).ConfigureAwait(false),
            "OrderBy, Skip, CountAsync"
        );
        await Ordered(
                "Select, Distinct, OrderBy",
                Rows.Select(p => p.Age).Distinct().OrderBy(x => x),
                patrons.Select(p => p.Age).Distinct().OrderBy(x => x),
                cancellation
            )
            .ConfigureAwait(false);
        await Ordered(
                "Take then Skip",
                Rows.OrderBy(p => p.Id).Take(n).Skip(a).Select(p => p.Id),
                patrons.OrderBy(p => p.Id).Take(n).Skip(a).Select(p => p.Id),
                cancellation
            )
            .ConfigureAwait(false);
        await Ordered(
                "Skip then Skip",
                Rows.OrderBy(p => p.Id).Skip(a).Skip(b).Select(p => p.Id),
                patrons.OrderBy(p => p.Id).Skip(a).Skip(b).Select(p => p.Id),
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal(
            Rows.OrderBy(p => p.Id).Take(n).First().Id,
            (await patrons.OrderBy(p => p.Id).Take(n).FirstAsync(cancellation).ConfigureAwait(false)).Id,
            "Take then FirstAsync"
        );
        await Ordered(
                "Select, Take, Skip keeps the order",
                Rows.OrderBy(p => p.Id).Select(p => p.Name).Take(n).Skip(a),
                patrons.OrderBy(p => p.Id).Select(p => p.Name).Take(n).Skip(a),
                cancellation
            )
            .ConfigureAwait(false);
        await Ordered(
                "Select, Take, Where keeps the order",
                Rows.OrderBy(p => p.Id).Select(p => p.Name).Take(n).Where(name => name != "Bo_b"),
                patrons.OrderBy(p => p.Id).Select(p => p.Name).Take(n).Where(name => name != "Bo_b"),
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal(
            Rows.Count,
            await patrons.OrderBy(p => p.Name).CountAsync(cancellation).ConfigureAwait(false),
            "OrderBy by name then CountAsync"
        );
        Check.Equal(
            Rows.OrderBy(p => p.Id).Skip(a).Select(p => p.Age).Sum(),
            await patrons.OrderBy(p => p.Id).Skip(a).Select(p => p.Age).SumAsync(cancellation).ConfigureAwait(false),
            "Skip then SumAsync"
        );
    }

    // ---------------------------------------------------------------- A21

    // ---------------------------------------------------------------- A22

    public static async Task a22_casts_and_typed_parameters_return_the_right_rows(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using QueryShop shop = oracle.Context();
        IQueryable<Patron> patrons = shop.Patrons;
        Mood mood = Mood.Busy;
        string email = "3.PATRON1@EXAMPLE.COM";
        string document = "{\"n\":2}";
        int units = 14;
        DateTime cutoff = new(2026, 1, 3, 0, 0, 0, DateTimeKind.Utc);
        DateTime day = new(2026, 3, 3, 0, 0, 0, oracle.WallClockKind);
        DateTime stamp = new(2026, 2, 3, 0, 0, 0, oracle.WallClockKind);

        await Ids(
                "Take(10).Where over a PostgreSQL enum column",
                Rows.OrderBy(p => p.Id).Take(10).Where(p => p.Mood == mood),
                patrons.OrderBy(p => p.Id).Take(10).Where(p => p.Mood == mood),
                cancellation
            )
            .ConfigureAwait(false);
        await Ids(
                "a citext parameter",
                Rows.Where(p => string.Equals(p.Email, email, StringComparison.OrdinalIgnoreCase)),
                patrons.Where(p => p.Email == email),
                cancellation
            )
            .ConfigureAwait(false);
        // jsonb compares documents, so the unspaced text matches the stored one; the others' Doc compares text.
        Check.Equal(
            oracle.Scope.By(postgres: 1, mysql: 0, sqlserver: 0),
            await patrons.CountAsync(p => p.Doc == document, cancellation).ConfigureAwait(false),
            "a parameter against Doc: jsonb matches the normalised document, longtext the same text only"
        );
        await Ids(
                "a numeric-mapped int parameter",
                Rows.Where(p => p.Units == units),
                patrons.Where(p => p.Units == units),
                cancellation
            )
            .ConfigureAwait(false);
        await Ids(
                "a timestamptz parameter",
                Rows.Where(p => p.Created > cutoff),
                patrons.Where(p => p.Created > cutoff),
                cancellation
            )
            .ConfigureAwait(false);
        await Ids("a timestamp parameter", Rows.Where(p => p.Stamp >= stamp), patrons.Where(p => p.Stamp >= stamp), cancellation)
            .ConfigureAwait(false);
        await Ids("a date parameter", Rows.Where(p => p.Day <= day), patrons.Where(p => p.Day <= day), cancellation)
            .ConfigureAwait(false);
        await Ordered(
                "integer division of a numeric-mapped int in a projection",
                Rows.OrderBy(p => p.Id).Select(p => p.Units / 2),
                patrons.OrderBy(p => p.Id).Select(p => p.Units / 2),
                cancellation
            )
            .ConfigureAwait(false);
        await Ids(
                "integer division of a numeric-mapped int in a filter",
                Rows.Where(p => p.Units / 2 == 3),
                patrons.Where(p => p.Units / 2 == 3),
                cancellation
            )
            .ConfigureAwait(false);
        await Ordered(
                "a PostgreSQL enum column in the select list",
                Rows.OrderBy(p => p.Id).Select(p => p.Mood),
                patrons.OrderBy(p => p.Id).Select(p => p.Mood),
                cancellation
            )
            .ConfigureAwait(false);
        await Ordered(
                "a numeric-mapped int in the select list",
                Rows.OrderBy(p => p.Id).Select(p => p.Units),
                patrons.OrderBy(p => p.Id).Select(p => p.Units),
                cancellation
            )
            .ConfigureAwait(false);
        await Ordered(
                "a date-mapped DateTime in the select list",
                Rows.OrderBy(p => p.Id).Select(p => p.Day),
                patrons.OrderBy(p => p.Id).Select(p => p.Day),
                cancellation
            )
            .ConfigureAwait(false);

        DateTime wrong = new(2026, 1, 3, 0, 0, 0, DateTimeKind.Unspecified);
        ArgumentException kind = await Check
            .ThrowsAsync<ArgumentException>(
                async () => await patrons.Where(p => p.Created > wrong).ToListAsync(cancellation).ConfigureAwait(false),
                "a DateTime of the wrong Kind"
            )
            .ConfigureAwait(false);
        Check.True(kind.Message.Contains("Created", StringComparison.Ordinal), "the message names the column: " + kind.Message);
    }

    // ---------------------------------------------------------------- A23

    public static async Task a23_string_members_match_linq_to_objects_including_wildcards_and_whitespace(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using QueryShop shop = oracle.Context();
        IQueryable<Patron> patrons = shop.Patrons;

        foreach (string probe in new[] { "%", "_", "\\", "b_", "C\\", "100%", "a%b", "Bo", "E", "e" })
        {
            string s = probe;
            await Ids(
                    $"Contains({s})",
                    Rows.Where(p => p.Name.Contains(s, StringComparison.Ordinal)),
                    patrons.Where(p => p.Name.Contains(s)),
                    cancellation
                )
                .ConfigureAwait(false);
            await Ids(
                    $"StartsWith({s})",
                    Rows.Where(p => p.Name.StartsWith(s, StringComparison.Ordinal)),
                    patrons.Where(p => p.Name.StartsWith(s)),
                    cancellation
                )
                .ConfigureAwait(false);
            await Ids(
                    $"EndsWith({s})",
                    Rows.Where(p => p.Name.EndsWith(s, StringComparison.Ordinal)),
                    patrons.Where(p => p.Name.EndsWith(s)),
                    cancellation
                )
                .ConfigureAwait(false);
            await Ids(
                    $"Name == s || StartsWith({s})",
                    Rows.Where(p => p.Name == s || p.Name.StartsWith(s, StringComparison.Ordinal)),
                    patrons.Where(p => p.Name == s || p.Name.StartsWith(s)),
                    cancellation
                )
                .ConfigureAwait(false);
        }

        await Ordered(
                "Length",
                Rows.OrderBy(p => p.Id).Select(p => p.Name.Length),
                patrons.OrderBy(p => p.Id).Select(p => p.Name.Length),
                cancellation
            )
            .ConfigureAwait(false);
        await Ordered(
                "ToLower",
                Rows.OrderBy(p => p.Id).Select(p => p.Name.ToLowerInvariant()),
                patrons.OrderBy(p => p.Id).Select(p => p.Name.ToLower()),
                cancellation
            )
            .ConfigureAwait(false);
        await Ordered(
                "ToUpper",
                Rows.OrderBy(p => p.Id).Select(p => p.Name.ToUpperInvariant()),
                patrons.OrderBy(p => p.Id).Select(p => p.Name.ToUpper()),
                cancellation
            )
            .ConfigureAwait(false);
        await Ordered(
                "Trim removes tabs, newlines and U+3000, the oracle guarding NULL receivers",
                Rows.Where(p => p.Nickname is not null).OrderBy(p => p.Id).Select(p => p.Nickname!.Trim()),
                patrons.Where(p => p.Nickname != null).OrderBy(p => p.Id).Select(p => p.Nickname!.Trim()),
                cancellation
            )
            .ConfigureAwait(false);
        Check.True(
            Rows.Any(p => p.Nickname is not null && p.Nickname.Trim() != p.Nickname),
            "the seed holds a nickname that Trim changes"
        );
        await Ids(
                "Where over Trim",
                Rows.Where(p => p.Nickname is not null && p.Nickname.Trim() == "wide"),
                patrons.Where(p => p.Nickname!.Trim() == "wide"),
                cancellation
            )
            .ConfigureAwait(false);
        await Ids(
                "Length over a nullable column, the oracle guarding NULL receivers",
                Rows.Where(p => p.Nickname is not null && p.Nickname.Length > 3),
                patrons.Where(p => p.Nickname!.Length > 3),
                cancellation
            )
            .ConfigureAwait(false);
    }

    // ---------------------------------------------------------------- A24

    // ---------------------------------------------------------------- A25

    public static async Task a25_enum_comparisons_return_the_right_rows(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using QueryShop shop = oracle.Context();
        IQueryable<Patron> patrons = shop.Patrons;
        Status value = Status.Silver;

        await Ids("integer enum, captured", Rows.Where(p => p.Level == value), patrons.Where(p => p.Level == value), cancellation)
            .ConfigureAwait(false);
        await Ids(
                "integer enum, constant",
                Rows.Where(p => p.Level == Status.Gold),
                patrons.Where(p => p.Level == Status.Gold),
                cancellation
            )
            .ConfigureAwait(false);
        await Ids("integer enum ordering", Rows.Where(p => p.Level >= value), patrons.Where(p => p.Level >= value), cancellation)
            .ConfigureAwait(false);
        await Ids("text enum, captured", Rows.Where(p => p.Tier == value), patrons.Where(p => p.Tier == value), cancellation)
            .ConfigureAwait(false);
        await Ids(
                "text enum, constant",
                Rows.Where(p => p.Tier == Status.Gold),
                patrons.Where(p => p.Tier == Status.Gold),
                cancellation
            )
            .ConfigureAwait(false);
        await Ids("text enum !=", Rows.Where(p => p.Tier != value), patrons.Where(p => p.Tier != value), cancellation)
            .ConfigureAwait(false);
        await Ids("nullable integer enum", Rows.Where(p => p.Rank == value), patrons.Where(p => p.Rank == value), cancellation)
            .ConfigureAwait(false);
        await Ids(
                "(nullable ?? None) == value",
                Rows.Where(p => (p.Rank ?? Status.None) == Status.None),
                patrons.Where(p => (p.Rank ?? Status.None) == Status.None),
                cancellation
            )
            .ConfigureAwait(false);
        await Ids(
                "(nullable ?? None) == captured",
                Rows.Where(p => (p.Rank ?? Status.None) == value),
                patrons.Where(p => (p.Rank ?? Status.None) == value),
                cancellation
            )
            .ConfigureAwait(false);
        Mood busy = Mood.Busy;
        await Ids(
                "nullable text enum of a PostgreSQL enum type",
                Rows.Where(p => p.Mood == busy),
                patrons.Where(p => p.Mood == busy),
                cancellation
            )
            .ConfigureAwait(false);
    }

    // ---------------------------------------------------------------- A29

    public static async Task a29_concatenation_coalesce_conditional_isnullorempty_and_equals_match_linq(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using QueryShop shop = oracle.Context();
        IQueryable<Patron> ordered = shop.Patrons.OrderBy(p => p.Id);
        IEnumerable<Patron> expected = Rows.OrderBy(p => p.Id);
        string eve = "Eve";
        string fallback = "none";

        await Ordered(
                "x + y with a NULL operand as empty",
                expected.Select(p => p.Name + p.Nickname),
                ordered.Select(p => p.Name + p.Nickname),
                cancellation
            )
            .ConfigureAwait(false);
        await Ordered(
                "x + y over a parameter",
                expected.Select(p => p.Nickname + fallback),
                ordered.Select(p => p.Nickname + fallback),
                cancellation
            )
            .ConfigureAwait(false);
        await Ordered(
                "??",
                expected.Select(p => p.Nickname ?? fallback),
                ordered.Select(p => p.Nickname ?? fallback),
                cancellation
            )
            .ConfigureAwait(false);
        await Ordered(
                "?:",
                expected.Select(p => p.IsActive ? p.Age : -p.Age),
                ordered.Select(p => p.IsActive ? p.Age : -p.Age),
                cancellation
            )
            .ConfigureAwait(false);
        await Ids(
                "IsNullOrEmpty",
                Rows.Where(p => string.IsNullOrEmpty(p.Nickname)),
                shop.Patrons.Where(p => string.IsNullOrEmpty(p.Nickname)),
                cancellation
            )
            .ConfigureAwait(false);
        await Ids("Equals", Rows.Where(p => p.Name.Equals(eve)), shop.Patrons.Where(p => p.Name.Equals(eve)), cancellation)
            .ConfigureAwait(false);
        await Ids(
                "string.Equals",
                Rows.Where(p => string.Equals(p.Name, eve)),
                shop.Patrons.Where(p => string.Equals(p.Name, eve)),
                cancellation
            )
            .ConfigureAwait(false);
        await Ids("int.Equals", Rows.Where(p => p.Age.Equals(36)), shop.Patrons.Where(p => p.Age.Equals(36)), cancellation)
            .ConfigureAwait(false);
    }

    // ---------------------------------------------------------------- A30

    public static async Task a30_a_negative_take_returns_no_rows_and_a_negative_skip_skips_none(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using QueryShop shop = oracle.Context();
        int minusOne = -1;

        await Ordered(
                "Take(-1)",
                Rows.OrderBy(p => p.Id).Take(minusOne).Select(p => p.Id),
                shop.Patrons.OrderBy(p => p.Id).Take(minusOne).Select(p => p.Id),
                cancellation
            )
            .ConfigureAwait(false);
        await Ordered(
                "Skip(-1)",
                Rows.OrderBy(p => p.Id).Skip(minusOne).Select(p => p.Id),
                shop.Patrons.OrderBy(p => p.Id).Skip(minusOne).Select(p => p.Id),
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal(
            0,
            (await shop.Patrons.OrderBy(p => p.Id).Take(minusOne).ToListAsync(cancellation).ConfigureAwait(false)).Count,
            "no row"
        );
        Check.Equal(
            Rows.Count,
            (await shop.Patrons.OrderBy(p => p.Id).Skip(minusOne).ToListAsync(cancellation).ConfigureAwait(false)).Count,
            "every row"
        );
    }

    // ---------------------------------------------------------------- A31

    public static async Task a31_a_decimal_comparison_returns_the_right_rows(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using QueryShop shop = oracle.Context();
        decimal bound = 31.5m;
        decimal? discount = 1m;

        await Ids("Balance >= x", Rows.Where(p => p.Balance >= bound), shop.Patrons.Where(p => p.Balance >= bound), cancellation)
            .ConfigureAwait(false);
        await Ids("Balance == x", Rows.Where(p => p.Balance == 31.5m), shop.Patrons.Where(p => p.Balance == bound), cancellation)
            .ConfigureAwait(false);
        await Ids(
                "Discount > x over a nullable decimal",
                Rows.Where(p => p.Discount > discount),
                shop.Patrons.Where(p => p.Discount > discount),
                cancellation
            )
            .ConfigureAwait(false);
        Check.True(Rows.Any(p => p.Balance >= bound) && Rows.Any(p => p.Balance < bound), "the bound splits the seed");
    }

    // ---------------------------------------------------------------- A35

    public static async Task a35_the_readme_query_sample_returns_the_rows_the_readme_states(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                scope.Ddl(
                    "CREATE TABLE \"Books\" (\"Id\" serial PRIMARY KEY, \"Title\" text NOT NULL, \"Year\" integer NOT NULL, \"Price\" numeric)",
                    "CREATE TABLE `Books` (`Id` int AUTO_INCREMENT PRIMARY KEY, `Title` longtext NOT NULL, `Year` int NOT NULL, `Price` decimal(65,28))",
                    "CREATE TABLE [Books] ([Id] int IDENTITY PRIMARY KEY, [Title] nvarchar(max) NOT NULL, [Year] int NOT NULL, [Price] decimal(38,18))"
                ),
                cancellation
            )
            .ConfigureAwait(false);
        await using var db = new AqsLibrary(scope.Options<AqsLibrary>());
        var dune = new AqsBook
        {
            Title = "Dune",
            Year = 1965,
            Price = 9.5m,
        };
        db.Books.AddRange(
            dune,
            new AqsBook { Title = "Neuromancer", Year = 1984 },
            new AqsBook
            {
                Title = "Hyperion",
                Year = 1989,
                Price = 12m,
            }
        );
        await db.SaveChangesAsync(cancellation).ConfigureAwait(false);

        int since = 1980;
        List<AqsListing> recent = await db
            .Books.Where(b => b.Year >= since)
            .OrderBy(b => b.Year)
            .Select(b => new AqsListing(b.Title, b.Year))
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(
            "Neuromancer:1984,Hyperion:1989",
            string.Join(",", recent.Select(l => $"{l.Title}:{l.Year}")),
            "the README's recent listings"
        );
        Check.Equal(
            2,
            await db.Books.CountAsync(b => b.Price != null, cancellation).ConfigureAwait(false),
            "the README's priced count"
        );
        AqsBook first = await db.Books.SingleAsync(b => b.Title == "Dune", cancellation).ConfigureAwait(false);
        Check.True(ReferenceEquals(first, dune), "the tracked instance");
        AqsBook copy = await db.Books.AsNoTracking().OrderBy(b => b.Year).FirstAsync(cancellation).ConfigureAwait(false);
        Check.Equal(EntityState.Detached, db.Entry(copy).State, "the untracked copy");
        List<string> streamed = [];
        await foreach (
            AqsBook book in db.Books.OrderBy(b => b.Id).AsAsyncEnumerable().WithCancellation(cancellation).ConfigureAwait(false)
        )
            streamed.Add(book.Title);
        Check.Equal("Dune,Neuromancer,Hyperion", string.Join(",", streamed), "the README's streamed titles");
    }

    public static async Task a3_null_semantics_follow_linq_to_objects(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using QueryShop shop = oracle.Context();
        IQueryable<Patron> patrons = shop.Patrons;
        string? none = null;
        string eve = "Eve";
        List<string?> withNull = ["Eve", null];
        List<string?> withoutNull = ["Eve", "a%b"];

        await Ids(
                "== between two nullable columns",
                Rows.Where(p => p.Nickname == p.Alias),
                patrons.Where(p => p.Nickname == p.Alias),
                cancellation
            )
            .ConfigureAwait(false);
        await Ids(
                "!= between two nullable columns",
                Rows.Where(p => p.Nickname != p.Alias),
                patrons.Where(p => p.Nickname != p.Alias),
                cancellation
            )
            .ConfigureAwait(false);
        await Ids(
                "== a null parameter",
                Rows.Where(p => p.Nickname == none),
                patrons.Where(p => p.Nickname == none),
                cancellation
            )
            .ConfigureAwait(false);
        await Ids(
                "!= a null parameter",
                Rows.Where(p => p.Nickname != none),
                patrons.Where(p => p.Nickname != none),
                cancellation
            )
            .ConfigureAwait(false);
        await Ids("!= a value", Rows.Where(p => p.Nickname != eve), patrons.Where(p => p.Nickname != eve), cancellation)
            .ConfigureAwait(false);
        await Ids(
                "! over a comparison with a nullable column",
                Rows.Where(p => !(p.Nickname == eve)),
                patrons.Where(p => !(p.Nickname == eve)),
                cancellation
            )
            .ConfigureAwait(false);
        await Ids(
                "! over a nullable decimal comparison",
                Rows.Where(p => !(p.Discount > 1m)),
                patrons.Where(p => !(p.Discount > 1m)),
                cancellation
            )
            .ConfigureAwait(false);
        await Ids(
                "?: over a comparison of two nullable columns",
                Rows.Where(p => (p.Nickname == p.Alias ? 1 : 2) == 1),
                patrons.Where(p => (p.Nickname == p.Alias ? 1 : 2) == 1),
                cancellation
            )
            .ConfigureAwait(false);
        await Ordered(
                "?: selected",
                Rows.OrderBy(p => p.Id).Select(p => p.Nickname == p.Alias ? 1 : 2),
                patrons.OrderBy(p => p.Id).Select(p => p.Nickname == p.Alias ? 1 : 2),
                cancellation
            )
            .ConfigureAwait(false);
        await Ids(
                "!list.Contains(x) with a null element",
                Rows.Where(p => !withNull.Contains(p.Nickname)),
                patrons.Where(p => !withNull.Contains(p.Nickname)),
                cancellation
            )
            .ConfigureAwait(false);
        await Ids(
                "list.Contains(x) with a null element",
                Rows.Where(p => withNull.Contains(p.Nickname)),
                patrons.Where(p => withNull.Contains(p.Nickname)),
                cancellation
            )
            .ConfigureAwait(false);
        await Ids(
                "!list.Contains(x) with no null element returns the NULL rows",
                Rows.Where(p => !withoutNull.Contains(p.Nickname)),
                patrons.Where(p => !withoutNull.Contains(p.Nickname)),
                cancellation
            )
            .ConfigureAwait(false);
        Check.True(
            Rows.Where(p => !withoutNull.Contains(p.Nickname)).Any(p => p.Nickname is null),
            "the seed holds a NULL receiver the negated Contains must return"
        );

        Check.Equal(
            Rows.All(p => p.Nickname != eve),
            await patrons.AllAsync(p => p.Nickname != eve, cancellation).ConfigureAwait(false),
            "AllAsync over rows with NULLs"
        );
        Check.Equal(
            Rows.All(p => p.Alias != "zzz"),
            await patrons.AllAsync(p => p.Alias != "zzz", cancellation).ConfigureAwait(false),
            "AllAsync that holds for every row, NULLs included"
        );
        Check.Equal(
            Rows.All(p => p.Nickname == p.Alias),
            await patrons.AllAsync(p => p.Nickname == p.Alias, cancellation).ConfigureAwait(false),
            "AllAsync over two nullable columns"
        );
    }

    public static async Task a24_contains_over_every_collection_form_returns_what_linq_to_objects_returns(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using QueryShop shop = oracle.Context();
        IQueryable<Patron> patrons = shop.Patrons;
        int[] array = [1, 3, 5];
        List<int> list = [2, 3];
        HashSet<int> set = [4, 6];
        IEnumerable<int> sequence = [1, 2];
        List<Status> levels = [Status.Gold, Status.None];
        List<Status> tiers = [Status.Silver, Status.Bronze];
        Status[] enumArray = [Status.Gold];
        int[] empty = [];
        List<string?> names = ["Eve", null, "Ada"];
        string?[] nullableArray = ["Eve", null];

        await Ids("int[]", Rows.Where(p => array.Contains(p.Id)), patrons.Where(p => array.Contains(p.Id)), cancellation)
            .ConfigureAwait(false);
        await Ids("List<int>", Rows.Where(p => list.Contains(p.Id)), patrons.Where(p => list.Contains(p.Id)), cancellation)
            .ConfigureAwait(false);
        await Ids("HashSet<int>", Rows.Where(p => set.Contains(p.Id)), patrons.Where(p => set.Contains(p.Id)), cancellation)
            .ConfigureAwait(false);
        await Ids(
                "IEnumerable<int>",
                Rows.Where(p => sequence.Contains(p.Id)),
                patrons.Where(p => sequence.Contains(p.Id)),
                cancellation
            )
            .ConfigureAwait(false);
        await Ids(
                "integer enums",
                Rows.Where(p => levels.Contains(p.Level)),
                patrons.Where(p => levels.Contains(p.Level)),
                cancellation
            )
            .ConfigureAwait(false);
        await Ids("text enums", Rows.Where(p => tiers.Contains(p.Tier)), patrons.Where(p => tiers.Contains(p.Tier)), cancellation)
            .ConfigureAwait(false);
        await Ids(
                "an enum array",
                Rows.Where(p => enumArray.Contains(p.Level)),
                patrons.Where(p => enumArray.Contains(p.Level)),
                cancellation
            )
            .ConfigureAwait(false);
        await Ids("an empty array", Rows.Where(p => empty.Contains(p.Id)), patrons.Where(p => empty.Contains(p.Id)), cancellation)
            .ConfigureAwait(false);
        await Ids(
                "a list holding null",
                Rows.Where(p => names.Contains(p.Nickname)),
                patrons.Where(p => names.Contains(p.Nickname)),
                cancellation
            )
            .ConfigureAwait(false);
        await Ids(
                "a nullable array",
                Rows.Where(p => nullableArray.Contains(p.Nickname)),
                patrons.Where(p => nullableArray.Contains(p.Nickname)),
                cancellation
            )
            .ConfigureAwait(false);
        await Ids(
                "Enumerable.Contains(array, x)",
                Rows.Where(p => Enumerable.Contains(array, p.Id)),
                patrons.Where(p => Enumerable.Contains(array, p.Id)),
                cancellation
            )
            .ConfigureAwait(false);

        int[]? missing = null;
        await Check
            .ThrowsAsync<InvalidOperationException>(
                async () => await patrons.Where(p => missing!.Contains(p.Id)).ToListAsync(cancellation).ConfigureAwait(false),
                "a null collection"
            )
            .ConfigureAwait(false);
    }

    public static async Task a21_a_query_in_a_user_transaction_sees_the_rows_the_transaction_inserted(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using QueryShop shop = oracle.Context();
        await using (
            IDbContextTransaction transaction = await shop.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false)
        )
        {
            Patron added = oracle.Stored(Rows[0]);
            added.Id = 500;
            added.Name = "NotYetCommitted";
            shop.Patrons.Add(added);
            await shop.SaveChangesAsync(cancellation).ConfigureAwait(false);

            Check.Equal(
                1,
                await shop.Patrons.CountAsync(p => p.Name == "NotYetCommitted", cancellation).ConfigureAwait(false),
                "the transaction's own query sees its uncommitted row"
            );
            await oracle
                .Scope.UnseenElsewhereAsync(
                    "Patrons",
                    async () =>
                    {
                        await using QueryShop other = oracle.Context();
                        Check.Equal(
                            0,
                            await other.Patrons.CountAsync(p => p.Id == 500, cancellation).ConfigureAwait(false),
                            "another connection does not"
                        );
                    },
                    cancellation
                )
                .ConfigureAwait(false);
            await transaction.RollbackAsync(cancellation).ConfigureAwait(false);
        }
        Check.Equal(
            0,
            await shop.Patrons.CountAsync(p => p.Id == 500, cancellation).ConfigureAwait(false),
            "the row is gone after the rollback"
        );
    }
}
#endif

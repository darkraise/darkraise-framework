#if DATA_DRIVER_POSTGRES
#pragma warning disable CA1304, CA1309, CA1310, CA1311, CA1862 // the oracle compares ordinal strings and the translated side calls the culture members the module maps
using Darkraise.Data.Testing.Query;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

// The QueryOracle rows not yet provider-neutral: a list Contains (MySQL's padded IN list, Task 12) or a save inside a
// user transaction (MySQL savepoints, Task 15). Their classes' other rows are in Behaviour/Orm under the same names.
public static class Querying
{
    private static IReadOnlyList<Patron> Rows => QuerySeed.Rows;

    public static async Task Sees_uncommitted_rows(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using QueryShop shop = oracle.Context();
        await using IDbContextTransaction transaction = await shop
            .Database.BeginTransactionAsync(cancellation)
            .ConfigureAwait(false);
        Patron added = oracle.Stored(Rows[0]);
        added.Id = 99;
        added.Name = "Uncommitted";
        shop.Patrons.Add(added);
        await shop.SaveChangesAsync(cancellation).ConfigureAwait(false);

        List<Patron> found = await shop
            .Patrons.AsNoTracking()
            .Where(p => p.Id == 99)
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(1, found.Count, "rows the transaction inserted");
        Check.Equal("Uncommitted", found[0].Name, "the uncommitted row's name");
        Check.Equal(Rows.Count + 1, await shop.Patrons.CountAsync(cancellation).ConfigureAwait(false), "rows in the transaction");
        await using (QueryShop other = oracle.Context())
        {
            Check.Equal(
                0,
                await other.Patrons.CountAsync(p => p.Id == 99, cancellation).ConfigureAwait(false),
                "another context's rows"
            );
        }

        await transaction.RollbackAsync(cancellation).ConfigureAwait(false);
        Check.Equal(
            0,
            await shop.Patrons.CountAsync(p => p.Id == 99, cancellation).ConfigureAwait(false),
            "rows after the rollback"
        );
    }

    public static async Task Null_semantics_match_linq(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using QueryShop shop = oracle.Context();
        IQueryable<Patron> patrons = shop.Patrons;
        string? noName = null;
        decimal? noDiscount = null;
        string?[] withNull = ["Eve", null];
        string?[] withoutNull = ["Eve", "a%b"];

        // Two nullable columns.
        QueryOracle.SameRows(
            Ids(Rows.Where(p => p.Nickname == p.Alias)),
            await IdsAsync(patrons.Where(p => p.Nickname == p.Alias), cancellation).ConfigureAwait(false),
            "== between two nullable columns"
        );
        QueryOracle.SameRows(
            Ids(Rows.Where(p => p.Nickname != p.Alias)),
            await IdsAsync(patrons.Where(p => p.Nickname != p.Alias), cancellation).ConfigureAwait(false),
            "!= between two nullable columns"
        );

        // A null parameter.
        QueryOracle.SameRows(
            Ids(Rows.Where(p => p.Discount == noDiscount)),
            await IdsAsync(patrons.Where(p => p.Discount == noDiscount), cancellation).ConfigureAwait(false),
            "== a null decimal?"
        );
        QueryOracle.SameRows(
            Ids(Rows.Where(p => p.Nickname != noName)),
            await IdsAsync(patrons.Where(p => p.Nickname != noName), cancellation).ConfigureAwait(false),
            "!= a null string"
        );
        QueryOracle.SameRows(
            Ids(Rows.Where(p => p.Name == noName)),
            await IdsAsync(patrons.Where(p => p.Name == noName), cancellation).ConfigureAwait(false),
            "a required column == a null string"
        );

        // Negations and ordering comparisons over a nullable column.
        QueryOracle.SameRows(
            Ids(Rows.Where(p => !(p.Nickname == "Eve"))),
            await IdsAsync(patrons.Where(p => !(p.Nickname == "Eve")), cancellation).ConfigureAwait(false),
            "! over == with a nullable column"
        );
        QueryOracle.SameRows(
            Ids(Rows.Where(p => !(p.Discount > 1m))),
            await IdsAsync(patrons.Where(p => !(p.Discount > 1m)), cancellation).ConfigureAwait(false),
            "! over > with a nullable column"
        );
        QueryOracle.SameRows(
            Ids(Rows.Where(p => p.Discount < 1m)),
            await IdsAsync(patrons.Where(p => p.Discount < 1m), cancellation).ConfigureAwait(false),
            "< with a nullable column"
        );

        // All over rows with NULLs.
        Check.Equal(
            Rows.All(p => p.Discount >= 0m),
            await patrons.AllAsync(p => p.Discount >= 0m, cancellation).ConfigureAwait(false),
            "AllAsync of >= over a nullable column"
        );
        Check.Equal(
            Rows.All(p => p.Nickname != "zzz"),
            await patrons.AllAsync(p => p.Nickname != "zzz", cancellation).ConfigureAwait(false),
            "AllAsync of != over a nullable column"
        );
        Check.Equal(
            Rows.All(p => p.Nickname == p.Alias || p.Nickname != p.Alias),
            await patrons.AllAsync(p => p.Nickname == p.Alias || p.Nickname != p.Alias, cancellation).ConfigureAwait(false),
            "AllAsync of == or != between two nullable columns"
        );

        // ?: over a nullable test, and a projected predicate.
        QueryOracle.SameRows(
            Ids(Rows.Where(p => (p.Discount > 1m ? p.Age : -p.Age) > 0)),
            await IdsAsync(patrons.Where(p => (p.Discount > 1m ? p.Age : -p.Age) > 0), cancellation).ConfigureAwait(false),
            "?: with a nullable test"
        );
        QueryOracle.SameRows(
            Rows.Select(p => p.Nickname == p.Alias ? 1 : 0),
            await patrons.Select(p => p.Nickname == p.Alias ? 1 : 0).ToListAsync(cancellation).ConfigureAwait(false),
            "projected ?: over two nullable columns"
        );
        QueryOracle.SameRows(
            Rows.Select(p => p.Discount > 1m),
            await patrons.Select(p => p.Discount > 1m).ToListAsync(cancellation).ConfigureAwait(false),
            "projected comparison with a nullable column"
        );

        // Contains with and without a null element.
        QueryOracle.SameRows(
            Ids(Rows.Where(p => withNull.Contains(p.Nickname))),
            await IdsAsync(patrons.Where(p => withNull.Contains(p.Nickname)), cancellation).ConfigureAwait(false),
            "Contains with a null element"
        );
        QueryOracle.SameRows(
            Ids(Rows.Where(p => !withNull.Contains(p.Nickname))),
            await IdsAsync(patrons.Where(p => !withNull.Contains(p.Nickname)), cancellation).ConfigureAwait(false),
            "!Contains with a null element over NULL rows"
        );
        QueryOracle.SameRows(
            Ids(Rows.Where(p => !withoutNull.Contains(p.Nickname))),
            await IdsAsync(patrons.Where(p => !withoutNull.Contains(p.Nickname)), cancellation).ConfigureAwait(false),
            "!Contains with no null element over NULL rows"
        );

        // NULL placement in orderings (decision 16): the string order itself follows the server's collation, so only
        // the positions of the NULL rows are compared for Nickname.
        QueryOracle.SameOrder(
            NullIds(Rows.OrderBy(p => p.Nickname).ThenBy(p => p.Id)),
            NullIds(await patrons.OrderBy(p => p.Nickname).ThenBy(p => p.Id).ToListAsync(cancellation).ConfigureAwait(false)),
            "NULL Nicknames ascending"
        );
        QueryOracle.SameOrder(
            NullIds(Rows.OrderByDescending(p => p.Nickname).ThenBy(p => p.Id)),
            NullIds(
                await patrons.OrderByDescending(p => p.Nickname).ThenBy(p => p.Id).ToListAsync(cancellation).ConfigureAwait(false)
            ),
            "NULL Nicknames descending"
        );
        QueryOracle.SameOrder(
            Ids(Rows.OrderBy(p => p.Discount).ThenBy(p => p.Id)),
            await IdsAsync(patrons.OrderBy(p => p.Discount).ThenBy(p => p.Id), cancellation).ConfigureAwait(false),
            "a nullable decimal ascending"
        );
        QueryOracle.SameOrder(
            Ids(Rows.OrderByDescending(p => p.Discount).ThenBy(p => p.Id)),
            await IdsAsync(patrons.OrderByDescending(p => p.Discount).ThenBy(p => p.Id), cancellation).ConfigureAwait(false),
            "a nullable decimal descending"
        );
        QueryOracle.SameOrder(
            Ids(Rows.OrderBy(p => p.Rank).ThenBy(p => p.Id)),
            await IdsAsync(patrons.OrderBy(p => p.Rank).ThenBy(p => p.Id), cancellation).ConfigureAwait(false),
            "a nullable integer enum ascending"
        );
    }

    private static IEnumerable<int> Ids(IEnumerable<Patron> rows) => rows.Select(p => p.Id);

    private static IEnumerable<int> NullIds(IEnumerable<Patron> rows) => rows.Select(p => p.Nickname is null ? p.Id : 0);

    private static async Task<List<int>> IdsAsync(IQueryable<Patron> query, CancellationToken cancellation) =>
        [.. Ids(await query.ToListAsync(cancellation).ConfigureAwait(false))];
}

public static class QueryingValues
{
    private static IReadOnlyList<Patron> Rows => QuerySeed.Rows;

    public static async Task Collections_match_linq(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using QueryShop shop = oracle.Context();
        IQueryable<Patron> patrons = shop.Patrons;
        int[] ids = [1, 3, 99];
        List<int> list = [2, 4];
        HashSet<int> set = [5, 6];
        IEnumerable<int> sequence = new List<int> { 1, 6 };
        List<Status> levels = [Status.Gold, Status.None];
        List<Status> tiers = [Status.Silver];
        Status[] levelArray = [Status.Bronze];
        int[] none = [];
        int?[] withNull = [1, null];
        Status?[] ranks = [Status.Gold, null];
        Mood?[] moods = [Mood.Busy];
        int[]? missing = null;

        await SameIdsAsync(p => ids.Contains(p.Id), patrons.Where(p => ids.Contains(p.Id)), "int[]", cancellation)
            .ConfigureAwait(false);
        await SameIdsAsync(p => list.Contains(p.Id), patrons.Where(p => list.Contains(p.Id)), "List<int>", cancellation)
            .ConfigureAwait(false);
        await SameIdsAsync(p => set.Contains(p.Id), patrons.Where(p => set.Contains(p.Id)), "HashSet<int>", cancellation)
            .ConfigureAwait(false);
        await SameIdsAsync(
                p => sequence.Contains(p.Id),
                patrons.Where(p => sequence.Contains(p.Id)),
                "IEnumerable<int>",
                cancellation
            )
            .ConfigureAwait(false);
        await SameIdsAsync(
                p => levels.Contains(p.Level),
                patrons.Where(p => levels.Contains(p.Level)),
                "a list of integer enums",
                cancellation
            )
            .ConfigureAwait(false);
        await SameIdsAsync(
                p => tiers.Contains(p.Tier),
                patrons.Where(p => tiers.Contains(p.Tier)),
                "a list of text enums",
                cancellation
            )
            .ConfigureAwait(false);
        await SameIdsAsync(
                p => levelArray.Contains(p.Level),
                patrons.Where(p => levelArray.Contains(p.Level)),
                "an enum array",
                cancellation
            )
            .ConfigureAwait(false);
        await SameIdsAsync(p => none.Contains(p.Id), patrons.Where(p => none.Contains(p.Id)), "an empty array", cancellation)
            .ConfigureAwait(false);
        await SameIdsAsync(
                p => !none.Contains(p.Id),
                patrons.Where(p => !none.Contains(p.Id)),
                "! over an empty array",
                cancellation
            )
            .ConfigureAwait(false);
        await SameIdsAsync(
                p => withNull.Contains(p.Id),
                patrons.Where(p => withNull.Contains(p.Id)),
                "a nullable array holding null",
                cancellation
            )
            .ConfigureAwait(false);
        await SameIdsAsync(
                p => ranks.Contains(p.Rank),
                patrons.Where(p => ranks.Contains(p.Rank)),
                "a nullable enum array holding null over a nullable column",
                cancellation
            )
            .ConfigureAwait(false);
        await SameIdsAsync(
                p => moods.Contains(p.Mood),
                patrons.Where(p => moods.Contains(p.Mood)),
                "an array against a column of a PostgreSQL enum type",
                cancellation
            )
            .ConfigureAwait(false);
        await Check
            .ThrowsAsync<InvalidOperationException>(
                () => patrons.Where(p => missing!.Contains(p.Id)).ToListAsync(cancellation),
                "a null collection"
            )
            .ConfigureAwait(false);
    }

    private static async Task SameIdsAsync(
        Func<Patron, bool> expected,
        IQueryable<Patron> query,
        string what,
        CancellationToken cancellation
    )
    {
        List<Patron> rows = await query.ToListAsync(cancellation).ConfigureAwait(false);
        QueryOracle.SameRows(Rows.Where(expected).Select(p => p.Id), rows.Select(p => p.Id), what);
    }
}

public static class LinqQueriesServerAcceptance
{
    private static IReadOnlyList<Patron> Rows => QuerySeed.Rows;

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
            await using (QueryShop other = oracle.Context())
                Check.Equal(
                    0,
                    await other.Patrons.CountAsync(p => p.Id == 500, cancellation).ConfigureAwait(false),
                    "another connection does not"
                );
            await transaction.RollbackAsync(cancellation).ConfigureAwait(false);
        }
        Check.Equal(
            0,
            await shop.Patrons.CountAsync(p => p.Id == 500, cancellation).ConfigureAwait(false),
            "the row is gone after the rollback"
        );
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

    private static async Task Ordered<T>(
        string what,
        IEnumerable<T> expected,
        IQueryable<T> query,
        CancellationToken cancellation
    ) => QueryOracle.SameOrder(expected, await query.ToListAsync(cancellation).ConfigureAwait(false), what);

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
}
#endif

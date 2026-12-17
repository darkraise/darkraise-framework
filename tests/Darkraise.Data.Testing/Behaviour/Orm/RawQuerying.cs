#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
using System.Globalization;
using System.Runtime.CompilerServices;
using Darkraise.Data.Drivers;
using Darkraise.Data.Query;
using Darkraise.Data.Testing.Query;
using Darkraise.Logging;

namespace Darkraise.Data.Testing.Behaviour.Orm;

// Raw SQL over the seeded Patrons table, compared with LINQ to Objects over QuerySeed.Rows. An uncomposed text applies
// no read cast, so the uncomposed rows read RawOracle's view patron_rows, whose columns are in an order unlike the
// model's (on PostgreSQL also cast to what the driver reads uncast). Each text is PostgreSQL's, with its double quotes
// turned to backticks on MySQL (T), unless the two differ in more than quoting. Projections are constructor calls: an
// anonymous type's tree raises IL2026 in the NativeAOT host.
public static class RawQuerying
{
    private static IReadOnlyList<Patron> Rows => QuerySeed.Rows;

    public static async Task FromSql_tracks_and_parameterizes(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await RawOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        ServerScope scope = oracle.Scope;
        var log = new QsLog();
        int age = 30;
        await using (RawBookContext db = Context(oracle, log))
        {
            List<Patron> found = await db
                .Patrons.FromSql(F(scope, "SELECT * FROM patron_rows WHERE \"Age\" > {0}", age))
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            QueryOracle.SameRows(Ids(Rows.Where(p => p.Age > age)), Ids(found), "FromSql rows");
            Check.True(found.All(p => db.StateManager.Find(p) is not null), "FromSql tracks its rows");
            string text = LastCommand(log);
            Check.True(
                text.Contains(T(scope, "WHERE \"Age\" > ") + P(scope, 1), StringComparison.Ordinal),
                $"the hole is sent as a placeholder: {text}"
            );
        }

        await using (RawBookContext db = Context(oracle))
        {
            List<Patron> found = await db
                .Patrons.FromSql(F(scope, "SELECT * FROM patron_rows WHERE \"Age\" > {0}", age))
                .AsNoTracking()
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            QueryOracle.SameRows(Ids(Rows.Where(p => p.Age > age)), Ids(found), "FromSql rows with AsNoTracking");
            Check.True(found.All(p => db.StateManager.Find(p) is null), "AsNoTracking leaves the rows untracked");
        }
    }

    public static async Task FromSqlRaw_orders_arguments_and_braces(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await RawOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        ServerScope scope = oracle.Scope;
        var log = new QsLog();
        await using RawBookContext db = Context(oracle, log);
        IEnumerable<int> expected = Ids(Rows.Where(p => p.Age > 30 && p.Name != "Eve"));

        List<Patron> ordered = await db
            .Patrons.FromSqlRaw(T(scope, "SELECT * FROM patron_rows WHERE \"Age\" > {0} AND \"Name\" <> {1}"), 30, "Eve")
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        QueryOracle.SameRows(expected, Ids(ordered), "FromSqlRaw with {0} then {1}");
        string text = LastCommand(log);
        Check.True(
            text.Contains(T(scope, $"WHERE \"Age\" > {P(scope, 1)} AND \"Name\" <> {P(scope, 2)}"), StringComparison.Ordinal),
            $"the holes in placeholder order: {text}"
        );

        // PostgreSQL numbers the holes by first appearance; MySQL sends one ? per hole in text order.
        List<Patron> swapped = await db
            .Patrons.FromSqlRaw(T(scope, "SELECT * FROM patron_rows WHERE \"Name\" <> {1} AND \"Age\" > {0}"), 30, "Eve")
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        QueryOracle.SameRows(expected, Ids(swapped), "FromSqlRaw with {1} before {0}");
        text = LastCommand(log);
        Check.True(
            text.Contains(T(scope, $"WHERE \"Name\" <> {P(scope, 1)} AND \"Age\" > {P(scope, 2)}"), StringComparison.Ordinal),
            $"the holes numbered by first appearance: {text}"
        );

        // {1} is written first, so it is sent first: 3 - 10. MySQL types arithmetic on bare placeholders as DOUBLE when it
        // prepares the statement, so its text casts the difference back to an integer.
        List<int> difference = await db
            .Database.SqlQueryRaw<int>(
                scope.Ddl(
                    "SELECT {1} - {0} AS \"Value\"",
                    "SELECT CAST({1} - {0} AS SIGNED) AS `Value`",
                    "SELECT {1} - {0} AS [Value]"
                ),
                10,
                3
            )
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        QueryOracle.SameOrder([-7], difference, "SqlQueryRaw sends each argument in placeholder order");

        List<string> literal = await db
            .Database.SqlQueryRaw<string>(
                scope.Ddl("SELECT '{{x}}'::text AS \"Value\"", "SELECT '{{x}}' AS `Value`", "SELECT '{{x}}' AS [Value]")
            )
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        QueryOracle.SameOrder(["{x}"], literal, "{{ and }} reach the server as single braces");
        List<string> around = await db
            .Database.SqlQueryRaw<string>(
                scope.Ddl(
                    "SELECT '{{' || {0} || '}}' AS \"Value\"",
                    "SELECT CONCAT('{{', {0}, '}}') AS `Value`",
                    "SELECT CONCAT('{{', {0}, '}}') AS [Value]"
                ),
                "y"
            )
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        QueryOracle.SameOrder(["{y}"], around, "braces around a hole");
    }

    public static async Task Composed_matches_linq(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await RawOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        ServerScope scope = oracle.Scope;
        var log = new QsLog();
        await using RawBookContext db = Context(oracle, log);
        int min = 20;
        long points = 5_000;
        IQueryable<Patron> patrons = db.Patrons.FromSql(F(scope, "SELECT * FROM \"Patrons\" WHERE \"Age\" > {0}", min));
        Patron[] rows = [.. Rows.Where(p => p.Age > min)];

        QueryOracle.SameRows(
            Ids(rows.Where(p => p.IsActive || p.Points > points)),
            await IdsAsync(patrons.Where(p => p.IsActive || p.Points > points), cancellation).ConfigureAwait(false),
            "Where"
        );
        string text = LastCommand(log);
        bool second = text.Contains(scope.Ddl("$2", "`t0`.`Points` > ?", "@p1"), StringComparison.Ordinal);
        Check.True(
            text.Contains(
                T(scope, $"FROM (SELECT * FROM \"Patrons\" WHERE \"Age\" > {P(scope, 1)}) AS \"t0\""),
                StringComparison.Ordinal
            ) && second,
            $"the raw text is the derived table and the composed value the second parameter: {text}"
        );

        QueryOracle.SameOrder(
            Ids(rows.OrderByDescending(p => p.Age).ThenBy(p => p.Id)),
            await IdsAsync(patrons.OrderByDescending(p => p.Age).ThenBy(p => p.Id), cancellation).ConfigureAwait(false),
            "OrderByDescending then ThenBy"
        );
        QueryOracle.SameOrder(
            Ids(rows.OrderBy(p => p.Id).Skip(1).Take(2)),
            await IdsAsync(patrons.OrderBy(p => p.Id).Skip(1).Take(2), cancellation).ConfigureAwait(false),
            "Skip then Take"
        );
        QueryOracle.SameRows(
            rows.Select(p => p.Name),
            await patrons.Select(p => p.Name).ToListAsync(cancellation).ConfigureAwait(false),
            "Select of a column"
        );
        QueryOracle.SameRows(
            rows.Select(p => (p.Id, p.Age * 2)),
            (await patrons.Select(p => new IdValue(p.Id, p.Age * 2)).ToListAsync(cancellation).ConfigureAwait(false)).Select(p =>
                (p.Id, p.Value)
            ),
            "Select of a constructor"
        );
        Check.Equal(
            rows.OrderBy(p => p.Age).ThenBy(p => p.Id).First().Id,
            (await patrons.OrderBy(p => p.Age).ThenBy(p => p.Id).FirstAsync(cancellation).ConfigureAwait(false)).Id,
            "First"
        );
        Check.True(
            await patrons.FirstOrDefaultAsync(p => p.Age > 1000, cancellation).ConfigureAwait(false) is null,
            "FirstOrDefault of no row"
        );
        Check.Equal(rows.Length, await patrons.CountAsync(cancellation).ConfigureAwait(false), "Count");
        Check.Equal(
            rows.Count(p => p.IsActive),
            await patrons.CountAsync(p => p.IsActive, cancellation).ConfigureAwait(false),
            "Count with a predicate"
        );
        Check.Equal(
            rows.Any(p => p.Age > 60),
            await patrons.AnyAsync(p => p.Age > 60, cancellation).ConfigureAwait(false),
            "Any of a row"
        );
        Check.Equal(
            rows.Any(p => p.Age > 100),
            await patrons.AnyAsync(p => p.Age > 100, cancellation).ConfigureAwait(false),
            "Any of no row"
        );
    }

    public static async Task Uncomposed_reads_by_name(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await RawOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        ServerScope scope = oracle.Scope;
        await using RawBookContext db = Context(oracle);

        List<Patron> reordered = await db
            .Patrons.FromSql($"SELECT * FROM patron_rows")
            .AsNoTracking()
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        QueryOracle.SameRows(Rows.Select(Describe), reordered.Select(Describe), "a column list in another order");
        // MySQL takes an unqualified * only as the first select item.
        List<Patron> extra = await db
            .Patrons.FromSql(
                F(
                    scope,
                    scope.Ddl(
                        "SELECT 0 AS \"Extra\", *, 'x' AS \"Other\" FROM patron_rows",
                        "SELECT 0 AS `Extra`, patron_rows.*, 'x' AS `Other` FROM patron_rows",
                        "SELECT 0 AS [Extra], *, 'x' AS [Other] FROM patron_rows"
                    )
                )
            )
            .AsNoTracking()
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        QueryOracle.SameRows(Rows.Select(Describe), extra.Select(Describe), "extra columns");

        InvalidOperationException missing = await Check
            .ThrowsAsync<InvalidOperationException>(
                () =>
                    db
                        .Database.SqlQuery<TitleYear>(F(scope, "SELECT \"Name\" AS \"Title\" FROM \"Patrons\""))
                        .ToListAsync(cancellation),
                "a mapped column missing from the result"
            )
            .ConfigureAwait(false);
        Check.Equal(NoColumn(scope, "Year"), missing.Message, "the missing column's message");

        if (scope.By(postgres: false, mysql: true, sqlserver: true))
        {
            // Only PostgreSQL folds an unquoted alias, so AS Value is read by name, uncomposed and composed.
            List<int> ages = await db
                .Database.SqlQuery<int>(F(scope, "SELECT \"Age\" AS Value FROM \"Patrons\""))
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            QueryOracle.SameRows(Rows.Select(p => p.Age), ages, "an unquoted alias, uncomposed");
            List<int> older = await db
                .Database.SqlQuery<int>(F(scope, "SELECT \"Age\" AS Value FROM \"Patrons\""))
                .Where(v => v > 30)
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            QueryOracle.SameRows(Rows.Where(p => p.Age > 30).Select(p => p.Age), older, "an unquoted alias, composed");
            return;
        }

        // AS Value is folded to value by the server.
        InvalidOperationException folded = await Check
            .ThrowsAsync<InvalidOperationException>(
                () => db.Database.SqlQuery<int>($"SELECT \"Age\" AS Value FROM \"Patrons\"").ToListAsync(cancellation),
                "an unquoted alias, uncomposed"
            )
            .ConfigureAwait(false);
        Check.Equal(NoColumn(scope, "Value"), folded.Message, "the folded alias's message, uncomposed");
        DatabaseException composed = await Check
            .ThrowsAsync<DatabaseException>(
                () =>
                    db
                        .Database.SqlQuery<int>($"SELECT \"Age\" AS Value FROM \"Patrons\"")
                        .Where(v => v > 30)
                        .ToListAsync(cancellation),
                "an unquoted alias, composed"
            )
            .ConfigureAwait(false);
        DatabaseServerException reported = ServerError(composed);
        Check.Equal("42703", reported.SqlState, "the composed query's SQLSTATE (undefined column)");
        Check.True(
            reported.MessageText?.Contains("Value", StringComparison.Ordinal) == true,
            $"the server names the column: {reported.MessageText}"
        );
    }

    public static async Task Cache_and_null_hole(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await RawOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        ServerScope scope = oracle.Scope;
        await using RawBookContext db = Context(oracle);
        QueryCache cache = db.GetQueries();
        string tag = Tag(oracle);
        long misses = cache.Misses;
        long hits = cache.Hits;
        int texts = cache.TextCount;

        QueryOracle.SameOrder([36], await AgeAsync(db, scope, tag, 1, cancellation).ConfigureAwait(false), "the age of row 1");
        QueryOracle.SameOrder([17], await AgeAsync(db, scope, tag, 2, cancellation).ConfigureAwait(false), "the age of row 2");
        Check.Equal(misses + 1, cache.Misses, "translations of one text with two values");
        Check.Equal(hits + 1, cache.Hits, "cache hits of the second value");
        Check.Equal(texts + 1, cache.TextCount, "texts held for one raw text");

        QueryOracle.SameOrder([52], await AgeAsync(db, scope, tag, 3L, cancellation).ConfigureAwait(false), "the age of row 3");
        Check.Equal(misses + 2, cache.Misses, "a hole of another type is another cache entry");
        QueryOracle.SameOrder(
            [61],
            await db
                .Database.SqlQuery<int>(
                    F(scope, $"SELECT \"Age\" AS \"Value\" FROM \"Patrons\" WHERE {{0}} = \"Id\" /* {tag} */", 6)
                )
                .ToListAsync(cancellation)
                .ConfigureAwait(false),
            "the age of row 6"
        );
        Check.Equal(misses + 3, cache.Misses, "another text is another cache entry");

        string? nickname = null;
        QueryOracle.SameOrder(
            [Rows.Count(p => p.Nickname is null)],
            await NicknamedAsync(db, scope, nickname, cancellation).ConfigureAwait(false),
            "a null hole, its type inferred by the server"
        );
        nickname = "Eve";
        QueryOracle.SameOrder(
            [Rows.Count(p => p.Nickname == "Eve")],
            await NicknamedAsync(db, scope, nickname, cancellation).ConfigureAwait(false),
            "the same text with a string hole"
        );
    }

    public static async Task SqlQuery_types(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await RawOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        ServerScope scope = oracle.Scope;
        await using RawBookContext db = Context(oracle);

        List<TitleYear> pairs = await db
            .Database.SqlQuery<TitleYear>(F(scope, "SELECT \"Name\" AS \"Title\", \"Age\" AS \"Year\" FROM \"Patrons\""))
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        QueryOracle.SameRows(Rows.Select(p => (p.Name, p.Age)), pairs.Select(t => (t.Title, t.Year)), "an ad hoc row type");
        List<TitleYear> older = await db
            .Database.SqlQuery<TitleYear>(F(scope, "SELECT \"Name\" AS \"Title\", \"Age\" AS \"Year\" FROM \"Patrons\""))
            .Where(t => t.Year > 30)
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        QueryOracle.SameRows(
            Rows.Where(p => p.Age > 30).Select(p => p.Name),
            older.Select(t => t.Title),
            "an ad hoc row type, composed"
        );

        List<BookStat> stats = await db
            .Database.SqlQuery<BookStat>(F(scope, "SELECT \"Name\" AS title_text, \"Age\" AS \"Copies\" FROM \"Patrons\""))
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        QueryOracle.SameRows(
            Rows.Select(p => (p.Name, p.Age)),
            stats.Select(s => (s.Title, s.Copies)),
            "a keyless type through its column name title_text"
        );

        List<int> ages = await db
            .Database.SqlQuery<int>(F(scope, "SELECT \"Age\" AS \"Value\" FROM \"Patrons\""))
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        QueryOracle.SameRows(Rows.Select(p => p.Age), ages, "a scalar from the column Value");

        // A30: SqlQuery over a keyed model entity tracks nothing either.
        List<Patron> entities = await db
            .Database.SqlQuery<Patron>($"SELECT * FROM patron_rows")
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        QueryOracle.SameRows(Rows.Select(Describe), entities.Select(Describe), "a keyed model entity through SqlQuery");
        Check.True(
            pairs.Concat<object>(older).Concat(stats).Concat(entities).All(row => db.StateManager.Find(row) is null),
            "SqlQuery tracks no result"
        );
    }

    public static async Task Keyless_view(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await RawOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using RawBookContext db = Context(oracle);

        List<BookStat> stats = await db.BookStats.ToListAsync(cancellation).ConfigureAwait(false);
        QueryOracle.SameRows(Rows.Select(p => (p.Name, p.Age)), stats.Select(s => (s.Title, s.Copies)), "the view's rows");
        List<BookStat> older = await db.BookStats.Where(s => s.Copies > 30).ToListAsync(cancellation).ConfigureAwait(false);
        QueryOracle.SameRows(
            Rows.Where(p => p.Age > 30).Select(p => p.Name),
            older.Select(s => s.Title),
            "the view's rows, filtered"
        );
        var projected = await db
            .BookStats.Select(s => new StatCopies(s, s.Copies))
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        QueryOracle.SameRows(
            Rows.Select(p => (p.Name, p.Age)),
            projected.Select(p => (p.Stat.Title, p.Copies)),
            "a keyless entity inside a projection"
        );
        Check.True(
            stats.Concat(older).Concat(projected.Select(p => p.Stat)).All(stat => db.StateManager.Find(stat) is null),
            "a keyless set queried without AsNoTracking tracks nothing"
        );
    }

    /// <summary>The raw SQL rows' context over <paramref name="oracle"/>'s scope, logging to <paramref name="logger"/>.</summary>
    internal static RawBookContext Context(QueryOracle oracle, ISimpleLogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(oracle);
        return new RawBookContext(
            oracle.Scope.Options<RawBookContext>(builder =>
            {
                if (logger is not null)
                    builder.UseLogger(logger);
            })
        );
    }

    // Every column but Created, whose timestamp with time zone reads back in UTC however it was seeded; decimals by value,
    // since numeric(12,2) reads back with two decimal places.
    /// <summary>A seeded or read row as text, for comparing rows read back with the seed.</summary>
    internal static string Describe(Patron p) =>
        string.Join(
            '|',
            new object?[]
            {
                p.Id,
                p.Name,
                p.Nickname,
                p.Alias,
                p.Age,
                p.Qty,
                p.Points,
                (double)p.Balance,
                (double?)p.Discount,
                p.Score,
                p.Ratio,
                p.IsActive,
                p.Level,
                p.Tier,
                p.Rank,
                p.Mood,
                p.Stamp.Ticks,
                p.Day.Ticks,
                p.Units,
                p.Email,
                p.ExternalId,
                p.Photo is null ? "null" : Convert.ToHexString(p.Photo),
            }.Select(value => Convert.ToString(value, CultureInfo.InvariantCulture))
        );

    private static string T(ServerScope scope, string postgres) => scope.Quoted(postgres);

    private static FormattableString F(ServerScope scope, string postgres, params object?[] arguments) =>
        FormattableStringFactory.Create(T(scope, postgres), arguments);

    // The n-th placeholder as the command text shows it.
    private static string P(ServerScope scope, int n) => scope.Ddl("$" + n, "?", "@p" + (n - 1));

    // The built model, and so its query cache, is shared by every run of the row: the tag makes the text this run's.
    private static string Tag(QueryOracle oracle) => oracle.Scope.Home;

    private static Task<List<int>> AgeAsync<TId>(
        RawBookContext db,
        ServerScope scope,
        string tag,
        TId id,
        CancellationToken cancellation
    )
        where TId : notnull =>
        db
            .Database.SqlQuery<int>(
                F(scope, $"SELECT \"Age\" AS \"Value\" FROM \"Patrons\" WHERE \"Id\" = {{0}} /* {tag} */", id)
            )
            .ToListAsync(cancellation);

    private static Task<List<int>> NicknamedAsync(
        RawBookContext db,
        ServerScope scope,
        string? nickname,
        CancellationToken cancellation
    )
    {
        FormattableString counted = scope.By<FormattableString>(
            $"SELECT count(*)::integer AS \"Value\" FROM \"Patrons\" WHERE \"Nickname\" IS NOT DISTINCT FROM {nickname}",
            $"SELECT count(*) AS `Value` FROM `Patrons` WHERE `Nickname` <=> {nickname}",
            $"SELECT count(*) AS [Value] FROM [Patrons] WHERE [Nickname] IS NOT DISTINCT FROM {nickname}"
        );
        return db.Database.SqlQuery<int>(counted).ToListAsync(cancellation);
    }

    private static string LastCommand(QsLog log) =>
        log.Lines(LogLevel.Information).LastOrDefault(line => line.StartsWith("Executed", StringComparison.Ordinal))
        ?? throw new BehaviourFailedException("no command was logged");

    private static string NoColumn(ServerScope scope, string name) =>
        scope.Ddl(
            $"The result has no column named {name}; PostgreSQL folds an unquoted alias to lower case, so write AS \"{name}\".",
            $"The result has no column named {name}; select it with AS `{name}`, in the same case.",
            $"The result has no column named {name}; select it with AS [{name}], in the same case."
        );

    private static DatabaseServerException ServerError(Exception error)
    {
        for (Exception? current = error; current is not null; current = current.InnerException)
        {
            if (current is DatabaseServerException server)
                return server;
        }
        throw new BehaviourFailedException($"{error.GetType().Name} carries no server error: {error.Message}");
    }

    private static IEnumerable<int> Ids(IEnumerable<Patron> rows) => rows.Select(p => p.Id);

    private static async Task<List<int>> IdsAsync(IQueryable<Patron> query, CancellationToken cancellation) =>
        [.. Ids(await query.ToListAsync(cancellation).ConfigureAwait(false))];

    private sealed record IdValue(int Id, int Value);

    private sealed record StatCopies(BookStat Stat, int Copies);
}
#endif

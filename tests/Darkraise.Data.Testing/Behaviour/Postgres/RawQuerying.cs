#if DATA_DRIVER_POSTGRES
using System.Globalization;
using System.Runtime.CompilerServices;
using Darkraise.Data.Drivers;
using Darkraise.Data.Query;
using Darkraise.Data.Testing.Query;
using Darkraise.Logging;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

// Raw SQL over the seeded Patrons table, compared with LINQ to Objects over QuerySeed.Rows. An uncomposed text applies
// no read cast, so the uncomposed rows read the view patron_rows, which casts the columns the driver reads only through
// a cast and lists them in an order unlike the model's; patron_citext is the same view with Email left citext (A32).
public static class RawQuerying
{
    private static IReadOnlyList<Patron> Rows => QuerySeed.Rows;

    public static async Task FromSql_tracks_and_parameterizes(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await SetUpAsync(server, cancellation).ConfigureAwait(false);
        var log = new QsLog();
        int age = 30;
        await using (RawBookContext db = Context(oracle, log))
        {
            List<Patron> found = await db
                .Patrons.FromSql($"SELECT * FROM patron_rows WHERE \"Age\" > {age}")
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            QueryOracle.SameRows(Ids(Rows.Where(p => p.Age > age)), Ids(found), "FromSql rows");
            Check.True(found.All(p => db.StateManager.Find(p) is not null), "FromSql tracks its rows");
            string text = LastCommand(log);
            Check.True(text.Contains("WHERE \"Age\" > $1", StringComparison.Ordinal), $"the hole is sent as $1: {text}");
        }

        await using (RawBookContext db = Context(oracle))
        {
            List<Patron> found = await db
                .Patrons.FromSql($"SELECT * FROM patron_rows WHERE \"Age\" > {age}")
                .AsNoTracking()
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            QueryOracle.SameRows(Ids(Rows.Where(p => p.Age > age)), Ids(found), "FromSql rows with AsNoTracking");
            Check.True(found.All(p => db.StateManager.Find(p) is null), "AsNoTracking leaves the rows untracked");
        }
    }

    public static async Task FromSqlRaw_orders_arguments_and_braces(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await SetUpAsync(server, cancellation).ConfigureAwait(false);
        var log = new QsLog();
        await using RawBookContext db = Context(oracle, log);
        IEnumerable<int> expected = Ids(Rows.Where(p => p.Age > 30 && p.Name != "Eve"));

        List<Patron> ordered = await db
            .Patrons.FromSqlRaw("SELECT * FROM patron_rows WHERE \"Age\" > {0} AND \"Name\" <> {1}", 30, "Eve")
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        QueryOracle.SameRows(expected, Ids(ordered), "FromSqlRaw with {0} then {1}");
        string text = LastCommand(log);
        Check.True(
            text.Contains("WHERE \"Age\" > $1 AND \"Name\" <> $2", StringComparison.Ordinal),
            $"the holes in placeholder order: {text}"
        );

        List<Patron> swapped = await db
            .Patrons.FromSqlRaw("SELECT * FROM patron_rows WHERE \"Name\" <> {1} AND \"Age\" > {0}", 30, "Eve")
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        QueryOracle.SameRows(expected, Ids(swapped), "FromSqlRaw with {1} before {0}");
        text = LastCommand(log);
        Check.True(
            text.Contains("WHERE \"Name\" <> $1 AND \"Age\" > $2", StringComparison.Ordinal),
            $"the holes numbered by first appearance: {text}"
        );

        // {1} is written first, so it is $1: 3 - 10.
        List<int> difference = await db
            .Database.SqlQueryRaw<int>("SELECT {1} - {0} AS \"Value\"", 10, 3)
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        QueryOracle.SameOrder([-7], difference, "SqlQueryRaw sends each argument in placeholder order");

        List<string> literal = await db
            .Database.SqlQueryRaw<string>("SELECT '{{x}}'::text AS \"Value\"")
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        QueryOracle.SameOrder(["{x}"], literal, "{{ and }} reach the server as single braces");
        List<string> around = await db
            .Database.SqlQueryRaw<string>("SELECT '{{' || {0} || '}}' AS \"Value\"", "y")
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        QueryOracle.SameOrder(["{y}"], around, "braces around a hole");
    }

    public static async Task Composed_matches_linq(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await SetUpAsync(server, cancellation).ConfigureAwait(false);
        var log = new QsLog();
        await using RawBookContext db = Context(oracle, log);
        int min = 20;
        long points = 5_000;
        IQueryable<Patron> patrons = db.Patrons.FromSql($"SELECT * FROM \"Patrons\" WHERE \"Age\" > {min}");
        Patron[] rows = [.. Rows.Where(p => p.Age > min)];

        QueryOracle.SameRows(
            Ids(rows.Where(p => p.IsActive || p.Points > points)),
            await IdsAsync(patrons.Where(p => p.IsActive || p.Points > points), cancellation).ConfigureAwait(false),
            "Where"
        );
        string text = LastCommand(log);
        Check.True(
            text.Contains("FROM (SELECT * FROM \"Patrons\" WHERE \"Age\" > $1) AS \"t0\"", StringComparison.Ordinal)
                && text.Contains("$2", StringComparison.Ordinal),
            $"the raw text is the derived table and the composed value $2: {text}"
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
            (await patrons.Select(p => new { p.Id, Twice = p.Age * 2 }).ToListAsync(cancellation).ConfigureAwait(false)).Select(
                p => (p.Id, p.Twice)
            ),
            "Select of an anonymous type"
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
        await using QueryOracle oracle = await SetUpAsync(server, cancellation).ConfigureAwait(false);
        await using RawBookContext db = Context(oracle);

        List<Patron> reordered = await db
            .Patrons.FromSql($"SELECT * FROM patron_rows")
            .AsNoTracking()
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        QueryOracle.SameRows(Rows.Select(Describe), reordered.Select(Describe), "a column list in another order");
        List<Patron> extra = await db
            .Patrons.FromSql($"SELECT 0 AS \"Extra\", *, 'x' AS \"Other\" FROM patron_rows")
            .AsNoTracking()
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        QueryOracle.SameRows(Rows.Select(Describe), extra.Select(Describe), "extra columns");

        InvalidOperationException missing = await Check
            .ThrowsAsync<InvalidOperationException>(
                () => db.Database.SqlQuery<TitleYear>($"SELECT \"Name\" AS \"Title\" FROM \"Patrons\"").ToListAsync(cancellation),
                "a mapped column missing from the result"
            )
            .ConfigureAwait(false);
        Check.Equal(NoColumn("Year"), missing.Message, "the missing column's message");

        // AS Value is folded to value by the server.
        InvalidOperationException folded = await Check
            .ThrowsAsync<InvalidOperationException>(
                () => db.Database.SqlQuery<int>($"SELECT \"Age\" AS Value FROM \"Patrons\"").ToListAsync(cancellation),
                "an unquoted alias, uncomposed"
            )
            .ConfigureAwait(false);
        Check.Equal(NoColumn("Value"), folded.Message, "the folded alias's message, uncomposed");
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
        await using QueryOracle oracle = await SetUpAsync(server, cancellation).ConfigureAwait(false);
        await using RawBookContext db = Context(oracle);
        QueryCache cache = db.GetQueries();
        string tag = oracle.Scope.Schema;
        long misses = cache.Misses;
        long hits = cache.Hits;
        int texts = cache.TextCount;

        QueryOracle.SameOrder([36], await AgeAsync(db, tag, 1, cancellation).ConfigureAwait(false), "the age of row 1");
        QueryOracle.SameOrder([17], await AgeAsync(db, tag, 2, cancellation).ConfigureAwait(false), "the age of row 2");
        Check.Equal(misses + 1, cache.Misses, "translations of one text with two values");
        Check.Equal(hits + 1, cache.Hits, "cache hits of the second value");
        Check.Equal(texts + 1, cache.TextCount, "texts held for one raw text");

        QueryOracle.SameOrder([52], await AgeAsync(db, tag, 3L, cancellation).ConfigureAwait(false), "the age of row 3");
        Check.Equal(misses + 2, cache.Misses, "a hole of another type is another cache entry");
        QueryOracle.SameOrder(
            [61],
            await db
                .Database.SqlQuery<int>(
                    FormattableStringFactory.Create(
                        $"SELECT \"Age\" AS \"Value\" FROM \"Patrons\" WHERE {{0}} = \"Id\" /* {tag} */",
                        6
                    )
                )
                .ToListAsync(cancellation)
                .ConfigureAwait(false),
            "the age of row 6"
        );
        Check.Equal(misses + 3, cache.Misses, "another text is another cache entry");

        string? nickname = null;
        QueryOracle.SameOrder(
            [Rows.Count(p => p.Nickname is null)],
            await NicknamedAsync(db, nickname, cancellation).ConfigureAwait(false),
            "a null hole, its type inferred by the server"
        );
        nickname = "Eve";
        QueryOracle.SameOrder(
            [Rows.Count(p => p.Nickname == "Eve")],
            await NicknamedAsync(db, nickname, cancellation).ConfigureAwait(false),
            "the same text with a string hole"
        );
    }

    public static async Task SqlQuery_types(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await SetUpAsync(server, cancellation).ConfigureAwait(false);
        await using RawBookContext db = Context(oracle);

        List<TitleYear> pairs = await db
            .Database.SqlQuery<TitleYear>($"SELECT \"Name\" AS \"Title\", \"Age\" AS \"Year\" FROM \"Patrons\"")
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        QueryOracle.SameRows(Rows.Select(p => (p.Name, p.Age)), pairs.Select(t => (t.Title, t.Year)), "an ad hoc row type");
        List<TitleYear> older = await db
            .Database.SqlQuery<TitleYear>($"SELECT \"Name\" AS \"Title\", \"Age\" AS \"Year\" FROM \"Patrons\"")
            .Where(t => t.Year > 30)
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        QueryOracle.SameRows(
            Rows.Where(p => p.Age > 30).Select(p => p.Name),
            older.Select(t => t.Title),
            "an ad hoc row type, composed"
        );

        List<BookStat> stats = await db
            .Database.SqlQuery<BookStat>($"SELECT \"Name\" AS title_text, \"Age\" AS \"Copies\" FROM \"Patrons\"")
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        QueryOracle.SameRows(
            Rows.Select(p => (p.Name, p.Age)),
            stats.Select(s => (s.Title, s.Copies)),
            "a keyless type through its column name title_text"
        );

        List<int> ages = await db
            .Database.SqlQuery<int>($"SELECT \"Age\" AS \"Value\" FROM \"Patrons\"")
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
        await using QueryOracle oracle = await SetUpAsync(server, cancellation).ConfigureAwait(false);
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
            .BookStats.Select(s => new { Stat = s, s.Copies })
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

    public static async Task Array_hole_with_nulls(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await SetUpAsync(server, cancellation).ConfigureAwait(false);
        await using RawBookContext db = Context(oracle);
        int?[] values = [1, null, 3];

        List<int?> read = await db
            .Database.SqlQuery<int?>($"SELECT unnest({values}) AS \"Value\"")
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        QueryOracle.SameOrder(values, read, "an array hole's elements, nulls included, in order");
    }

    public static async Task Citext_needs_cast_uncomposed(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await SetUpAsync(server, cancellation).ConfigureAwait(false);
        await using RawBookContext db = Context(oracle);

        InvalidOperationException error = await Check
            .ThrowsAsync<InvalidOperationException>(
                () => db.Patrons.FromSql($"SELECT * FROM patron_citext").AsNoTracking().ToListAsync(cancellation),
                "an uncomposed read of a citext column"
            )
            .ConfigureAwait(false);
        string messages = Messages(error);
        Check.True(
            messages.Contains("column Email", StringComparison.Ordinal)
                && messages.Contains("citext", StringComparison.Ordinal)
                && messages.Contains("server type", StringComparison.Ordinal),
            $"the failure names the column and the server type: {messages}"
        );

        List<Patron> composed = await db
            .Patrons.FromSql($"SELECT * FROM patron_citext")
            .Where(p => p.Id > 0)
            .AsNoTracking()
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        QueryOracle.SameRows(Rows.Select(Describe), composed.Select(Describe), "the citext column read composed");
    }

    public static async Task Insert_returning_uncomposed(DatabaseServer server, CancellationToken cancellation)
    {
        await using QueryOracle oracle = await SetUpAsync(server, cancellation).ConfigureAwait(false);
        await oracle
            .Scope.ExecuteAsync(
                $"CREATE TABLE {oracle.Scope.Schema}.\"Tickets\" (\"Id\" serial PRIMARY KEY, \"Label\" text NOT NULL)",
                cancellation
            )
            .ConfigureAwait(false);
        var log = new QsLog();
        await using RawBookContext db = Context(oracle, log);
        string label = "raw";

        List<int> ids = await db
            .Database.SqlQuery<int>($"INSERT INTO \"Tickets\" (\"Label\") VALUES ({label}) RETURNING \"Id\" AS \"Value\"")
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(1, ids.Count, "ids returned");
        Check.Equal(
            1,
            log.Lines(LogLevel.Information).Count(line => line.Contains("INSERT INTO", StringComparison.Ordinal)),
            "INSERT statements sent"
        );
        Check.Equal(
            1L,
            await SavingFailures
                .ScalarAsync(oracle.Scope, "SELECT count(*) FROM \"Tickets\"", r => r.GetInt64(0), cancellation)
                .ConfigureAwait(false),
            "rows inserted"
        );
        Check.Equal(
            ids[0],
            await SavingFailures
                .ScalarAsync(oracle.Scope, "SELECT \"Id\" FROM \"Tickets\"", r => r.GetInt32(0), cancellation)
                .ConfigureAwait(false),
            "the returned id is the inserted row's"
        );
    }

    // The query tests' table plus the views the raw rows read.
    private static async Task<QueryOracle> SetUpAsync(DatabaseServer server, CancellationToken cancellation)
    {
        QueryOracle oracle = await QueryOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        try
        {
            string schema = oracle.Scope.Schema;
            await oracle
                .Scope.ExecuteAsync(PatronView(schema, "patron_rows", "\"Email\"::text AS \"Email\""), cancellation)
                .ConfigureAwait(false);
            await oracle.Scope.ExecuteAsync(PatronView(schema, "patron_citext", "\"Email\""), cancellation).ConfigureAwait(false);
            await oracle
                .Scope.ExecuteAsync(
                    $"CREATE VIEW {schema}.book_stats AS SELECT \"Name\" AS title_text, \"Age\" AS \"Copies\" "
                        + $"FROM {schema}.\"Patrons\"",
                    cancellation
                )
                .ConfigureAwait(false);
        }
        catch
        {
            await oracle.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        return oracle;
    }

    // Every Patrons column in reverse declaration order; the mood enum, date and numeric columns cast to what the driver reads.
    private static string PatronView(string schema, string name, string email) =>
        $"CREATE VIEW {schema}.{name} AS SELECT \"Photo\", \"ExternalId\", {email}, \"Doc\", "
        + "\"Units\"::integer AS \"Units\", \"Day\"::timestamp AS \"Day\", \"Stamp\", \"Created\", "
        + "\"Mood\"::text AS \"Mood\", \"Rank\", \"Tier\", \"Level\", \"IsActive\", \"Ratio\", \"Score\", \"Discount\", "
        + $"\"Balance\", \"Points\", \"Qty\", \"Age\", \"Alias\", \"Nickname\", \"Name\", \"Id\" FROM {schema}.\"Patrons\"";

    private static RawBookContext Context(QueryOracle oracle, ISimpleLogger? logger = null)
    {
        DbContextOptionsBuilder<RawBookContext> builder = new DbContextOptionsBuilder<RawBookContext>().UsePostgres(
            oracle.Scope.Source
        );
        if (logger is not null)
            builder.UseLogger(logger);
        return new RawBookContext(builder.Options);
    }

    // The built model, and so its query cache, is shared by every run of the row: the comment makes the text this run's.
    private static Task<List<int>> AgeAsync<TId>(RawBookContext db, string tag, TId id, CancellationToken cancellation) =>
        db
            .Database.SqlQuery<int>(
                FormattableStringFactory.Create(
                    $"SELECT \"Age\" AS \"Value\" FROM \"Patrons\" WHERE \"Id\" = {{0}} /* {tag} */",
                    id
                )
            )
            .ToListAsync(cancellation);

    private static Task<List<int>> NicknamedAsync(RawBookContext db, string? nickname, CancellationToken cancellation) =>
        db
            .Database.SqlQuery<int>(
                $"SELECT count(*)::integer AS \"Value\" FROM \"Patrons\" WHERE \"Nickname\" IS NOT DISTINCT FROM {nickname}"
            )
            .ToListAsync(cancellation);

    private static string LastCommand(QsLog log) =>
        log.Lines(LogLevel.Information).LastOrDefault(line => line.StartsWith("Executed", StringComparison.Ordinal))
        ?? throw new BehaviourFailedException("no command was logged");

    private static string NoColumn(string name) =>
        $"The result has no column named {name}; PostgreSQL folds an unquoted alias to lower case, so write AS \"{name}\".";

    private static DatabaseServerException ServerError(Exception error)
    {
        for (Exception? current = error; current is not null; current = current.InnerException)
        {
            if (current is DatabaseServerException server)
                return server;
        }
        throw new BehaviourFailedException($"{error.GetType().Name} carries no server error: {error.Message}");
    }

    private static string Messages(Exception error)
    {
        List<string> messages = [];
        for (Exception? current = error; current is not null; current = current.InnerException)
            messages.Add(current.Message);
        return string.Join(" | ", messages);
    }

    // Every column but Created, whose timestamp with time zone reads back in UTC however it was seeded; decimals by value,
    // since numeric(12,2) reads back with two decimal places.
    private static string Describe(Patron p) =>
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

    private static IEnumerable<int> Ids(IEnumerable<Patron> rows) => rows.Select(p => p.Id);

    private static async Task<List<int>> IdsAsync(IQueryable<Patron> query, CancellationToken cancellation) =>
        [.. Ids(await query.ToListAsync(cancellation).ConfigureAwait(false))];
}
#endif

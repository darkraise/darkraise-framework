#if DATA_DRIVER_POSTGRES
#pragma warning disable CA1304, CA1309, CA1310, CA1311, CA1862 // the oracle compares ordinal strings
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;
using Darkraise.Logging;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

public enum RsTier
{
    Low = 1,
    Sentinel = 424242,
}

public sealed class RsBook
{
    public int Id { get; set; }

    public string Title { get; set; } = "";

    public int Year { get; set; }

    public decimal? Price { get; set; }
}

public sealed class RsBookView
{
    public string Title { get; set; } = "";

    public int Year { get; set; }
}

public sealed class RsCard
{
    public string Title { get; set; } = "";

    public int Year { get; set; }
}

// Not in any model: an ad hoc row type read by convention.
public sealed class RsTitled
{
    public string Title { get; set; } = "";

    public int Year { get; set; }
}

public sealed record RsHolder(RsBookView Row, int Year);

public sealed class RsLibrary(DbContextOptions<RsLibrary> options) : DbContext(options)
{
    public DbSet<RsBook> Books => Set<RsBook>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<RsBookView>(view => view.HasNoKey().ToView("BookView"));
        modelBuilder.Entity<RsCard>(card =>
        {
            card.HasNoKey().ToView(null);
            card.Property(c => c.Title).HasColumnName("Name");
        });
    }
}

// The same model under a context type of its own, so the query cache's counters are this test's alone.
public sealed class RsCacheLibrary(DbContextOptions<RsCacheLibrary> options) : DbContext(options)
{
    public DbSet<RsBook> Books => Set<RsBook>();
}

public sealed class RsAuthor
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public string? Bio { get; set; }

    public bool Active { get; set; }
}

public sealed class RsPost
{
    public int AuthorId { get; set; }

    public int Number { get; set; }

    public string Title { get; set; } = "";

    public int Stars { get; set; }

    public Guid Ref { get; set; }
}

public sealed class RsMemo
{
    public string Text { get; set; } = "";

    public int? Weight { get; set; }
}

public sealed class RsSchemaContext(DbContextOptions<RsSchemaContext> options) : DbContext(options)
{
    public DbSet<RsAuthor> Authors => Set<RsAuthor>();

    public DbSet<RsPost> Posts => Set<RsPost>();

    public DbSet<RsMemo> Memos => Set<RsMemo>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<RsAuthor>(author =>
        {
            author.ToTable("RsAuthor");
            author.HasIndex(a => a.Name).IsUnique();
            author.Property(a => a.Bio).HasDefaultValueSql("'none'");
            author.Property(a => a.Active).HasDefaultValueSql("true");
        });
        modelBuilder.Entity<RsPost>(post =>
        {
            post.ToTable("RsPost");
            post.HasKey(nameof(RsPost.AuthorId), nameof(RsPost.Number));
            post.Property(p => p.Title).HasMaxLength(40);
            post.Property(p => p.Stars).HasDefaultValueSql("5");
            post.Property(p => p.Ref).ValueGeneratedOnAdd().HasDefaultValueSql("gen_random_uuid()");
            post.HasIndex(p => p.Title);
        });
        modelBuilder.Entity<RsMemo>(memo => memo.ToTable("RsMemo").HasNoKey());
    }
}

public sealed class RsQualifiedContext(DbContextOptions<RsQualifiedContext> options) : DbContext(options)
{
    public const string SchemaName = "drt_rs_qualified";

    public DbSet<RsAuthor> Authors => Set<RsAuthor>();

    public DbSet<RsMemo> Memos => Set<RsMemo>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<RsAuthor>(author =>
        {
            author.ToTable("RsAuthor", SchemaName);
            author.HasIndex(a => a.Name);
        });
        modelBuilder.Entity<RsMemo>(memo => memo.ToTable("RsMemo", SchemaName).HasNoKey());
    }
}

public sealed class RsLongNames
{
    public int Id { get; set; }

    public string Label { get; set; } = "";
}

// 62 bytes: the table fits, "PK_" + the table and "IX_" + the table + "_Label" do not.
public sealed class RsLongContext(DbContextOptions<RsLongContext> options) : DbContext(options)
{
    public const string Table = "RsTableWithAVeryLongNameThatPushesGeneratedNamesPastTheLimitXY";

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<RsLongNames>(e =>
        {
            e.ToTable(Table);
            e.HasIndex(x => x.Label);
        });
}

public sealed class RsLongIndexContext(DbContextOptions<RsLongIndexContext> options) : DbContext(options)
{
    public static readonly string IndexName = new('i', 64);

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<RsLongNames>(e =>
        {
            e.ToTable("RsLongIndexed");
            e.HasIndex(x => x.Label).HasDatabaseName(IndexName);
        });
}

public sealed class RsLongTableContext(DbContextOptions<RsLongTableContext> options) : DbContext(options)
{
    public static readonly string TableName = new('t', 64);

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<RsLongNames>(e => e.ToTable(TableName));
}

public sealed class RsLongColumnContext(DbContextOptions<RsLongColumnContext> options) : DbContext(options)
{
    public static readonly string ColumnName = new('c', 64);

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<RsLongNames>(e =>
        {
            e.ToTable("RsLongColumned");
            e.Property(x => x.Label).HasColumnName(ColumnName);
        });
}

public sealed class RsLongSchemaContext(DbContextOptions<RsLongSchemaContext> options) : DbContext(options)
{
    public static readonly string SchemaName = "drt_" + new string('s', 60);

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<RsLongNames>(e => e.ToTable("RsLongSchemaed", SchemaName));
}

public sealed class RsGenerated
{
    public int Id { get; set; }

    public string Slug { get; set; } = "";
}

public sealed class RsGeneratedContext(DbContextOptions<RsGeneratedContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<RsGenerated>(e =>
        {
            e.ToTable("RsGenerated");
            e.Property(x => x.Slug).ValueGeneratedOnAdd();
        });
}

public sealed class RsCitext
{
    public int Id { get; set; }

    public string Name { get; set; } = "";
}

public sealed class RsCitextContext(DbContextOptions<RsCitextContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<RsCitext>(e =>
        {
            e.ToTable("RsCi");
            e.Property(x => x.Name).HasColumnType("citext");
        });
}

// Acceptance tests of the data-raw-sql-schema spec that need a server, written from its Acceptance section.
public static class RawSqlSchemaServerAcceptance
{
    private static readonly (int Id, string Title, int Year, decimal? Price)[] Seed =
    [
        (1, "Dune", 1965, null),
        (2, "Neuromancer", 1984, 9.5m),
        (3, "Hyperion", 1989, 12.25m),
        (4, "Solaris", 1961, null),
        (5, "Snow Crash", 1992, 7m),
        (6, "Ubik", 1969, 11m),
    ];

    // The expected DDL is written as text, not run: the isolation guard reads a literal CREATE TABLE as a creation.
    private const string Create = "CREATE ";

    private const string SeedSql =
        "INSERT INTO \"Books\" VALUES (1, 'Dune', 1965, NULL), (2, 'Neuromancer', 1984, 9.5), (3, 'Hyperion', 1989, 12.25), "
        + "(4, 'Solaris', 1961, NULL), (5, 'Snow Crash', 1992, 7), (6, 'Ubik', 1969, 11)";

    private sealed class RsLog : ISimpleLogger
    {
        private readonly List<string> lines = [];

        public string CategoryName => "acceptance";

        public bool IsEnabled(LogLevel level) => level >= LogLevel.Information;

        public void Log(LogLevel level, string message, Exception? exception = null)
        {
            if (!IsEnabled(level))
                return;
            lock (lines)
                lines.Add(message);
        }

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) => Log(level, message, exception);

        public void Log(LogEvent logEvent)
        {
            ArgumentNullException.ThrowIfNull(logEvent);
            Log(logEvent.Level, logEvent.RenderedMessage, logEvent.Exception);
        }

        public string[] Lines
        {
            get
            {
                lock (lines)
                    return [.. lines];
            }
        }

        // The SQL of each command executed, its parameter bracket removed.
        public string[] Statements =>
            [
                .. Lines
                    .Where(line => line.StartsWith("Executed (", StringComparison.Ordinal))
                    .Select(line =>
                    {
                        string sql = line[(line.IndexOf("): ", StringComparison.Ordinal) + 3)..];
                        int bracket = sql.LastIndexOf(" [Parameters: ", StringComparison.Ordinal);
                        return bracket < 0 ? sql : sql[..bracket];
                    })
                    .Where(sql =>
                        sql is not ("BEGIN" or "COMMIT" or "ROLLBACK") && !sql.StartsWith("SAVEPOINT", StringComparison.Ordinal)
                    ),
            ];

        public string[] Failures => [.. Lines.Where(line => line.StartsWith("Failed (", StringComparison.Ordinal))];
    }

    private static RsLibrary Library(SchemaScope scope, RsLog log, bool sensitive = false, int retries = 0)
    {
        DbContextOptionsBuilder<RsLibrary> builder = new DbContextOptionsBuilder<RsLibrary>()
            .UsePostgres(scope.Source)
            .UseLogger(log)
            .EnableSensitiveDataLogging(sensitive);
        if (retries > 0)
            builder.EnableRetryOnFailure(retries);
        return new RsLibrary(builder.Options);
    }

    private static RsSchemaContext Schema(PostgresSource source, RsLog log) =>
        new(new DbContextOptionsBuilder<RsSchemaContext>().UsePostgres(source).UseLogger(log).Options);

    private static async Task<long> CountAsync(PostgresSource source, string sql, CancellationToken cancellation)
    {
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            RowReader reader = await connection.CreateCommand(sql).ExecuteReaderAsync(cancellation).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), $"{sql} returns a row");
                return reader.GetInt64(0);
            }
        }
    }

    private static async Task<string?> TextAsync(PostgresSource source, string sql, CancellationToken cancellation)
    {
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            RowReader reader = await connection.CreateCommand(sql).ExecuteReaderAsync(cancellation).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                if (!await reader.ReadAsync(cancellation).ConfigureAwait(false))
                    return null;
                return reader.IsNull(0) ? null : reader.GetString(0);
            }
        }
    }

    private static string Messages(Exception error)
    {
        var text = new StringBuilder();
        for (Exception? e = error; e is not null; e = e.InnerException)
        {
            text.Append(e.Message).Append(" | ");
            if (e is DatabaseServerException server)
                text.Append(server.MessageText).Append(" | ").Append(server.ColumnName).Append(" | ");
        }
        return text.ToString();
    }

    private static DatabaseServerException? ServerError(Exception error)
    {
        for (Exception? e = error; e is not null; e = e.InnerException)
        {
            if (e is DatabaseServerException server)
                return server;
        }
        return null;
    }

    private static async Task<long> SchemaTablesAsync(SchemaScope scope, CancellationToken cancellation) =>
        await CountAsync(
                scope.Source,
                $"SELECT count(*) FROM information_schema.tables WHERE table_schema = '{scope.Schema}'",
                cancellation
            )
            .ConfigureAwait(false);

    private static string Flat(string sql) => Regex.Replace(sql, @"\s+", " ").Trim();

    // ---------------------------------------------------------------- A1

    public static async Task a1_fromsql_returns_the_matching_books_tracked_with_the_year_as_parameter_1(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE TABLE {scope.Schema}.\"Books\" (\"Id\" int PRIMARY KEY, \"Title\" text NOT NULL, \"Year\" int NOT NULL, \"Price\" numeric)",
                cancellation
            )
            .ConfigureAwait(false);
        await scope.ExecuteAsync(SeedSql, cancellation).ConfigureAwait(false);
        var log = new RsLog();
        await using RsLibrary db = Library(scope, log);

        int year = 1980;
        List<RsBook> tracked = await db
            .Books.FromSql($"SELECT * FROM \"Books\" WHERE \"Year\" > {year}")
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal("2,3,5", string.Join(",", tracked.Select(b => b.Id).Order()), "the books after 1980");

        string[] statements = log.Statements;
        Check.Equal(1, statements.Length, "one statement");
        Check.Equal("SELECT * FROM \"Books\" WHERE \"Year\" > $1", statements[0], "the year is parameter $1");

        foreach (RsBook book in tracked)
            book.Title += "!";
        Check.Equal(
            3,
            await db.SaveChangesAsync(cancellation).ConfigureAwait(false),
            "the three books are tracked: three updates"
        );
        Check.Equal(
            3L,
            await CountAsync(scope.Source, "SELECT count(*) FROM \"Books\" WHERE \"Title\" LIKE '%!'", cancellation)
                .ConfigureAwait(false),
            "the updates reached the server"
        );

        await using RsLibrary other = Library(scope, new RsLog());
        List<RsBook> untracked = await other
            .Books.FromSql($"SELECT * FROM \"Books\" WHERE \"Year\" > {year}")
            .AsNoTracking()
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(3, untracked.Count, "the same call with AsNoTracking returns the same rows");
        foreach (RsBook book in untracked)
            book.Title += "?";
        Check.Equal(
            0,
            await other.SaveChangesAsync(cancellation).ConfigureAwait(false),
            "the books read with AsNoTracking are untracked"
        );
        Check.Equal(
            0L,
            await CountAsync(scope.Source, "SELECT count(*) FROM \"Books\" WHERE \"Title\" LIKE '%?'", cancellation)
                .ConfigureAwait(false),
            "nothing was written for the untracked books"
        );
    }

    // ---------------------------------------------------------------- A2

    public static async Task a2_fromsqlraw_and_sqlqueryraw_send_each_argument_as_a_parameter_in_placeholder_order(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE TABLE {scope.Schema}.\"Books\" (\"Id\" int PRIMARY KEY, \"Title\" text NOT NULL, \"Year\" int NOT NULL, \"Price\" numeric)",
                cancellation
            )
            .ConfigureAwait(false);
        await scope.ExecuteAsync(SeedSql, cancellation).ConfigureAwait(false);
        var log = new RsLog();
        await using RsLibrary db = Library(scope, log);

        List<RsBook> books = await db
            .Books.FromSqlRaw("SELECT * FROM \"Books\" WHERE \"Year\" > {0} AND \"Title\" <> {1}", 1980, "Hyperion")
            .AsNoTracking()
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal("2,5", string.Join(",", books.Select(b => b.Id).Order()), "FromSqlRaw binds {0} and {1} in order");
        Check.Equal(
            "SELECT * FROM \"Books\" WHERE \"Year\" > $1 AND \"Title\" <> $2",
            log.Statements.Single(),
            "FromSqlRaw sends placeholders"
        );

        List<RsBook> swapped = await db
            .Books.FromSqlRaw("SELECT * FROM \"Books\" WHERE \"Title\" <> {1} AND \"Year\" > {0}", 1980, "Hyperion")
            .AsNoTracking()
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(
            "2,5",
            string.Join(",", swapped.Select(b => b.Id).Order()),
            "arguments are bound by index, whatever the text order"
        );

        List<int> ids = await db
            .Database.SqlQueryRaw<int>(
                "SELECT \"Id\" AS \"Value\" FROM \"Books\" WHERE \"Year\" > {0} AND \"Title\" <> {1}",
                1980,
                "Hyperion"
            )
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal("2,5", string.Join(",", ids.Order()), "SqlQueryRaw binds {0} and {1} in order");

        // {{ and }} reach the server as single braces.
        List<string> braced = await db
            .Database.SqlQueryRaw<string>("SELECT '{{' || \"Title\" || '}}' AS \"Value\" FROM \"Books\" WHERE \"Id\" = {0}", 1)
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal("{Dune}", braced.Single(), "{{ and }} are single braces on the server");
        Check.True(
            log.Statements[^1].Contains("'{' || \"Title\" || '}'", StringComparison.Ordinal),
            "the braces are single in the sent text: " + log.Statements[^1]
        );

        int one = 1;
        List<string> interpolated = await db
            .Database.SqlQuery<string>($"SELECT '{{' || \"Title\" || '}}' AS \"Value\" FROM \"Books\" WHERE \"Id\" = {one}")
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal("{Dune}", interpolated.Single(), "{{ and }} in an interpolated text are single braces on the server");
    }

    // ---------------------------------------------------------------- A3

    public static async Task a3_no_hole_value_appears_in_the_command_text_of_any_raw_api(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE TABLE {scope.Schema}.\"Books\" (\"Id\" int PRIMARY KEY, \"Title\" text NOT NULL, \"Year\" int NOT NULL, \"Price\" numeric)",
                cancellation
            )
            .ConfigureAwait(false);
        await scope.ExecuteAsync(SeedSql, cancellation).ConfigureAwait(false);
        var log = new RsLog();
        await using RsLibrary db = Library(scope, log);

        string text = "qzSENTINELqz";
        int number = 7654321;
        int[] ids = [7654325, 7654326];
        decimal money = 7654.321m;
        RsTier tier = RsTier.Sentinel;
        DateTime date = new(2087, 6, 5, 4, 3, 2, DateTimeKind.Utc);
        string[] sentinels = ["qzSENTINELqz", "7654321", "7654325", "7654326", "7654.321", "2087", "424242"];

        const string Pred =
            "\"Title\" = $1 OR \"Year\" = $2 OR \"Id\" = ANY($3) OR \"Price\" = $4 OR \"Year\" = $5 OR \"Year\" = EXTRACT(year FROM $6::timestamptz)";
        string selectAll = "SELECT * FROM \"Books\" WHERE " + Pred;
        string selectIds = "SELECT \"Id\" AS \"Value\" FROM \"Books\" WHERE " + Pred;
        string update = "UPDATE \"Books\" SET \"Title\" = \"Title\" WHERE " + Pred;

        const string RawPred =
            "\"Title\" = {0} OR \"Year\" = {1} OR \"Id\" = ANY({2}) OR \"Price\" = {3} OR \"Year\" = {4} OR \"Year\" = EXTRACT(year FROM {5}::timestamptz)";
        object[] args = [text, number, ids, money, tier, date];

        // FromSql, uncomposed
        _ = await db
            .Books.FromSql(
                $"SELECT * FROM \"Books\" WHERE \"Title\" = {text} OR \"Year\" = {number} OR \"Id\" = ANY({ids}) OR \"Price\" = {money} OR \"Year\" = {tier} OR \"Year\" = EXTRACT(year FROM {date}::timestamptz)"
            )
            .AsNoTracking()
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Same(log, selectAll, "FromSql");

        // FromSqlRaw, uncomposed
        _ = await db
            .Books.FromSqlRaw("SELECT * FROM \"Books\" WHERE " + RawPred, args)
            .AsNoTracking()
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Same(log, selectAll, "FromSqlRaw");

        // SqlQuery, uncomposed
        _ = await db
            .Database.SqlQuery<int>(
                $"SELECT \"Id\" AS \"Value\" FROM \"Books\" WHERE \"Title\" = {text} OR \"Year\" = {number} OR \"Id\" = ANY({ids}) OR \"Price\" = {money} OR \"Year\" = {tier} OR \"Year\" = EXTRACT(year FROM {date}::timestamptz)"
            )
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Same(log, selectIds, "SqlQuery");

        // SqlQueryRaw, uncomposed
        _ = await db
            .Database.SqlQueryRaw<int>("SELECT \"Id\" AS \"Value\" FROM \"Books\" WHERE " + RawPred, args)
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Same(log, selectIds, "SqlQueryRaw");

        // ExecuteSqlAsync
        _ = await db
            .Database.ExecuteSqlAsync(
                $"UPDATE \"Books\" SET \"Title\" = \"Title\" WHERE \"Title\" = {text} OR \"Year\" = {number} OR \"Id\" = ANY({ids}) OR \"Price\" = {money} OR \"Year\" = {tier} OR \"Year\" = EXTRACT(year FROM {date}::timestamptz)",
                cancellation
            )
            .ConfigureAwait(false);
        Same(log, update, "ExecuteSqlAsync");

        // ExecuteSqlRawAsync with arguments
        _ = await db
            .Database.ExecuteSqlRawAsync("UPDATE \"Books\" SET \"Title\" = \"Title\" WHERE " + RawPred, args)
            .ConfigureAwait(false);
        Same(log, update, "ExecuteSqlRawAsync");

        // Composed: the caller's text becomes a derived table, the operators' own values are parameters too.
        string floor = "qzFLOORqz";
        _ = await db
            .Books.FromSql(
                $"SELECT * FROM \"Books\" WHERE \"Title\" = {text} OR \"Year\" = {number} OR \"Id\" = ANY({ids}) OR \"Price\" = {money} OR \"Year\" = {tier} OR \"Year\" = EXTRACT(year FROM {date}::timestamptz)"
            )
            .Where(b => b.Title != floor)
            .OrderBy(b => b.Id)
            .Take(2)
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        string composed = log.Statements[^1];
        Check.True(
            composed.Contains("FROM (" + selectAll + ") AS \"t0\"", StringComparison.Ordinal),
            "composed FromSql wraps the text: " + composed
        );
        foreach (string sentinel in sentinels.Append(floor))
            Check.True(
                !composed.Contains(sentinel, StringComparison.Ordinal),
                $"the composed text holds no {sentinel}: {composed}"
            );

        _ = await db
            .Database.SqlQueryRaw<int>("SELECT \"Id\" AS \"Value\" FROM \"Books\" WHERE " + RawPred, args)
            .Where(v => v > 0)
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        composed = log.Statements[^1];
        Check.True(
            composed.Contains("FROM (" + selectIds + ") AS \"t0\"", StringComparison.Ordinal),
            "composed SqlQueryRaw wraps the text: " + composed
        );
        foreach (string sentinel in sentinels)
            Check.True(
                !composed.Contains(sentinel, StringComparison.Ordinal),
                $"the composed text holds no {sentinel}: {composed}"
            );

        static void Same(RsLog log, string expected, string api)
        {
            string sent = log.Statements[^1];
            Check.Equal(expected, sent, $"{api} sends the caller's text with placeholders and nothing else");
            foreach (string sentinel in (string[])["qzSENTINELqz", "7654321", "7654325", "7654326", "7654.321", "2087", "424242"])
                Check.True(!sent.Contains(sentinel, StringComparison.Ordinal), $"{api}: the text holds no {sentinel}");
        }
    }

    // ---------------------------------------------------------------- A4

    public static async Task a4_a_composed_raw_root_is_a_derived_table_and_returns_what_linq_to_objects_returns(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE TABLE {scope.Schema}.\"Books\" (\"Id\" int PRIMARY KEY, \"Title\" text NOT NULL, \"Year\" int NOT NULL, \"Price\" numeric)",
                cancellation
            )
            .ConfigureAwait(false);
        await scope.ExecuteAsync(SeedSql, cancellation).ConfigureAwait(false);
        var log = new RsLog();
        await using RsLibrary db = Library(scope, log);

        int floor = 1962;
        decimal min = 8m;
        int skip = 1;
        int take = 2;
        var uncomposed = Seed.Where(b => b.Year > floor).ToList();

        List<string> titles = await db
            .Books.FromSql($"SELECT * FROM \"Books\" WHERE \"Year\" > {floor}")
            .Where(b => b.Price > min)
            .OrderBy(b => b.Year)
            .Skip(skip)
            .Take(take)
            .Select(b => b.Title)
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        List<string> expected =
        [
            .. uncomposed.Where(b => b.Price > min).OrderBy(b => b.Year).Skip(skip).Take(take).Select(b => b.Title),
        ];
        Check.Equal(string.Join(",", expected), string.Join(",", titles), "Where, OrderBy, Skip, Take and Select composed");

        string sent = log.Statements.Single();
        Check.True(sent.StartsWith("SELECT ", StringComparison.Ordinal), "the composed text is a SELECT: " + sent);
        Check.True(
            sent.Contains("FROM (SELECT * FROM \"Books\" WHERE \"Year\" > $1) AS \"t0\"", StringComparison.Ordinal),
            "the raw text is the derived table t0 with its hole as $1: " + sent
        );
        int[] numbers =
        [
            .. Regex
                .Matches(sent, @"\$(\d+)")
                .Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture))
                .Distinct()
                .Order(),
        ];
        Check.True(numbers.Length >= 2, "the operators' values are parameters too: " + sent);
        Check.Equal(
            string.Join(",", Enumerable.Range(1, numbers.Length)),
            string.Join(",", numbers),
            "one placeholder numbering: " + sent
        );

        RsBook first = await db
            .Books.FromSql($"SELECT * FROM \"Books\" WHERE \"Year\" > {floor}")
            .OrderBy(b => b.Year)
            .FirstAsync(b => b.Year > 1985, cancellation)
            .ConfigureAwait(false);
        Check.Equal(uncomposed.OrderBy(b => b.Year).First(b => b.Year > 1985).Title, first.Title, "First");

        int count = await db
            .Books.FromSql($"SELECT * FROM \"Books\" WHERE \"Year\" > {floor}")
            .CountAsync(b => b.Price == null, cancellation)
            .ConfigureAwait(false);
        Check.Equal(uncomposed.Count(b => b.Price == null), count, "Count");

        bool any = await db
            .Books.FromSql($"SELECT * FROM \"Books\" WHERE \"Year\" > {floor}")
            .AnyAsync(b => b.Year > 1990, cancellation)
            .ConfigureAwait(false);
        Check.Equal(uncomposed.Any(b => b.Year > 1990), any, "Any (true)");
        bool none = await db
            .Books.FromSql($"SELECT * FROM \"Books\" WHERE \"Year\" > {floor}")
            .AnyAsync(b => b.Year > 2000, cancellation)
            .ConfigureAwait(false);
        Check.Equal(uncomposed.Any(b => b.Year > 2000), none, "Any (false)");
        string anySql = log.Statements[^1];
        Check.True(
            anySql.Contains("FROM (SELECT * FROM \"Books\" WHERE \"Year\" > $1) AS \"t0\"", StringComparison.Ordinal),
            "Any wraps: " + anySql
        );

        long total = await db
            .Database.SqlQuery<int>($"SELECT \"Id\" AS \"Value\" FROM \"Books\" WHERE \"Year\" > {floor}")
            .LongCountAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal((long)uncomposed.Count, total, "LongCount over a scalar raw root");
    }

    // ---------------------------------------------------------------- A5

    public static async Task a5_an_uncomposed_raw_text_is_sent_as_written_and_columns_are_read_by_name(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE TABLE {scope.Schema}.\"Books\" (\"Id\" int PRIMARY KEY, \"Title\" text NOT NULL, \"Year\" int NOT NULL, \"Price\" numeric)",
                cancellation
            )
            .ConfigureAwait(false);
        await scope.ExecuteAsync(SeedSql, cancellation).ConfigureAwait(false);
        var log = new RsLog();
        await using RsLibrary db = Library(scope, log);

        List<RsBook> swapped = await db
            .Books.FromSqlRaw("SELECT * FROM \"Books\" WHERE \"Title\" <> {1} AND \"Year\" > {0}", 1980, "Hyperion")
            .AsNoTracking()
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(2, swapped.Count, "rows of the swapped text");
        Check.Equal(
            "SELECT * FROM \"Books\" WHERE \"Title\" <> $1 AND \"Year\" > $2",
            log.Statements.Single(),
            "the text is sent as written, its holes renumbered by first appearance"
        );

        List<RsBook> reordered = await db
            .Books.FromSql($"SELECT \"Price\", 'extra' AS \"Extra\", \"Year\", \"Title\", \"Id\" FROM \"Books\" WHERE \"Id\" = 2")
            .AsNoTracking()
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        RsBook book = reordered.Single();
        Check.Equal(
            "Neuromancer|1984|9.5|2",
            $"{book.Title}|{book.Year}|{book.Price}|{book.Id}",
            "a reordered column list with an extra column"
        );

        InvalidOperationException missing = await Check
            .ThrowsAsync<InvalidOperationException>(
                () =>
                    db
                        .Books.FromSql($"SELECT \"Id\", \"Title\", \"Year\" FROM \"Books\"")
                        .AsNoTracking()
                        .ToListAsync(cancellation),
                "a result without the mapped column Price"
            )
            .ConfigureAwait(false);
        Check.True(
            missing.Message.Contains("Price", StringComparison.Ordinal),
            "the failure names the column: " + missing.Message
        );
    }

    // ---------------------------------------------------------------- A6

    public static async Task a6_one_text_with_other_hole_values_reuses_its_cache_entry_and_a_null_hole_is_untyped(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        // The counters belong to the context type, which two servers' rows share.
        await CacheGate.WaitAsync(cancellation).ConfigureAwait(false);
        try
        {
            await CacheCounters(server, cancellation).ConfigureAwait(false);
        }
        finally
        {
            CacheGate.Release();
        }
    }

    private static readonly SemaphoreSlim CacheGate = new(1, 1);

    private static async Task CacheCounters(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE TABLE {scope.Schema}.\"Books\" (\"Id\" int PRIMARY KEY, \"Title\" text NOT NULL, \"Year\" int NOT NULL, \"Price\" numeric)",
                cancellation
            )
            .ConfigureAwait(false);
        await scope.ExecuteAsync(SeedSql, cancellation).ConfigureAwait(false);
        await using var db = new RsCacheLibrary(new DbContextOptionsBuilder<RsCacheLibrary>().UsePostgres(scope.Source).Options);

        long hits = 0;
        long misses = 0;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (
                instrument.Meter.Name == "Darkraise.Data"
                && instrument.Name.StartsWith("darkraise.data.query.", StringComparison.Ordinal)
            )
                l.EnableMeasurementEvents(instrument);
        };
        void Record(Instrument instrument, long value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
        {
            foreach (KeyValuePair<string, object?> tag in tags)
            {
                if (tag.Key == "db.context.type" && tag.Value as string == typeof(RsCacheLibrary).FullName)
                {
                    if (instrument.Name == "darkraise.data.query.cache_hits")
                        hits = value;
                    else if (instrument.Name == "darkraise.data.query.cache_misses")
                        misses = value;
                }
            }
        }
        listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) => Record(instrument, value, tags));
        listener.Start();

        async Task<(long Hits, long Misses)> Delta(Func<Task> run)
        {
            listener.RecordObservableInstruments();
            (long h, long m) = (hits, misses);
            await run().ConfigureAwait(false);
            listener.RecordObservableInstruments();
            return (hits - h, misses - m);
        }

        // Each text carries a tag of this run, so no earlier run of the process has cached it.
        string run = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
        string Text(string variant, string where) => $"SELECT * FROM \"Books\" /* {run} {variant} */ WHERE {where}";

        async Task<List<RsBook>> Read(string text, params object?[] args) =>
            await db.Books.FromSqlRaw(text, args).AsNoTracking().ToListAsync(cancellation).ConfigureAwait(false);

        List<RsBook> rows = [];
        string plain = Text("plain", "\"Year\" > {0}");
        (long Hits, long Misses) first = await Delta(async () => rows = await Read(plain, 1980).ConfigureAwait(false))
            .ConfigureAwait(false);
        Check.Equal("0/1", $"{first.Hits}/{first.Misses}", "the first execution of a text is translated");
        Check.Equal(3, rows.Count, "rows of the first value");

        (long Hits, long Misses) again = await Delta(async () => rows = await Read(plain, 1962).ConfigureAwait(false))
            .ConfigureAwait(false);
        Check.Equal("1/0", $"{again.Hits}/{again.Misses}", "the same text with another hole value is a cache hit");
        Check.Equal(5, rows.Count, "and its rows are those of its own value");

        (long Hits, long Misses) otherText = await Delta(async () =>
                rows = await Read(Text("other", "\"Year\" >= {0}"), 1980).ConfigureAwait(false)
            )
            .ConfigureAwait(false);
        Check.Equal("0/1", $"{otherText.Hits}/{otherText.Misses}", "a different text is a different cache entry");

        (long Hits, long Misses) otherType = await Delta(async () => rows = await Read(plain, 1980L).ConfigureAwait(false))
            .ConfigureAwait(false);
        Check.Equal("0/1", $"{otherType.Hits}/{otherType.Misses}", "a hole of another type is a different cache entry");
        Check.Equal(3, rows.Count, "the other type finds the same rows");

        // A null hole is sent with no type, and the server infers it from the comparison.
        string withNull = Text("null", "\"Title\" = {0} OR \"Year\" > {1}");
        (long Hits, long Misses) nullShape = await Delta(async () =>
                rows = await Read(withNull, null, 1980).ConfigureAwait(false)
            )
            .ConfigureAwait(false);
        Check.Equal(3, rows.Count, "a null text hole never equals a title: only the year matches");
        Check.Equal("0/1", $"{nullShape.Hits}/{nullShape.Misses}", "a null hole is translated");

        (long Hits, long Misses) valueShape = await Delta(async () =>
                rows = await Read(withNull, "Dune", 1980).ConfigureAwait(false)
            )
            .ConfigureAwait(false);
        Check.Equal(4, rows.Count, "the same text with a value finds the title too");
        Check.Equal(
            "0/1",
            $"{valueShape.Hits}/{valueShape.Misses}",
            "a non-null hole of the same text is another shape than the null one"
        );

        (long Hits, long Misses) nullAgain = await Delta(async () =>
                rows = await Read(withNull, null, 1962).ConfigureAwait(false)
            )
            .ConfigureAwait(false);
        Check.Equal("1/0", $"{nullAgain.Hits}/{nullAgain.Misses}", "another null hole of the shape is a hit");
        Check.Equal(5, rows.Count, "its rows");

        rows = await Read(Text("price", "\"Price\" IS NOT DISTINCT FROM {0}"), (object?)null).ConfigureAwait(false);
        Check.Equal("1,4", string.Join(",", rows.Select(p => p.Id).Order()), "a null numeric hole infers its type");
    }

    // ---------------------------------------------------------------- A8

    public static async Task a8_sqlquery_maps_an_unregistered_class_a_keyless_type_and_a_scalar_and_never_tracks(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE TABLE {scope.Schema}.\"Books\" (\"Id\" int PRIMARY KEY, \"Title\" text NOT NULL, \"Year\" int NOT NULL, \"Price\" numeric)",
                cancellation
            )
            .ConfigureAwait(false);
        await scope.ExecuteAsync(SeedSql, cancellation).ConfigureAwait(false);
        await using RsLibrary db = Library(scope, new RsLog());

        List<RsTitled> titled = await db
            .Database.SqlQuery<RsTitled>($"SELECT \"Title\", \"Year\" FROM \"Books\" ORDER BY \"Id\"")
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(
            string.Join(",", Seed.Select(b => $"{b.Title}:{b.Year}")),
            string.Join(",", titled.Select(t => $"{t.Title}:{t.Year}")),
            "an unregistered class is mapped by convention"
        );

        List<RsCard> cards = await db
            .Database.SqlQuery<RsCard>($"SELECT \"Title\" AS \"Name\", \"Year\" FROM \"Books\" ORDER BY \"Id\"")
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(
            string.Join(",", Seed.Select(b => $"{b.Title}:{b.Year}")),
            string.Join(",", cards.Select(t => $"{t.Title}:{t.Year}")),
            "a keyless registered type reads its HasColumnName column"
        );
        InvalidOperationException byProperty = await Check
            .ThrowsAsync<InvalidOperationException>(
                () => db.Database.SqlQuery<RsCard>($"SELECT \"Title\", \"Year\" FROM \"Books\"").ToListAsync(cancellation),
                "a column named by the property, not by the configuration"
            )
            .ConfigureAwait(false);
        Check.True(
            byProperty.Message.Contains("Name", StringComparison.Ordinal),
            "the failure names the configured column: " + byProperty.Message
        );

        List<int> years = await db
            .Database.SqlQuery<int>($"SELECT \"Year\" AS \"Value\" FROM \"Books\" ORDER BY \"Year\"")
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(
            string.Join(",", Seed.Select(b => b.Year).Order()),
            string.Join(",", years),
            "a scalar is read from the column Value"
        );

        List<decimal?> prices = await db
            .Database.SqlQuery<decimal?>($"SELECT \"Price\" AS \"Value\" FROM \"Books\" ORDER BY \"Id\"")
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(
            string.Join(",", Seed.Select(b => b.Price?.ToString(CultureInfo.InvariantCulture) ?? "-")),
            string.Join(",", prices.Select(p => p?.ToString(CultureInfo.InvariantCulture) ?? "-")),
            "a nullable scalar"
        );

        // Never tracked: changing what came back and saving writes nothing.
        foreach (RsTitled row in titled)
            row.Title += "!";
        Check.Equal(0, await db.SaveChangesAsync(cancellation).ConfigureAwait(false), "SqlQuery results are never tracked");
    }

    // ---------------------------------------------------------------- A9

    public static async Task a9_a_keyless_type_reads_its_view_through_its_set_and_a_view_less_one_only_through_raw_sql(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE TABLE {scope.Schema}.\"Books\" (\"Id\" int PRIMARY KEY, \"Title\" text NOT NULL, \"Year\" int NOT NULL, \"Price\" numeric)",
                cancellation
            )
            .ConfigureAwait(false);
        await scope.ExecuteAsync(SeedSql, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE VIEW {scope.Schema}.\"BookView\" AS SELECT \"Title\", \"Year\" FROM {scope.Schema}.\"Books\" WHERE \"Year\" > 1980",
                cancellation
            )
            .ConfigureAwait(false);
        var log = new RsLog();
        await using RsLibrary db = Library(scope, log);

        List<RsBookView> rows = await db.Set<RsBookView>().OrderBy(v => v.Year).ToListAsync(cancellation).ConfigureAwait(false);
        Check.Equal(
            "Neuromancer:1984,Hyperion:1989,Snow Crash:1992",
            string.Join(",", rows.Select(r => $"{r.Title}:{r.Year}")),
            "the view's rows through the keyless set"
        );
        Check.True(
            log.Statements.Any(s => s.Contains("\"BookView\"", StringComparison.Ordinal)),
            "the set reads the view named by ToView"
        );

        // Read-only: each refusal is an InvalidOperationException and sends nothing.
        int before = log.Statements.Length;
        var view = new RsBookView { Title = "x", Year = 1 };
        await Check
            .ThrowsAsync<InvalidOperationException>(() => Task.FromResult(db.Set<RsBookView>().Add(view)), "Add")
            .ConfigureAwait(false);
        await Check
            .ThrowsAsync<InvalidOperationException>(() => Task.FromResult(db.Set<RsBookView>().Attach(view)), "Attach")
            .ConfigureAwait(false);
        await Check
            .ThrowsAsync<InvalidOperationException>(() => Task.FromResult(db.Set<RsBookView>().Update(view)), "Update")
            .ConfigureAwait(false);
        await Check
            .ThrowsAsync<InvalidOperationException>(() => Task.FromResult(db.Set<RsBookView>().Remove(view)), "Remove")
            .ConfigureAwait(false);
        await Check.ThrowsAsync<InvalidOperationException>(() => Task.FromResult(db.Entry(view)), "Entry").ConfigureAwait(false);
        await Check
            .ThrowsAsync<InvalidOperationException>(
                async () => _ = await db.Set<RsBookView>().FindAsync(1).ConfigureAwait(false),
                "FindAsync"
            )
            .ConfigureAwait(false);
        Check.Equal(before, log.Statements.Length, "the refusals sent no statement");

        // ToView(null): no table, so a query without raw SQL is refused, and with raw SQL it reads.
        await Check
            .ThrowsAsync<InvalidOperationException>(
                () => db.Set<RsCard>().ToListAsync(cancellation),
                "a ToView(null) set without raw SQL"
            )
            .ConfigureAwait(false);
        Check.Equal(before, log.Statements.Length, "the refused query sent no statement");
        List<RsCard> cards = await db.Set<RsCard>()
            .FromSql($"SELECT \"Title\" AS \"Name\", \"Year\" FROM \"Books\" WHERE \"Id\" = 3")
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(
            "Hyperion:1989",
            string.Join(",", cards.Select(c => $"{c.Title}:{c.Year}")),
            "a ToView(null) set read through raw SQL"
        );
    }

    // ---------------------------------------------------------------- A10

    public static async Task a10_executesql_returns_the_rows_affected_and_uses_the_user_transaction(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE TABLE {scope.Schema}.\"Books\" (\"Id\" int PRIMARY KEY, \"Title\" text NOT NULL, \"Year\" int NOT NULL, \"Price\" numeric)",
                cancellation
            )
            .ConfigureAwait(false);
        await scope.ExecuteAsync(SeedSql, cancellation).ConfigureAwait(false);
        await using RsLibrary db = Library(scope, new RsLog());

        int floor = 1980;
        int updated = await db
            .Database.ExecuteSqlAsync($"UPDATE \"Books\" SET \"Title\" = 'new' WHERE \"Year\" > {floor}", cancellation)
            .ConfigureAwait(false);
        Check.Equal(3, updated, "the rows the UPDATE affected");
        int none = await db
            .Database.ExecuteSqlAsync($"UPDATE \"Books\" SET \"Title\" = 'new' WHERE \"Year\" > {floor + 100}", cancellation)
            .ConfigureAwait(false);
        Check.Equal(0, none, "an UPDATE that changes no row returns 0");

        int id = 1;
        IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            int inside = await db
                .Database.ExecuteSqlAsync($"UPDATE \"Books\" SET \"Title\" = 'inside' WHERE \"Id\" = {id}", cancellation)
                .ConfigureAwait(false);
            Check.Equal(1, inside, "the rows affected inside the transaction");
            Check.Equal(
                0L,
                await CountAsync(scope.Source, "SELECT count(*) FROM \"Books\" WHERE \"Title\" = 'inside'", cancellation)
                    .ConfigureAwait(false),
                "another connection does not see the uncommitted update"
            );
            await transaction.RollbackAsync(cancellation).ConfigureAwait(false);
        }
        Check.Equal(
            0L,
            await CountAsync(scope.Source, "SELECT count(*) FROM \"Books\" WHERE \"Title\" = 'inside'", cancellation)
                .ConfigureAwait(false),
            "the rollback undid the statement"
        );
    }

    // ---------------------------------------------------------------- A11

    public static async Task a11_ensurecreated_creates_every_model_table_on_an_empty_schema_and_a_second_call_runs_no_ddl(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        var log = new RsLog();
        await using RsSchemaContext db = Schema(scope.Source, log);

        Check.True(await db.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false), "the first call returns true");
        Check.Equal(3L, await SchemaTablesAsync(scope, cancellation).ConfigureAwait(false), "the three model tables exist");

        async Task<string?> Text(string sql) => await TextAsync(scope.Source, sql, cancellation).ConfigureAwait(false);
        string columns = $"SELECT {{0}} FROM information_schema.columns WHERE table_schema = '{scope.Schema}'";
        Check.Equal(
            "YES",
            await Text(
                    string.Format(CultureInfo.InvariantCulture, columns, "is_identity")
                        + " AND table_name = 'RsAuthor' AND column_name = 'Id'"
                )
                .ConfigureAwait(false),
            "the key of RsAuthor is an identity column"
        );
        Check.Equal(
            "'none'::text",
            await Text(
                    string.Format(CultureInfo.InvariantCulture, columns, "column_default")
                        + " AND table_name = 'RsAuthor' AND column_name = 'Bio'"
                )
                .ConfigureAwait(false),
            "default SQL"
        );
        Check.Equal(
            "5",
            await Text(
                    string.Format(CultureInfo.InvariantCulture, columns, "column_default")
                        + " AND table_name = 'RsPost' AND column_name = 'Stars'"
                )
                .ConfigureAwait(false),
            "default SQL of Stars"
        );
        Check.Equal(
            "NO",
            await Text(
                    string.Format(CultureInfo.InvariantCulture, columns, "is_nullable")
                        + " AND table_name = 'RsAuthor' AND column_name = 'Name'"
                )
                .ConfigureAwait(false),
            "Name is NOT NULL"
        );
        Check.Equal(
            "YES",
            await Text(
                    string.Format(CultureInfo.InvariantCulture, columns, "is_nullable")
                        + " AND table_name = 'RsAuthor' AND column_name = 'Bio'"
                )
                .ConfigureAwait(false),
            "Bio is nullable"
        );
        Check.Equal(
            "character varying",
            await Text(
                    string.Format(CultureInfo.InvariantCulture, columns, "data_type")
                        + " AND table_name = 'RsPost' AND column_name = 'Title'"
                )
                .ConfigureAwait(false),
            "a length gives character varying"
        );
        Check.Equal(
            "AuthorId,Number",
            await Text(
                    "SELECT string_agg(a.attname, ',' ORDER BY array_position(i.indkey::int[], a.attnum::int)) FROM pg_index i "
                        + "JOIN pg_attribute a ON a.attrelid = i.indrelid AND a.attnum = ANY(i.indkey) "
                        + $"WHERE i.indisprimary AND i.indrelid = '{scope.Schema}.\"RsPost\"'::regclass"
                )
                .ConfigureAwait(false),
            "the composite primary key"
        );
        Check.Equal(
            "0",
            await Text(
                    $"SELECT count(*)::text FROM pg_index WHERE indisprimary AND indrelid = '{scope.Schema}.\"RsMemo\"'::regclass"
                )
                .ConfigureAwait(false),
            "the keyless table has no primary key"
        );
        Check.Equal(
            "1",
            await Text(
                    $"SELECT count(*)::text FROM pg_indexes WHERE schemaname = '{scope.Schema}' AND tablename = 'RsAuthor' AND indexdef LIKE 'CREATE UNIQUE INDEX%(\"Name\")'"
                )
                .ConfigureAwait(false),
            "the unique index on Name"
        );
        Check.Equal(
            "1",
            await Text(
                    $"SELECT count(*)::text FROM pg_indexes WHERE schemaname = '{scope.Schema}' AND tablename = 'RsPost' AND indexdef LIKE 'CREATE INDEX%(\"Title\")'"
                )
                .ConfigureAwait(false),
            "the non-unique index on Title"
        );

        db.Authors.Add(new RsAuthor { Name = "Ada" });
        await db.SaveChangesAsync(cancellation).ConfigureAwait(false);
        List<RsAuthor> authors = await db.Authors.ToListAsync(cancellation).ConfigureAwait(false);
        Check.Equal(
            "1:Ada:none",
            $"{authors.Single().Id}:{authors.Single().Name}:{authors.Single().Bio}",
            "a save and a query round-trip on the created tables"
        );

        int before = log.Statements.Length;
        Check.True(!await db.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false), "the second call returns false");
        string[] after = [.. log.Statements.Skip(before)];
        Check.True(
            !after.Any(s => s.TrimStart().StartsWith("CREATE", StringComparison.OrdinalIgnoreCase)),
            "the second call runs no CREATE: " + string.Join(" | ", after)
        );
    }

    // ---------------------------------------------------------------- A12

    public static async Task a12_ensurecreated_with_only_some_tables_throws_naming_them_and_creates_nothing(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync($"CREATE TABLE {scope.Schema}.\"RsPost\" (\"AuthorId\" int)", cancellation)
            .ConfigureAwait(false);
        var log = new RsLog();
        await using RsSchemaContext db = Schema(scope.Source, log);

        InvalidOperationException refused = await Check
            .ThrowsAsync<InvalidOperationException>(
                () => db.Database.EnsureCreatedAsync(cancellation),
                "EnsureCreatedAsync over some tables"
            )
            .ConfigureAwait(false);
        foreach (string table in (string[])["RsPost", "RsAuthor", "RsMemo"])
            Check.True(
                refused.Message.Contains(table, StringComparison.Ordinal),
                $"the message names {table}: {refused.Message}"
            );
        Check.Equal(1L, await SchemaTablesAsync(scope, cancellation).ConfigureAwait(false), "nothing was created");
        Check.True(
            !log.Statements.Any(s => s.TrimStart().StartsWith("CREATE", StringComparison.OrdinalIgnoreCase)),
            "no CREATE statement was sent"
        );
    }

    // ---------------------------------------------------------------- A13

    public static async Task a13_ensuredeleted_drops_exactly_the_model_tables_and_never_a_schema(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope.ExecuteAsync($"CREATE TABLE {scope.Schema}.\"RsOther\" (\"Id\" int)", cancellation).ConfigureAwait(false);
        await using RsSchemaContext db = Schema(scope.Source, new RsLog());
        Check.True(await db.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false), "the create");
        Check.Equal(
            4L,
            await SchemaTablesAsync(scope, cancellation).ConfigureAwait(false),
            "the model's tables and the other one"
        );

        Check.True(await db.Database.EnsureDeletedAsync(cancellation).ConfigureAwait(false), "the first delete returns true");
        Check.Equal(1L, await SchemaTablesAsync(scope, cancellation).ConfigureAwait(false), "only the other table survives");
        Check.Equal(
            1L,
            await CountAsync(
                    scope.Source,
                    $"SELECT count(*) FROM information_schema.tables WHERE table_schema = '{scope.Schema}' AND table_name = 'RsOther'",
                    cancellation
                )
                .ConfigureAwait(false),
            "it is the other table"
        );
        Check.Equal(
            1L,
            await CountAsync(scope.Source, $"SELECT count(*) FROM pg_namespace WHERE nspname = '{scope.Schema}'", cancellation)
                .ConfigureAwait(false),
            "the schema was not dropped"
        );
        Check.True(!await db.Database.EnsureDeletedAsync(cancellation).ConfigureAwait(false), "the second delete returns false");
        Check.Equal(1L, await SchemaTablesAsync(scope, cancellation).ConfigureAwait(false), "still only the other table");
    }

    // ---------------------------------------------------------------- A14

    public static async Task a14_a_dependent_view_the_model_does_not_own_makes_ensuredeleted_fail_with_every_table_present(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using RsSchemaContext db = Schema(scope.Source, new RsLog());
        Check.True(await db.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false), "the create");
        await scope
            .ExecuteAsync(
                $"CREATE VIEW {scope.Schema}.\"RsAuthorNames\" AS SELECT \"Name\" FROM {scope.Schema}.\"RsAuthor\"",
                cancellation
            )
            .ConfigureAwait(false);

        Exception failure = await Check
            .ThrowsAsync<Exception>(
                () => db.Database.EnsureDeletedAsync(cancellation),
                "EnsureDeletedAsync under a dependent view"
            )
            .ConfigureAwait(false);
        Check.True(failure is not BehaviourFailedException, "a failure");
        Check.Equal("2BP01", ServerError(failure)?.SqlState, "the server refuses the drop: an object depends on a table");
        Check.Equal(
            3L,
            await CountAsync(
                    scope.Source,
                    $"SELECT count(*) FROM information_schema.tables WHERE table_schema = '{scope.Schema}' AND table_name IN ('RsAuthor', 'RsPost', 'RsMemo')",
                    cancellation
                )
                .ConfigureAwait(false),
            "every model table is still present"
        );
    }

    // ---------------------------------------------------------------- A15 and A16

    private static string DatabaseName() => "drt_rs_" + RandomNumberGenerator.GetHexString(12, lowercase: true);

    private static PostgresSource ManagedSource(DatabaseServer server, string database)
    {
        PostgresSourceOptions options = PostgresServers.Options(server);
        options.Database = database;
        return new PostgresSource(options);
    }

    private static RsSchemaContext Managed(PostgresSource source, bool manage) =>
        new(new DbContextOptionsBuilder<RsSchemaContext>().UsePostgres(source, manage ? o => o.ManageDatabase() : null).Options);

    private static async Task<bool> DatabaseExistsAsync(DatabaseServer server, string database, CancellationToken cancellation)
    {
        await using var source = new PostgresSource(PostgresServers.Options(server));
        return await CountAsync(source, $"SELECT count(*) FROM pg_database WHERE datname = '{database}'", cancellation)
                .ConfigureAwait(false) == 1;
    }

    private static async Task DropDatabaseQuietlyAsync(DatabaseServer server, string database)
    {
        await using var source = new PostgresSource(PostgresServers.Options(server));
        DatabaseConnection connection = await source.OpenConnectionAsync(CancellationToken.None).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            await connection
                .CreateCommand($"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)")
                .ExecuteAsync(CancellationToken.None)
                .ConfigureAwait(false);
        }
    }

    public static async Task a15_manage_database_creates_a_missing_database_with_its_tables_and_drops_it(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        string database = DatabaseName();
        await using PostgresSource source = ManagedSource(server, database);
        try
        {
            await using RsSchemaContext db = Managed(source, manage: true);
            Check.True(
                !await DatabaseExistsAsync(server, database, cancellation).ConfigureAwait(false),
                "the database starts missing"
            );

            Check.True(
                await db.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false),
                "EnsureCreatedAsync returns true"
            );
            Check.True(
                await DatabaseExistsAsync(server, database, cancellation).ConfigureAwait(false),
                "the database was created"
            );
            Check.Equal(
                3L,
                await CountAsync(
                        source,
                        "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'public' AND table_name IN ('RsAuthor', 'RsPost', 'RsMemo')",
                        cancellation
                    )
                    .ConfigureAwait(false),
                "its tables were created"
            );
            db.Authors.Add(new RsAuthor { Name = "Ada" });
            await db.SaveChangesAsync(cancellation).ConfigureAwait(false);

            Check.True(
                await db.Database.EnsureDeletedAsync(cancellation).ConfigureAwait(false),
                "EnsureDeletedAsync returns true"
            );
            Check.True(
                !await DatabaseExistsAsync(server, database, cancellation).ConfigureAwait(false),
                "the database was dropped"
            );
            Check.True(
                !await db.Database.EnsureDeletedAsync(cancellation).ConfigureAwait(false),
                "the second EnsureDeletedAsync returns false"
            );
        }
        finally
        {
            await DropDatabaseQuietlyAsync(server, database).ConfigureAwait(false);
        }
    }

    public static async Task a16_a_database_with_another_session_is_not_dropped_and_no_database_is_touched_without_manage_database(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        string database = DatabaseName();
        await using PostgresSource source = ManagedSource(server, database);
        try
        {
            await using (RsSchemaContext unmanaged = Managed(source, manage: false))
            {
                await Check
                    .ThrowsAsync<DatabaseException>(
                        () => unmanaged.Database.EnsureCreatedAsync(cancellation),
                        "an unmanaged create of a missing database"
                    )
                    .ConfigureAwait(false);
            }
            Check.True(
                !await DatabaseExistsAsync(server, database, cancellation).ConfigureAwait(false),
                "without ManageDatabase no database is created"
            );

            await using RsSchemaContext managed = Managed(source, manage: true);
            Check.True(await managed.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false), "the managed create");

            await using (RsSchemaContext unmanaged = Managed(source, manage: false))
            {
                Check.True(
                    await unmanaged.Database.EnsureDeletedAsync(cancellation).ConfigureAwait(false),
                    "an unmanaged delete drops the tables"
                );
                Check.True(
                    await DatabaseExistsAsync(server, database, cancellation).ConfigureAwait(false),
                    "without ManageDatabase no database is dropped"
                );
                Check.True(
                    await unmanaged.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false),
                    "and the tables come back"
                );
            }

            PostgresSourceOptions otherOptions = PostgresServers.Options(server);
            otherOptions.Database = database;
            await using var other = new PostgresSource(otherOptions);
            DatabaseConnection session = await other.OpenConnectionAsync(cancellation).ConfigureAwait(false);
            await using (session.ConfigureAwait(false))
            {
                Exception failure = await Check
                    .ThrowsAsync<Exception>(
                        () => managed.Database.EnsureDeletedAsync(cancellation),
                        "dropping a database another session is connected to"
                    )
                    .ConfigureAwait(false);
                Check.True(failure is not BehaviourFailedException, "a failure");
                Check.Equal("55006", ServerError(failure)?.SqlState, "the server refuses the drop: another session is connected");
                Check.True(
                    await DatabaseExistsAsync(server, database, cancellation).ConfigureAwait(false),
                    "the database still exists after the refused drop"
                );
            }
        }
        finally
        {
            await DropDatabaseQuietlyAsync(server, database).ConfigureAwait(false);
        }
    }

    // ---------------------------------------------------------------- A17

    public static async Task a17_both_ensure_operations_throw_before_any_io_while_the_context_has_a_transaction(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        var log = new RsLog();
        await using RsSchemaContext db = Schema(scope.Source, log);

        IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            Check.True(db.Database.CurrentTransaction is not null, "the context has a current transaction");
            int before = log.Lines.Length;
            await Check
                .ThrowsAsync<InvalidOperationException>(
                    () => db.Database.EnsureCreatedAsync(cancellation),
                    "EnsureCreatedAsync in a transaction"
                )
                .ConfigureAwait(false);
            await Check
                .ThrowsAsync<InvalidOperationException>(
                    () => db.Database.EnsureDeletedAsync(cancellation),
                    "EnsureDeletedAsync in a transaction"
                )
                .ConfigureAwait(false);
            Check.Equal(before, log.Lines.Length, "the refusals sent nothing");
            await transaction.RollbackAsync(cancellation).ConfigureAwait(false);
        }
        Check.Equal(0L, await SchemaTablesAsync(scope, cancellation).ConfigureAwait(false), "nothing was created");
    }

    // ---------------------------------------------------------------- A18

    public static async Task a18_golden_ddl_writes_each_column_key_index_and_schema_form_as_the_design_states(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        var log = new RsLog();
        await using RsSchemaContext db = Schema(scope.Source, log);
        Check.True(await db.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false), "the create");

        string[] ddl = [.. log.Statements.Select(Flat).Where(s => s.StartsWith("CREATE", StringComparison.Ordinal))];
        string Statement(string prefix) => ddl.Single(s => s.StartsWith(prefix, StringComparison.Ordinal));

        string author = Statement(Create + "TABLE \"RsAuthor\"");
        foreach (
            string fragment in (string[])
                [
                    "\"Id\" integer NOT NULL GENERATED BY DEFAULT AS IDENTITY",
                    "\"Name\" text NOT NULL",
                    "\"Bio\" text DEFAULT 'none'",
                    "\"Active\" boolean NOT NULL DEFAULT true",
                    "CONSTRAINT \"PK_RsAuthor\" PRIMARY KEY (\"Id\")",
                ]
        )
            Check.True(author.Contains(fragment, StringComparison.Ordinal), $"RsAuthor has {fragment}: {author}");

        string post = Statement(Create + "TABLE \"RsPost\"");
        foreach (
            string fragment in (string[])
                [
                    "\"AuthorId\" integer NOT NULL",
                    "\"Number\" integer NOT NULL",
                    "\"Title\" character varying(40) NOT NULL",
                    "\"Stars\" integer NOT NULL DEFAULT 5",
                    "\"Ref\" uuid NOT NULL DEFAULT gen_random_uuid()",
                    "CONSTRAINT \"PK_RsPost\" PRIMARY KEY (\"AuthorId\", \"Number\")",
                ]
        )
            Check.True(post.Contains(fragment, StringComparison.Ordinal), $"RsPost has {fragment}: {post}");
        Check.True(!post.Contains("IDENTITY", StringComparison.Ordinal), "no identity on a composite key: " + post);

        string memo = Statement(Create + "TABLE \"RsMemo\"");
        Check.True(memo.Contains("\"Text\" text NOT NULL", StringComparison.Ordinal), "keyless text column: " + memo);
        Check.True(
            memo.Contains("\"Weight\" integer", StringComparison.Ordinal)
                && !memo.Contains("\"Weight\" integer NOT NULL", StringComparison.Ordinal),
            "nullable int: " + memo
        );
        Check.True(!memo.Contains("PRIMARY KEY", StringComparison.Ordinal), "a keyless table has no primary key: " + memo);

        Check.True(
            ddl.Contains("CREATE UNIQUE INDEX \"IX_RsAuthor_Name\" ON \"RsAuthor\" (\"Name\")"),
            "the unique index: " + string.Join(" | ", ddl)
        );
        Check.True(
            ddl.Contains("CREATE INDEX \"IX_RsPost_Title\" ON \"RsPost\" (\"Title\")"),
            "the plain index: " + string.Join(" | ", ddl)
        );

        // Schema-qualified names, and CREATE SCHEMA IF NOT EXISTS for the named schema.
        await scope
            .ExecuteAsync($"DROP SCHEMA IF EXISTS {RsQualifiedContext.SchemaName} CASCADE", cancellation)
            .ConfigureAwait(false);
        var qualifiedLog = new RsLog();
        try
        {
            await using var qualified = new RsQualifiedContext(
                new DbContextOptionsBuilder<RsQualifiedContext>().UsePostgres(scope.Source).UseLogger(qualifiedLog).Options
            );
            Check.True(await qualified.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false), "the qualified create");
            string[] q = [.. qualifiedLog.Statements.Select(Flat).Where(s => s.StartsWith("CREATE", StringComparison.Ordinal))];
            string schema = RsQualifiedContext.SchemaName;
            Check.True(
                q.Contains($"CREATE SCHEMA IF NOT EXISTS \"{schema}\""),
                "CREATE SCHEMA IF NOT EXISTS: " + string.Join(" | ", q)
            );
            Check.True(
                q.Any(s => s.StartsWith($"CREATE TABLE \"{schema}\".\"RsAuthor\" (", StringComparison.Ordinal)),
                "the table is schema-qualified: " + string.Join(" | ", q)
            );
            Check.True(
                q.Any(s => s.StartsWith($"CREATE TABLE \"{schema}\".\"RsMemo\" (", StringComparison.Ordinal)),
                "the keyless table is schema-qualified: " + string.Join(" | ", q)
            );
            Check.True(
                q.Contains($"CREATE INDEX \"IX_RsAuthor_Name\" ON \"{schema}\".\"RsAuthor\" (\"Name\")"),
                "the index names the qualified table: " + string.Join(" | ", q)
            );
            Check.True(await qualified.Database.EnsureDeletedAsync(cancellation).ConfigureAwait(false), "the qualified delete");
        }
        finally
        {
            await scope
                .ExecuteAsync($"DROP SCHEMA IF EXISTS {RsQualifiedContext.SchemaName} CASCADE", CancellationToken.None)
                .ConfigureAwait(false);
        }
    }

    // ---------------------------------------------------------------- A19

    public static async Task a19_a_long_convention_name_is_shortened_and_a_long_explicit_name_fails_before_any_statement(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        var log = new RsLog();
        await using (
            var db = new RsLongContext(
                new DbContextOptionsBuilder<RsLongContext>().UsePostgres(scope.Source).UseLogger(log).Options
            )
        )
        {
            Check.True(Encoding.UTF8.GetByteCount(RsLongContext.Table) <= 63, "the table itself fits");
            Check.True(await db.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false), "the create");
        }

        string[] ddl = [.. log.Statements.Select(Flat).Where(s => s.StartsWith("CREATE", StringComparison.Ordinal))];
        static string Shortened(string full)
        {
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(full));
            string suffix = "_" + Convert.ToHexString(hash)[..8];
            string head = full[..(63 - suffix.Length)];
            return head + suffix;
        }
        string pk = "PK_" + RsLongContext.Table;
        string ix = "IX_" + RsLongContext.Table + "_Label";
        Check.True(
            Encoding.UTF8.GetByteCount(pk) > 63 && Encoding.UTF8.GetByteCount(ix) > 63,
            "both conventional names are too long"
        );
        string table = ddl.Single(s => s.StartsWith("CREATE TABLE", StringComparison.Ordinal));
        string keyName = Regex.Match(table, "CONSTRAINT \"([^\"]+)\" PRIMARY KEY").Groups[1].Value;
        string indexName = Regex
            .Match(ddl.Single(s => s.StartsWith("CREATE INDEX", StringComparison.Ordinal)), "CREATE INDEX \"([^\"]+)\"")
            .Groups[1]
            .Value;
        Check.True(Encoding.UTF8.GetByteCount(keyName) <= 63 && keyName.Length > 0, "the key name fits in 63 bytes: " + keyName);
        Check.True(
            Encoding.UTF8.GetByteCount(indexName) <= 63 && indexName.Length > 0,
            "the index name fits in 63 bytes: " + indexName
        );
        Check.Equal(
            Shortened(pk).ToUpperInvariant(),
            keyName.ToUpperInvariant(),
            "the key name is the first bytes, _ and 8 hex digits of the SHA-256 of the full name"
        );
        Check.Equal(Shortened(ix).ToUpperInvariant(), indexName.ToUpperInvariant(), "the index name is shortened the same way");

        // Deterministic: the same model on a second schema gives the same names.
        await using SchemaScope second = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        var again = new RsLog();
        await using (
            var db = new RsLongContext(
                new DbContextOptionsBuilder<RsLongContext>().UsePostgres(second.Source).UseLogger(again).Options
            )
        )
            Check.True(await db.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false), "the second create");
        Check.True(
            again.Statements.Select(Flat).Any(s => s.Contains($"\"{keyName}\"", StringComparison.Ordinal)),
            "the same key name again"
        );

        // An explicit name, table, column or schema over the limit fails before any statement.
        await Refused<RsLongIndexContext>(scope, RsLongIndexContext.IndexName, o => new RsLongIndexContext(o), cancellation)
            .ConfigureAwait(false);
        await Refused<RsLongTableContext>(scope, RsLongTableContext.TableName, o => new RsLongTableContext(o), cancellation)
            .ConfigureAwait(false);
        await Refused<RsLongColumnContext>(scope, RsLongColumnContext.ColumnName, o => new RsLongColumnContext(o), cancellation)
            .ConfigureAwait(false);
        await Refused<RsLongSchemaContext>(scope, RsLongSchemaContext.SchemaName, o => new RsLongSchemaContext(o), cancellation)
            .ConfigureAwait(false);
    }

    private static async Task Refused<
        [System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(
            System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicProperties
        )]
            TContext
    >(SchemaScope scope, string name, Func<DbContextOptions<TContext>, TContext> create, CancellationToken cancellation)
        where TContext : DbContext
    {
        var log = new RsLog();
        await using TContext db = create(
            new DbContextOptionsBuilder<TContext>().UsePostgres(scope.Source).UseLogger(log).Options
        );
        InvalidOperationException refused = await Check
            .ThrowsAsync<InvalidOperationException>(() => db.Database.EnsureCreatedAsync(cancellation), typeof(TContext).Name)
            .ConfigureAwait(false);
        Check.True(
            refused.Message.Contains(name, StringComparison.Ordinal),
            $"{typeof(TContext).Name}: the message names the identifier: {refused.Message}"
        );
        Check.Equal(0, log.Statements.Length, $"{typeof(TContext).Name}: no statement was sent");
    }

    // ---------------------------------------------------------------- A23

    public static async Task a23_an_array_hole_with_null_elements_reaches_the_server_in_order(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using RsLibrary db = Library(scope, new RsLog());

        int?[] values = [1, null, 3];
        List<int?> read = await db
            .Database.SqlQuery<int?>($"SELECT x AS \"Value\" FROM unnest({values}) WITH ORDINALITY AS t(x, n) ORDER BY n")
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(
            "1,-,3",
            string.Join(",", read.Select(v => v?.ToString(CultureInfo.InvariantCulture) ?? "-")),
            "elements in order, nulls included"
        );

        List<int> length = await db
            .Database.SqlQuery<int>($"SELECT cardinality({values}) AS \"Value\"")
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(3, length.Single(), "the array has three elements");
    }

    // ---------------------------------------------------------------- A24

    public static async Task a24_executesqlraw_without_arguments_runs_a_script_and_with_a_hole_one_statement(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE TABLE {scope.Schema}.\"Books\" (\"Id\" int PRIMARY KEY, \"Title\" text NOT NULL, \"Year\" int NOT NULL, \"Price\" numeric)",
                cancellation
            )
            .ConfigureAwait(false);
        await scope.ExecuteAsync(SeedSql, cancellation).ConfigureAwait(false);
        await using RsLibrary db = Library(scope, new RsLog());

        int sum = await db
            .Database.ExecuteSqlRawAsync(
                "UPDATE \"Books\" SET \"Title\" = 'u' WHERE \"Year\" > 1980; DELETE FROM \"Books\" WHERE \"Year\" < 1965; INSERT INTO \"Books\" VALUES (7, 'Solaris', 1961, NULL), (8, 'Roadside Picnic', 1971, NULL); SET LOCAL x.y = '1'",
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal(3 + 1 + 2, sum, "the sum of the statements' row counts (3 updated, 1 deleted, 2 inserted, SET counts 0)");
        Check.Equal(
            7L,
            await CountAsync(scope.Source, "SELECT count(*) FROM \"Books\"", cancellation).ConfigureAwait(false),
            "the script's statements all ran"
        );

        DatabaseException failure = await Check
            .ThrowsAsync<DatabaseException>(
                () =>
                    db.Database.ExecuteSqlRawAsync(
                        "UPDATE \"Books\" SET \"Title\" = {0} WHERE \"Id\" = 1; DELETE FROM \"Books\"",
                        ["c"],
                        cancellation
                    ),
                "a two-statement text with a hole"
            )
            .ConfigureAwait(false);
        Check.Equal("42601", ServerError(failure)?.SqlState, "the server's own error for a second statement in a prepared text");
        Check.Equal(
            7L,
            await CountAsync(scope.Source, "SELECT count(*) FROM \"Books\"", cancellation).ConfigureAwait(false),
            "the refused text changed nothing"
        );
    }

    // ---------------------------------------------------------------- A25

    public static async Task a25_executesqlraw_with_a_token_binds_the_token_and_sends_no_parameter(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE TABLE {scope.Schema}.\"Books\" (\"Id\" int PRIMARY KEY, \"Title\" text NOT NULL, \"Year\" int NOT NULL, \"Price\" numeric)",
                cancellation
            )
            .ConfigureAwait(false);
        await scope.ExecuteAsync(SeedSql, cancellation).ConfigureAwait(false);
        var log = new RsLog();
        await using RsLibrary db = Library(scope, log, sensitive: true);

        int affected = await db
            .Database.ExecuteSqlRawAsync("UPDATE \"Books\" SET \"Title\" = 'u' WHERE \"Id\" = 1", cancellation)
            .ConfigureAwait(false);
        Check.Equal(1, affected, "a live token runs the text");
        string sent = log.Lines.Last(l => l.Contains("UPDATE", StringComparison.Ordinal));
        Check.True(!sent.Contains("[Parameters:", StringComparison.Ordinal), "no parameter was sent: " + sent);

        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync().ConfigureAwait(false);
        await Check
            .ThrowsAsync<OperationCanceledException>(
                () => db.Database.ExecuteSqlRawAsync("UPDATE \"Books\" SET \"Title\" = 'gone' WHERE \"Id\" = 2", cancelled.Token),
                "a cancelled token"
            )
            .ConfigureAwait(false);
        Check.Equal(
            0L,
            await CountAsync(scope.Source, "SELECT count(*) FROM \"Books\" WHERE \"Title\" = 'gone'", cancellation)
                .ConfigureAwait(false),
            "the cancelled command did not run"
        );

        using var running = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        var watch = Stopwatch.StartNew();
        await Check
            .ThrowsAsync<OperationCanceledException>(
                () => db.Database.ExecuteSqlRawAsync("SELECT pg_sleep(30)", running.Token),
                "a token cancelled while the command runs"
            )
            .ConfigureAwait(false);
        Check.True(watch.Elapsed < TimeSpan.FromSeconds(15), $"the command was cancelled, not waited out: {watch.Elapsed}");
    }

    // ---------------------------------------------------------------- A26

    public static async Task a26_a_failing_executesql_in_a_user_transaction_leaves_the_transaction_usable(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE TABLE {scope.Schema}.\"Books\" (\"Id\" int PRIMARY KEY, \"Title\" text NOT NULL, \"Year\" int NOT NULL, \"Price\" numeric)",
                cancellation
            )
            .ConfigureAwait(false);
        await using RsLibrary db = Library(scope, new RsLog());

        IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            int zero = 0;
            DatabaseException failure = await Check
                .ThrowsAsync<DatabaseException>(
                    () => db.Database.ExecuteSqlAsync($"UPDATE \"Books\" SET \"Year\" = 1 / {zero}", cancellation),
                    "a failing ExecuteSqlAsync"
                )
                .ConfigureAwait(false);

            db.Books.Add(
                new RsBook
                {
                    Id = 1,
                    Title = "Dune",
                    Year = 1965,
                }
            );
            Check.Equal(
                1,
                await db.SaveChangesAsync(cancellation).ConfigureAwait(false),
                "a later save in the transaction works"
            );
            await transaction.CommitAsync(cancellation).ConfigureAwait(false);
        }
        Check.Equal(
            1L,
            await CountAsync(scope.Source, "SELECT count(*) FROM \"Books\"", cancellation).ConfigureAwait(false),
            "the save committed"
        );
    }

    // ---------------------------------------------------------------- A27

    public static async Task a27_two_concurrent_ensurecreated_calls_both_complete_one_true_and_one_false(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        for (int round = 0; round < 3; round++)
        {
            await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
            await using RsSchemaContext first = Schema(scope.Source, new RsLog());
            await using RsSchemaContext second = Schema(scope.Source, new RsLog());

            Task<bool> a = Task.Run(() => first.Database.EnsureCreatedAsync(cancellation), cancellation);
            Task<bool> b = Task.Run(() => second.Database.EnsureCreatedAsync(cancellation), cancellation);
            bool[] results = await Task.WhenAll(a, b).ConfigureAwait(false);

            Check.Equal("False,True", string.Join(",", results.Order()), $"round {round}: one true and one false");
            Check.Equal(
                3L,
                await SchemaTablesAsync(scope, cancellation).ConfigureAwait(false),
                $"round {round}: the tables exist once"
            );
        }
    }

    // ---------------------------------------------------------------- A28

    public static async Task a28_an_alias_that_differs_from_a_mapped_column_only_in_case_fails_naming_the_column(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using RsLibrary db = Library(scope, new RsLog());

        Exception uncomposed = await Check
            .ThrowsAsync<Exception>(
                () => db.Database.SqlQuery<int>($"SELECT 1 AS Value").ToListAsync(cancellation),
                "an unquoted alias, nothing composed"
            )
            .ConfigureAwait(false);
        Check.True(uncomposed is not BehaviourFailedException, "a failure");
        Check.Equal(
            "The result has no column named Value; PostgreSQL folds an unquoted alias to lower case, so write AS \"Value\".",
            uncomposed.Message,
            "the failure names the column"
        );

        Exception composed = await Check
            .ThrowsAsync<Exception>(
                () => db.Database.SqlQuery<int>($"SELECT 1 AS Value").Where(v => v > 0).ToListAsync(cancellation),
                "an unquoted alias, an operator composed"
            )
            .ConfigureAwait(false);
        Check.True(composed is not BehaviourFailedException, "a failure");
        Check.Equal("42703", ServerError(composed)?.SqlState, "the composed failure is the server's undefined column");
        Check.True(
            Messages(composed).Contains("Value", StringComparison.Ordinal),
            "the composed failure names the column: " + Messages(composed)
        );

        List<int> quoted = await db
            .Database.SqlQuery<int>($"SELECT 1 AS \"Value\"")
            .Where(v => v > 0)
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(1, quoted.Single(), "the quoted alias works composed");
    }

    // ---------------------------------------------------------------- A29

    public static async Task a29_a_generated_property_the_database_cannot_fill_makes_ensurecreated_throw_before_any_statement(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        var log = new RsLog();
        await using var db = new RsGeneratedContext(
            new DbContextOptionsBuilder<RsGeneratedContext>().UsePostgres(scope.Source).UseLogger(log).Options
        );

        InvalidOperationException refused = await Check
            .ThrowsAsync<InvalidOperationException>(
                () => db.Database.EnsureCreatedAsync(cancellation),
                "a generated string with no default SQL"
            )
            .ConfigureAwait(false);
        Check.True(
            refused.Message.Contains("Slug", StringComparison.Ordinal),
            "the message names the property: " + refused.Message
        );
        Check.Equal(0, log.Statements.Length, "no statement was sent");
        Check.Equal(0L, await SchemaTablesAsync(scope, cancellation).ConfigureAwait(false), "nothing was created");
    }

    // ---------------------------------------------------------------- A30

    public static async Task a30_keyless_reads_keyless_projections_and_sqlquery_over_a_keyed_entity_leave_the_tracker_empty(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE TABLE {scope.Schema}.\"Books\" (\"Id\" int PRIMARY KEY, \"Title\" text NOT NULL, \"Year\" int NOT NULL, \"Price\" numeric)",
                cancellation
            )
            .ConfigureAwait(false);
        await scope.ExecuteAsync(SeedSql, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE VIEW {scope.Schema}.\"BookView\" AS SELECT \"Title\", \"Year\" FROM {scope.Schema}.\"Books\"",
                cancellation
            )
            .ConfigureAwait(false);
        var log = new RsLog();
        await using RsLibrary db = Library(scope, log);

        List<RsBookView> keyless = await db.Set<RsBookView>().ToListAsync(cancellation).ConfigureAwait(false);
        Check.Equal(Seed.Length, keyless.Count, "the keyless set reads every row (without AsNoTracking)");

        List<RsHolder> holders = await db.Set<RsBookView>()
            .Select(v => new RsHolder(v, v.Year))
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(Seed.Length, holders.Count, "a keyless entity inside a projection");

        List<RsBook> keyed = await db
            .Database.SqlQuery<RsBook>($"SELECT * FROM \"Books\"")
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(Seed.Length, keyed.Count, "SqlQuery over a keyed model entity");
        foreach (RsBook book in keyed)
            book.Title += "!";

        int before = log.Statements.Length;
        Check.Equal(
            0,
            await db.SaveChangesAsync(cancellation).ConfigureAwait(false),
            "the tracker is empty: a save writes nothing"
        );
        Check.Equal(before, log.Statements.Length, "and sends no statement");
        Check.Equal(
            0L,
            await CountAsync(scope.Source, "SELECT count(*) FROM \"Books\" WHERE \"Title\" LIKE '%!'", cancellation)
                .ConfigureAwait(false),
            "the keyed rows were not written"
        );
        // An identity-resolved read would return the same instance twice; an untracked one never does.
        List<RsBook> again = await db
            .Database.SqlQuery<RsBook>($"SELECT * FROM \"Books\" WHERE \"Id\" = 1")
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.True(!ReferenceEquals(again.Single(), keyed.Single(b => b.Id == 1)), "a second SqlQuery returns a new instance");
    }

    // ---------------------------------------------------------------- A31

    public static async Task a31_an_uncomposed_insert_returning_whose_connection_breaks_is_sent_once_with_outcome_unknown(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE TABLE {scope.Schema}.\"Books\" (\"Id\" int PRIMARY KEY, \"Title\" text NOT NULL, \"Year\" int NOT NULL, \"Price\" numeric)",
                cancellation
            )
            .ConfigureAwait(false);
        var log = new RsLog();
        await using RsLibrary db = Library(scope, log, retries: 3);
        string tag = "rs31" + RandomNumberGenerator.GetHexString(10, lowercase: true);

        // A second session holds the key, so the INSERT is sent and then waits on its lock.
        DatabaseConnection holder = await scope.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (holder.ConfigureAwait(false))
        {
            DatabaseTransaction held = await holder
                .BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, cancellation)
                .ConfigureAwait(false);
            await using (held.ConfigureAwait(false))
            {
                await holder
                    .CreateCommand("INSERT INTO \"Books\" VALUES (1, 'holder', 1, NULL)")
                    .ExecuteAsync(cancellation)
                    .ConfigureAwait(false);

                using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                limit.CancelAfter(TimeSpan.FromSeconds(40));
                Task<List<RsBook>> insert = db
                    .Database.SqlQueryRaw<RsBook>(
                        "INSERT INTO \"Books\" VALUES (1, 'sent', 2, NULL) /* "
                            + tag
                            + " */ RETURNING \"Id\", \"Title\", \"Year\", \"Price\""
                    )
                    .ToListAsync(limit.Token);

                long terminated = 0;
                var watch = Stopwatch.StartNew();
                while (terminated == 0 && watch.Elapsed < TimeSpan.FromSeconds(20))
                {
                    terminated = await CountAsync(
                            scope.Source,
                            $"SELECT count(pg_terminate_backend(pid)) FROM pg_stat_activity WHERE query LIKE '%{tag}%' AND query NOT LIKE '%pg_terminate_backend%' AND wait_event_type = 'Lock' AND pid <> pg_backend_pid()",
                            cancellation
                        )
                        .ConfigureAwait(false);
                    if (terminated == 0)
                        await Task.Delay(50, cancellation).ConfigureAwait(false);
                }
                Check.Equal(1L, terminated, "the INSERT was sent and waiting; its backend was terminated");

                Exception failure = await Check
                    .ThrowsAsync<Exception>(() => insert, "the INSERT whose connection broke")
                    .ConfigureAwait(false);
                Check.True(failure is not BehaviourFailedException, "the failure is the driver's");
                DatabaseException? driver = null;
                for (Exception? e = failure; e is not null && driver is null; e = e.InnerException)
                    driver = e as DatabaseException;
                Check.True(driver is not null, "a DatabaseException: " + failure);
                Check.True(driver!.OutcomeUnknown, "OutcomeUnknown is true: " + driver);
                await held.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }

        int attempts = log.Lines.Count(l =>
            l.StartsWith("Executed (", StringComparison.Ordinal) && l.Contains(tag, StringComparison.Ordinal)
        );
        Check.Equal(
            1,
            attempts,
            "the statement was logged once, so sent once, under a retrying strategy: "
                + string.Join(" || ", log.Lines.Where(l => l.Contains(tag, StringComparison.Ordinal)))
        );
        Check.Equal(
            0L,
            await CountAsync(scope.Source, "SELECT count(*) FROM \"Books\"", cancellation).ConfigureAwait(false),
            "nothing was inserted"
        );
    }

    // ---------------------------------------------------------------- A32

    public static async Task a32_an_uncomposed_read_of_a_citext_column_fails_naming_it_and_a_composed_one_reads_it(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE TABLE {scope.Schema}.\"RsCi\" (\"Id\" int PRIMARY KEY, \"Name\" public.citext NOT NULL)",
                cancellation
            )
            .ConfigureAwait(false);
        await scope.ExecuteAsync("INSERT INTO \"RsCi\" VALUES (1, 'Ada'), (2, 'bo')", cancellation).ConfigureAwait(false);
        await using var db = new RsCitextContext(
            new DbContextOptionsBuilder<RsCitextContext>().UsePostgres(scope.Source).Options
        );

        Exception thrown = await Check
            .ThrowsAsync<Exception>(
                () => db.Set<RsCitext>().FromSql($"SELECT * FROM \"RsCi\"").AsNoTracking().ToListAsync(cancellation),
                "an uncomposed read of citext"
            )
            .ConfigureAwait(false);
        Check.True(thrown is not BehaviourFailedException, "a failure");
        Check.True(thrown.Message.Contains("Name", StringComparison.Ordinal), "the failure names the column: " + thrown.Message);
        Check.True(
            thrown.Message.Contains("citext", StringComparison.OrdinalIgnoreCase)
                || thrown.Message.Contains("server type", StringComparison.OrdinalIgnoreCase),
            "the failure names the server type: " + thrown.Message
        );

        // The same read of a scalar `Value` column fails too, naming the column.
        InvalidCastException scalar = await Check
            .ThrowsAsync<InvalidCastException>(
                () => db.Database.SqlQuery<string>($"SELECT \"Name\" AS \"Value\" FROM \"RsCi\"").ToListAsync(cancellation),
                "an uncomposed scalar read of citext"
            )
            .ConfigureAwait(false);
        Check.True(
            scalar.Message.Contains("Value", StringComparison.Ordinal),
            "the scalar failure names the column: " + scalar.Message
        );

        List<RsCitext> composed = await db.Set<RsCitext>()
            .FromSql($"SELECT * FROM \"RsCi\"")
            .OrderBy(c => c.Id)
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(
            "Ada,bo",
            string.Join(",", composed.Select(c => c.Name)),
            "the same query with an operator composed reads it"
        );
    }
}
#endif

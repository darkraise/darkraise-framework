#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
using System.Globalization;
using System.Runtime.CompilerServices;
using Darkraise.Data.Drivers;
using Darkraise.Logging;

namespace Darkraise.Data.Testing.Behaviour.Orm;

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

// The data-raw-sql-schema acceptance rows with no provider-neutral twin, on every provider. Each PostgreSQL text is the
// one the PostgreSQL-only row sent (schema-qualified DDL included); MySQL's has backticks, and no array or timestamptz.
public static class RawSqlSchemaServerAcceptance
{
    private const int SeedCount = 6;

    private const string SeedSql =
        "INSERT INTO \"Books\" VALUES (1, 'Dune', 1965, NULL), (2, 'Neuromancer', 1984, 9.5), (3, 'Hyperion', 1989, 12.25), "
        + "(4, 'Solaris', 1961, NULL), (5, 'Snow Crash', 1992, 7), (6, 'Ubik', 1969, 11)";

    private static readonly string[] Sentinels = ["qzSENTINELqz", "7654321", "7654325", "7654326", "7654.321", "2087", "424242"];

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
    }

    private static RsLibrary Library(ServerScope scope, RsLog log) =>
        new(scope.Options<RsLibrary>(builder => builder.UseLogger(log).EnableSensitiveDataLogging(false)));

    private static string Schema(ServerScope scope) => scope.Home;

    private static string T(ServerScope scope, string postgres) => scope.Quoted(postgres);

    private static async Task<long> CountAsync(DatabaseSource source, string sql, CancellationToken cancellation)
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

    private static async Task<long> SchemaTablesAsync(ServerScope scope, CancellationToken cancellation) =>
        await CountAsync(
                scope.Source,
                scope.InformationSchema(
                    "SELECT count(*) FROM information_schema.tables WHERE table_schema = '"
                        + scope.Ddl(Schema(scope), scope.DatabaseName, scope.Home)
                        + "'"
                ),
                cancellation
            )
            .ConfigureAwait(false);

    // ---------------------------------------------------------------- A3

    public static async Task a3_no_hole_value_appears_in_the_command_text_of_any_raw_api(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                scope.Ddl(
                    $"CREATE TABLE {Schema(scope)}.\"Books\" (\"Id\" int PRIMARY KEY, \"Title\" text NOT NULL, \"Year\" int NOT NULL, \"Price\" numeric)",
                    "CREATE TABLE `Books` (`Id` int PRIMARY KEY, `Title` longtext NOT NULL, `Year` int NOT NULL, `Price` decimal(10,2))",
                    "CREATE TABLE [Books] ([Id] int PRIMARY KEY, [Title] nvarchar(max) NOT NULL, [Year] int NOT NULL, [Price] decimal(10,2))"
                ),
                cancellation
            )
            .ConfigureAwait(false);
        await scope.ExecuteAsync(T(scope, SeedSql), cancellation).ConfigureAwait(false);
        var log = new RsLog();
        await using RsLibrary db = Library(scope, log);

        string text = "qzSENTINELqz";
        int number = 7654321;
        int[] ids = [7654325, 7654326];
        decimal money = 7654.321m;
        RsTier tier = RsTier.Sentinel;
        DateTime date = new(2087, 6, 5, 4, 3, 2, DateTimeKind.Utc);

        // MySQL and SQL Server have no array parameter and no timestamptz: their texts take one hole per id and YEAR().
        bool arrays = scope.By(postgres: true, mysql: false, sqlserver: false);
        const string BracketedRaw =
            "[Title] = {0} OR [Year] = {1} OR [Id] IN ({2}, {3}) OR [Price] = {4} OR [Year] = {5} OR [Year] = YEAR({6})";
        string pred = scope.Ddl(
            "\"Title\" = $1 OR \"Year\" = $2 OR \"Id\" = ANY($3) OR \"Price\" = $4 OR \"Year\" = $5 OR \"Year\" = EXTRACT(year FROM $6::timestamptz)",
            "`Title` = ? OR `Year` = ? OR `Id` IN (?, ?) OR `Price` = ? OR `Year` = ? OR `Year` = YEAR(?)",
            Bracketed(0)
        );
        string rawPred = scope.Ddl(
            "\"Title\" = {0} OR \"Year\" = {1} OR \"Id\" = ANY({2}) OR \"Price\" = {3} OR \"Year\" = {4} OR \"Year\" = EXTRACT(year FROM {5}::timestamptz)",
            "`Title` = {0} OR `Year` = {1} OR `Id` IN ({2}, {3}) OR `Price` = {4} OR `Year` = {5} OR `Year` = YEAR({6})",
            BracketedRaw
        );
        object[] args = arrays ? [text, number, ids, money, tier, date] : [text, number, ids[0], ids[1], money, tier, date];
        string selectAllRaw = T(scope, "SELECT * FROM \"Books\" WHERE ") + rawPred;
        string selectIdsRaw = T(scope, "SELECT \"Id\" AS \"Value\" FROM \"Books\" WHERE ") + rawPred;
        string updateRaw = T(scope, "UPDATE \"Books\" SET \"Title\" = \"Title\" WHERE ") + rawPred;
        string selectAll = T(scope, "SELECT * FROM \"Books\" WHERE ") + pred;
        string selectIds = T(scope, "SELECT \"Id\" AS \"Value\" FROM \"Books\" WHERE ") + pred;
        string update = T(scope, "UPDATE \"Books\" SET \"Title\" = \"Title\" WHERE ") + pred;

        // FromSql, uncomposed
        _ = await db
            .Books.FromSql(FormattableStringFactory.Create(selectAllRaw, args))
            .AsNoTracking()
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Same(log, selectAll, "FromSql");

        // FromSqlRaw, uncomposed
        _ = await db.Books.FromSqlRaw(selectAllRaw, args).AsNoTracking().ToListAsync(cancellation).ConfigureAwait(false);
        Same(log, selectAll, "FromSqlRaw");

        // SqlQuery, uncomposed
        _ = await db
            .Database.SqlQuery<int>(FormattableStringFactory.Create(selectIdsRaw, args))
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Same(log, selectIds, "SqlQuery");

        // SqlQueryRaw, uncomposed
        _ = await db.Database.SqlQueryRaw<int>(selectIdsRaw, args).ToListAsync(cancellation).ConfigureAwait(false);
        Same(log, selectIds, "SqlQueryRaw");

        // ExecuteSqlAsync
        _ = await db
            .Database.ExecuteSqlAsync(FormattableStringFactory.Create(updateRaw, args), cancellation)
            .ConfigureAwait(false);
        Same(log, update, "ExecuteSqlAsync");

        // ExecuteSqlRawAsync with arguments
        _ = await db.Database.ExecuteSqlRawAsync(updateRaw, args).ConfigureAwait(false);
        Same(log, update, "ExecuteSqlRawAsync");

        // Composed: the caller's text becomes a derived table, the operators' own values are parameters too.
        string floor = "qzFLOORqz";
        _ = await db
            .Books.FromSql(FormattableStringFactory.Create(selectAllRaw, args))
            .Where(b => b.Title != floor)
            .OrderBy(b => b.Id)
            .Take(2)
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        string composed = log.Statements[^1];
        // TOP stands before the text on SQL Server, so its parameter is numbered before the holes.
        string paged = scope.Ddl(selectAll, selectAll, "SELECT * FROM [Books] WHERE " + Bracketed(1));
        Check.True(
            composed.Contains(T(scope, "FROM (") + paged + T(scope, ") AS \"t0\""), StringComparison.Ordinal),
            "composed FromSql wraps the text: " + composed
        );
        foreach (string sentinel in Sentinels.Append(floor))
            Check.True(
                !composed.Contains(sentinel, StringComparison.Ordinal),
                $"the composed text holds no {sentinel}: {composed}"
            );

        _ = await db
            .Database.SqlQueryRaw<int>(selectIdsRaw, args)
            .Where(v => v > 0)
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        composed = log.Statements[^1];
        Check.True(
            composed.Contains(T(scope, "FROM (") + selectIds + T(scope, ") AS \"t0\""), StringComparison.Ordinal),
            "composed SqlQueryRaw wraps the text: " + composed
        );
        foreach (string sentinel in Sentinels)
            Check.True(
                !composed.Contains(sentinel, StringComparison.Ordinal),
                $"the composed text holds no {sentinel}: {composed}"
            );

        static string Bracketed(int first) =>
            string.Format(
                CultureInfo.InvariantCulture,
                BracketedRaw,
                [.. Enumerable.Range(first, 7).Select(hole => "@p" + hole.ToString(CultureInfo.InvariantCulture))]
            );

        static void Same(RsLog log, string expected, string api)
        {
            string sent = log.Statements[^1];
            Check.Equal(expected, sent, $"{api} sends the caller's text with placeholders and nothing else");
            foreach (string sentinel in Sentinels)
                Check.True(!sent.Contains(sentinel, StringComparison.Ordinal), $"{api}: the text holds no {sentinel}");
        }
    }

    // ---------------------------------------------------------------- A17

    public static async Task a17_both_ensure_operations_throw_before_any_io_while_the_context_has_a_transaction(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        var log = new RsLog();
        await using RsLibrary db = Library(scope, log);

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

    // ---------------------------------------------------------------- A29

    public static async Task a29_a_generated_property_the_database_cannot_fill_makes_ensurecreated_throw_before_any_statement(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        var log = new RsLog();
        await using var db = new RsGeneratedContext(scope.Options<RsGeneratedContext>(builder => builder.UseLogger(log)));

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
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                scope.Ddl(
                    $"CREATE TABLE {Schema(scope)}.\"Books\" (\"Id\" int PRIMARY KEY, \"Title\" text NOT NULL, \"Year\" int NOT NULL, \"Price\" numeric)",
                    "CREATE TABLE `Books` (`Id` int PRIMARY KEY, `Title` longtext NOT NULL, `Year` int NOT NULL, `Price` decimal(10,2))",
                    "CREATE TABLE [Books] ([Id] int PRIMARY KEY, [Title] nvarchar(max) NOT NULL, [Year] int NOT NULL, [Price] decimal(10,2))"
                ),
                cancellation
            )
            .ConfigureAwait(false);
        await scope.ExecuteAsync(T(scope, SeedSql), cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                scope.Ddl(
                    $"CREATE VIEW {Schema(scope)}.\"BookView\" AS SELECT \"Title\", \"Year\" FROM {Schema(scope)}.\"Books\"",
                    "CREATE VIEW `BookView` AS SELECT `Title`, `Year` FROM `Books`",
                    "CREATE VIEW [BookView] AS SELECT [Title], [Year] FROM [Books]"
                ),
                cancellation
            )
            .ConfigureAwait(false);
        var log = new RsLog();
        await using RsLibrary db = Library(scope, log);

        List<RsBookView> keyless = await db.Set<RsBookView>().ToListAsync(cancellation).ConfigureAwait(false);
        Check.Equal(SeedCount, keyless.Count, "the keyless set reads every row (without AsNoTracking)");

        List<RsHolder> holders = await db.Set<RsBookView>()
            .Select(v => new RsHolder(v, v.Year))
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(SeedCount, holders.Count, "a keyless entity inside a projection");

        List<RsBook> keyed = await db
            .Database.SqlQuery<RsBook>(FormattableStringFactory.Create(T(scope, "SELECT * FROM \"Books\"")))
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(SeedCount, keyed.Count, "SqlQuery over a keyed model entity");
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
            await CountAsync(scope.Source, T(scope, "SELECT count(*) FROM \"Books\" WHERE \"Title\" LIKE '%!'"), cancellation)
                .ConfigureAwait(false),
            "the keyed rows were not written"
        );
        // An identity-resolved read would return the same instance twice; an untracked one never does.
        List<RsBook> again = await db
            .Database.SqlQuery<RsBook>(FormattableStringFactory.Create(T(scope, "SELECT * FROM \"Books\" WHERE \"Id\" = 1")))
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.True(!ReferenceEquals(again.Single(), keyed.Single(b => b.Id == 1)), "a second SqlQuery returns a new instance");
    }
}
#endif

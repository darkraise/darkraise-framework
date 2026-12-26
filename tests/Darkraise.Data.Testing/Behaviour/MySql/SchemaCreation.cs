#if DATA_DRIVER_MYSQL
using System.Globalization;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Data.Providers;
using Darkraise.Data.Sql;
using Darkraise.Data.Testing.Behaviour.Orm;
using Darkraise.Logging;

namespace Darkraise.Data.Testing.Behaviour.MySql;

// Schema creation on MySQL (spec §3.8): DDL commits implicitly, so the ensure operations run without a transaction under
// server-wide named locks whose names hold the database.
public static class SchemaCreation
{
    // A24.
    public static async Task Mysql_schema_creation_create_twice_and_concurrently(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        var log = new DdlLog();
        await using (var context = new SchemaCreationContext(scope.Options<SchemaCreationContext>(o => o.UseLogger(log))))
        {
            Check.True(await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false), "the first create");
            Check.Equal(2, await TableCountAsync(scope, scope.DatabaseName, cancellation).ConfigureAwait(false), "tables");
            IReadOnlyList<object?[]> indexes = await scope
                .ReadAsync(
                    "SELECT DISTINCT INDEX_NAME FROM information_schema.STATISTICS WHERE TABLE_SCHEMA = DATABASE() "
                        + "AND INDEX_NAME LIKE 'IX%' ORDER BY INDEX_NAME",
                    cancellation
                )
                .ConfigureAwait(false);
            Check.Equal(
                "IX_SchemaAuthor_Name IX_SchemaBook_AuthorId IX_SchemaBook_Title",
                string.Join(" ", indexes.Select(row => row[0])),
                "the indexes"
            );
            IReadOnlyList<object?[]> keys = await scope
                .ReadAsync(
                    "SELECT CONSTRAINT_NAME, DELETE_RULE FROM information_schema.REFERENTIAL_CONSTRAINTS "
                        + "WHERE CONSTRAINT_SCHEMA = DATABASE()",
                    cancellation
                )
                .ConfigureAwait(false);
            Check.Equal(
                "FK_SchemaBook_SchemaAuthor_AuthorId:CASCADE",
                string.Join(" ", keys.Select(row => $"{row[0]}:{row[1]}")),
                "the foreign key"
            );
            Check.True(
                log.Statements.Any(s => s.StartsWith("SELECT GET_LOCK('darkraise_schema_", StringComparison.Ordinal)),
                "the create takes the schema lock: " + string.Join(" | ", log.Statements)
            );
            Check.True(
                log.Statements.Any(s => s == "SELECT RELEASE_ALL_LOCKS()"),
                "the create releases its locks: " + string.Join(" | ", log.Statements)
            );

            log.Clear();
            Check.True(!await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false), "the second create");
            Check.Equal("", string.Join(" | ", log.Ddl), "the second create's DDL");
            Check.True(await context.Database.EnsureDeletedAsync(cancellation).ConfigureAwait(false), "the delete");
        }

        // Two concurrent creates: the lock serialises them, so one creates and the other finds every table.
        await using (var first = new SchemaCreationContext(scope.Options<SchemaCreationContext>()))
        await using (var second = new SchemaCreationContext(scope.Options<SchemaCreationContext>()))
        {
            bool[] results = await Task.WhenAll(
                    first.Database.EnsureCreatedAsync(cancellation),
                    second.Database.EnsureCreatedAsync(cancellation)
                )
                .ConfigureAwait(false);
            Check.Equal("False True", string.Join(" ", results.Order()), "the concurrent creates");
            Check.True(await first.Database.EnsureDeletedAsync(cancellation).ConfigureAwait(false), "the delete");
        }

        // Another session holds the tables' lock past the command timeout: the call fails naming the lock, with no DDL.
        await using var shortTimeout = ShortTimeoutSource(server, scope.DatabaseName);
        log.Clear();
        await using (
            var context = new SchemaCreationContext(
                new DbContextOptionsBuilder<SchemaCreationContext>().UseMySql(shortTimeout).UseLogger(log).Options
            )
        )
        {
            string name = TablesLockName(context, scope.DatabaseName);
            DatabaseConnection holder = await scope.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
            await using (holder.ConfigureAwait(false))
            {
                Check.Equal(
                    1L,
                    await ScalarAsync(holder, $"SELECT GET_LOCK('{name}', 0)", cancellation).ConfigureAwait(false),
                    "held"
                );
                DatabaseTimeoutException? timeout = null;
                try
                {
                    await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
                }
                catch (DatabaseTimeoutException error)
                {
                    timeout = error;
                }
                Check.True(timeout is not null, "the create waiting on a held lock times out");
                Check.True(
                    timeout!.Message.Contains(name, StringComparison.Ordinal),
                    "the timeout names the lock: " + timeout.Message
                );
                Check.Equal("", string.Join(" | ", log.Ddl), "the timed-out create's DDL");
                Check.Equal(0, await TableCountAsync(scope, scope.DatabaseName, cancellation).ConfigureAwait(false), "tables");
                await ScalarAsync(holder, "SELECT RELEASE_ALL_LOCKS()", cancellation).ConfigureAwait(false);
            }
            Check.True(await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false), "the create once released");
        }
    }

    // A46: the tables' lock of one database does not hold up the same model's creation in another.
    public static async Task Mysql_schema_creation_two_databases_do_not_wait(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await using var other = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await using var shortTimeout = ShortTimeoutSource(server, other.DatabaseName);
        await using var context = new SchemaCreationContext(
            new DbContextOptionsBuilder<SchemaCreationContext>().UseMySql(shortTimeout).Options
        );
        string held = TablesLockName(context, scope.DatabaseName);
        Check.True(held != TablesLockName(context, other.DatabaseName), "the two databases' lock names differ");

        DatabaseConnection holder = await scope.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (holder.ConfigureAwait(false))
        {
            Check.Equal(
                1L,
                await ScalarAsync(holder, $"SELECT GET_LOCK('{held}', 0)", cancellation).ConfigureAwait(false),
                "held"
            );
            Check.True(
                await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false),
                "the other database's create"
            );
            Check.Equal(2, await TableCountAsync(other, other.DatabaseName, cancellation).ConfigureAwait(false), "tables");
            await ScalarAsync(holder, "SELECT RELEASE_ALL_LOCKS()", cancellation).ConfigureAwait(false);
        }
    }

    // A26, A27.
    public static async Task Mysql_schema_creation_managed_database_and_schemas(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        // Both names extend the scope's drt_ name, which the suite's user may create and drop.
        string managed = scope.DatabaseName + "_m";
        string named = scope.DatabaseName + "_s";
        MySqlSourceOptions options = MySqlServers.Options(server);
        options.Database = managed;
        await using var source = new MySqlSource(options);
        try
        {
            var log = new DdlLog();
            await using (
                var context = new SchemaCreationContext(
                    new DbContextOptionsBuilder<SchemaCreationContext>()
                        .UseMySql(source, m => m.ManageDatabase())
                        .UseLogger(log)
                        .Options
                )
            )
            {
                Check.True(await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false), "the managed create");
                Check.True(await DatabaseExistsAsync(scope, managed, cancellation).ConfigureAwait(false), "created");
                Check.Equal(2, await TableCountAsync(scope, managed, cancellation).ConfigureAwait(false), "its tables");
                log.Clear();
                Check.True(!await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false), "the second create");
                Check.Equal("", string.Join(" | ", log.Ddl), "the second create's DDL");
            }

            await using (
                var plain = new SchemaCreationContext(
                    new DbContextOptionsBuilder<SchemaCreationContext>().UseMySql(source).Options
                )
            )
            {
                Check.True(await plain.Database.EnsureDeletedAsync(cancellation).ConfigureAwait(false), "the plain delete");
                Check.True(
                    await DatabaseExistsAsync(scope, managed, cancellation).ConfigureAwait(false),
                    "kept by a plain delete"
                );
                Check.Equal(0, await TableCountAsync(scope, managed, cancellation).ConfigureAwait(false), "its tables dropped");
            }

            await using (
                var context = new SchemaCreationContext(
                    new DbContextOptionsBuilder<SchemaCreationContext>().UseMySql(source, m => m.ManageDatabase()).Options
                )
            )
            {
                Check.True(await context.Database.EnsureDeletedAsync(cancellation).ConfigureAwait(false), "the managed delete");
                Check.True(!await DatabaseExistsAsync(scope, managed, cancellation).ConfigureAwait(false), "dropped");
                Check.True(!await context.Database.EnsureDeletedAsync(cancellation).ConfigureAwait(false), "a second delete");
            }

            await using (
                var plain = new SchemaCreationContext(
                    new DbContextOptionsBuilder<SchemaCreationContext>().UseMySql(source).Options
                )
            )
            {
                bool created = await FailsAsync(() => plain.Database.EnsureCreatedAsync(cancellation)).ConfigureAwait(false);
                Check.True(created, "a plain create on a missing database fails");
                Check.True(!await DatabaseExistsAsync(scope, managed, cancellation).ConfigureAwait(false), "not created");
                bool deleted = await FailsAsync(() => plain.Database.EnsureDeletedAsync(cancellation)).ConfigureAwait(false);
                Check.True(deleted, "a plain delete on a missing database fails");
            }

            // A table mapped with a schema goes into that database, created if missing and never dropped.
            await using (var context = new SchemaCreationContext(scope.Options<SchemaCreationContext>(), named))
            {
                Check.True(await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false), "the schema create");
                Check.True(await DatabaseExistsAsync(scope, named, cancellation).ConfigureAwait(false), "the schema's database");
                Check.Equal(1, await TableCountAsync(scope, named, cancellation).ConfigureAwait(false), "the schema's table");
                Check.Equal(
                    2,
                    await TableCountAsync(scope, scope.DatabaseName, cancellation).ConfigureAwait(false),
                    "the others"
                );
                Check.True(!await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false), "the second create");
                Check.True(await context.Database.EnsureDeletedAsync(cancellation).ConfigureAwait(false), "the schema delete");
                Check.True(await DatabaseExistsAsync(scope, named, cancellation).ConfigureAwait(false), "the schema stays");
                Check.Equal(0, await TableCountAsync(scope, named, cancellation).ConfigureAwait(false), "its table dropped");
            }

            // A connection with no database has nowhere for an unqualified table: both operations refuse alike.
            MySqlSourceOptions bare = MySqlServers.Options(server);
            bare.Database = null;
            await using var bareSource = new MySqlSource(bare);
            await using (
                var context = new SchemaCreationContext(
                    new DbContextOptionsBuilder<SchemaCreationContext>().UseMySql(bareSource).Options
                )
            )
            {
                InvalidOperationException create = await Check
                    .ThrowsAsync<InvalidOperationException>(
                        () => context.Database.EnsureCreatedAsync(cancellation),
                        "a create with no database"
                    )
                    .ConfigureAwait(false);
                Check.True(create.Message.Contains("needs a database", StringComparison.Ordinal), "the create names it");
                await Check
                    .ThrowsAsync<InvalidOperationException>(
                        () => context.Database.EnsureDeletedAsync(cancellation),
                        "a delete with no database"
                    )
                    .ConfigureAwait(false);
            }
        }
        finally
        {
            await scope.ExecuteAsync($"DROP DATABASE IF EXISTS `{managed}`", CancellationToken.None).ConfigureAwait(false);
            await scope.ExecuteAsync($"DROP DATABASE IF EXISTS `{named}`", CancellationToken.None).ConfigureAwait(false);
        }
    }

    // A25: a failure after the first table drops the tables the call created, or names them in a Warning when it cannot,
    // and a partial set is then refused with the text that drops it.
    public static async Task Mysql_schema_creation_failed_create_cleans_up(DatabaseServer server, CancellationToken cancellation)
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope.ExecuteAsync("CREATE TABLE Bystander (Id int PRIMARY KEY)", cancellation).ConfigureAwait(false);
        const string drop = "DROP TABLE IF EXISTS `CleanupAuthor`";

        var log = new DdlLog();
        await using (var context = new CleanupContext(scope.Options<CleanupContext>(o => o.UseLogger(log))))
        {
            DatabaseServerException error = await FailedCreateAsync(context, cancellation).ConfigureAwait(false);
            Check.Equal(1064, error.ErrorNumber, "the bad default's error: " + error.Message);
            Check.Equal(drop, log.Ddl.Last(), "the cleanup: " + string.Join(" | ", log.Ddl));
            Check.Equal("", string.Join(" | ", log.Warnings), "the cleanup's warnings");
            Check.Equal(
                "bystander",
                await LowerTablesAsync(scope, cancellation).ConfigureAwait(false),
                "the tables after a cleanup"
            );
        }

        // A user that may create tables and not drop them: the cleanup is denied and the create's own failure is thrown.
        MySqlSourceOptions options = MySqlServers.Options(server, "create_only");
        options.Database = scope.DatabaseName;
        await using var createOnly = new MySqlSource(options);
        log.Clear();
        await using (
            var context = new CleanupContext(
                new DbContextOptionsBuilder<CleanupContext>().UseMySql(createOnly).UseLogger(log).Options
            )
        )
        {
            DatabaseServerException error = await FailedCreateAsync(context, cancellation).ConfigureAwait(false);
            Check.Equal(1064, error.ErrorNumber, "the denied cleanup leaves the create's error: " + error.Message);
            string warning = string.Join(" | ", log.Warnings);
            Check.True(
                warning.Contains("left: `CleanupAuthor`.", StringComparison.Ordinal),
                "the warning names the table: " + warning
            );
            Check.Equal(
                "bystander cleanupauthor",
                await LowerTablesAsync(scope, cancellation).ConfigureAwait(false),
                "the tables after a denied cleanup"
            );

            log.Clear();
            await RefusedAsync(context, drop, log, cancellation).ConfigureAwait(false);
        }

        // The refusal's text drops what the interrupted create left.
        await scope.ExecuteAsync(drop, cancellation).ConfigureAwait(false);
        Check.Equal("bystander", await LowerTablesAsync(scope, cancellation).ConfigureAwait(false), "the tables after the drop");

        // A partial set made by hand is refused the same way.
        await scope.ExecuteAsync("CREATE TABLE CleanupZone (Id int PRIMARY KEY)", cancellation).ConfigureAwait(false);
        log.Clear();
        await using (var context = new CleanupContext(scope.Options<CleanupContext>(o => o.UseLogger(log))))
            await RefusedAsync(context, "DROP TABLE IF EXISTS `CleanupZone`", log, cancellation).ConfigureAwait(false);
    }

    // A42: where the server matches table names without case, a model with capitals in its table names is found again.
    public static async Task Mysql_schema_creation_case_insensitive_server(DatabaseServer server, CancellationToken cancellation)
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        IReadOnlyList<object?[]> setting = await scope
            .ReadAsync("SELECT @@lower_case_table_names", cancellation)
            .ConfigureAwait(false);
        long lowerCaseTableNames = Convert.ToInt64(setting[0][0], CultureInfo.InvariantCulture);
        if (lowerCaseTableNames == 0)
            return;
        var log = new DdlLog();
        await using var context = new SchemaCreationContext(scope.Options<SchemaCreationContext>(o => o.UseLogger(log)));
        Check.True(await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false), "the first create");
        Check.Equal(
            lowerCaseTableNames == 1 ? "schemaauthor schemabook" : "SchemaAuthor SchemaBook",
            await TablesAsync(scope, cancellation).ConfigureAwait(false),
            "the names as the server stores them"
        );
        log.Clear();
        Check.True(!await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false), "the second create");
        Check.Equal("", string.Join(" | ", log.Ddl), "the second create's DDL");
        Check.True(await context.Database.EnsureDeletedAsync(cancellation).ConfigureAwait(false), "the delete");
        Check.Equal("", await TablesAsync(scope, cancellation).ConfigureAwait(false), "the tables after the delete");
    }

    private static async Task<DatabaseServerException> FailedCreateAsync(CleanupContext context, CancellationToken cancellation)
    {
        try
        {
            await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
        }
        catch (DatabaseServerException error)
        {
            return error;
        }
        throw new InvalidOperationException("EnsureCreatedAsync created a table whose default does not parse.");
    }

    private static async Task RefusedAsync(CleanupContext context, string drop, DdlLog log, CancellationToken cancellation)
    {
        InvalidOperationException? refusal = null;
        try
        {
            await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false);
        }
        catch (InvalidOperationException error)
        {
            refusal = error;
        }
        Check.True(refusal is not null, "a partial set is refused");
        Check.True(
            refusal!.Message.EndsWith(
                "If an interrupted EnsureCreatedAsync left them, drop them with: " + drop,
                StringComparison.Ordinal
            ),
            "the refusal gives the drop: " + refusal.Message
        );
        Check.Equal("", string.Join(" | ", log.Ddl), "the refused create's DDL");
    }

    // As TablesAsync, in lower case: a server at lower_case_table_names 1 stores the names so.
    private static async Task<string> LowerTablesAsync(ServerScope scope, CancellationToken cancellation) =>
        (await TablesAsync(scope, cancellation).ConfigureAwait(false)).ToLowerInvariant();

    // The tables of the scope's database, in name order.
    private static async Task<string> TablesAsync(ServerScope scope, CancellationToken cancellation) =>
        string.Join(
            " ",
            (
                await scope
                    .ReadAsync(
                        "SELECT TABLE_NAME FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE() ORDER BY TABLE_NAME",
                        cancellation
                    )
                    .ConfigureAwait(false)
            ).Select(row => row[0])
        );

    private static MySqlSource ShortTimeoutSource(DatabaseServer server, string database)
    {
        MySqlSourceOptions options = MySqlServers.Options(server);
        options.Database = database;
        // The lock then waits one second.
        options.DefaultCommandTimeout = TimeSpan.FromSeconds(2);
        return new MySqlSource(options);
    }

    private static string TablesLockName(SchemaCreationContext context, string database)
    {
        IReadOnlyList<SqlTable> tables = SchemaOperations.Tables(context.GetModel());
        var schema = (SessionLockedSchema)context.Options.Provider!.Schema;
        return schema.LockName(SchemaManager.LockKeys(tables)[^1], database);
    }

    private static async Task<bool> FailsAsync(Func<Task<bool>> operation)
    {
        try
        {
            await operation().ConfigureAwait(false);
            return false;
        }
        catch (DatabaseException)
        {
            return true;
        }
    }

    private static async Task<bool> DatabaseExistsAsync(ServerScope scope, string database, CancellationToken cancellation) =>
        (
            await scope
                .ReadAsync($"SELECT 1 FROM information_schema.SCHEMATA WHERE SCHEMA_NAME = '{database}'", cancellation)
                .ConfigureAwait(false)
        ).Count == 1;

    private static async Task<int> TableCountAsync(ServerScope scope, string database, CancellationToken cancellation) =>
        (
            await scope
                .ReadAsync($"SELECT TABLE_NAME FROM information_schema.TABLES WHERE TABLE_SCHEMA = '{database}'", cancellation)
                .ConfigureAwait(false)
        ).Count;

    private static async Task<long?> ScalarAsync(DatabaseConnection connection, string sql, CancellationToken cancellation)
    {
        RowReader reader = await connection.CreateCommand(sql).ExecuteReaderAsync(cancellation).ConfigureAwait(false);
        long? value = null;
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellation).ConfigureAwait(false))
                value ??= reader.IsNull(0) ? null : reader.GetInt64(0);
        }
        return value;
    }

    // The texts of the statements a context sends.
    private sealed class DdlLog : ISimpleLogger
    {
        private const string Executed = "Executed (";
        private readonly List<string> statements = [];
        private readonly List<string> warnings = [];

        public IReadOnlyList<string> Statements
        {
            get
            {
                lock (statements)
                    return [.. statements];
            }
        }

        public IEnumerable<string> Ddl =>
            Statements.Where(s =>
                s.StartsWith("CREATE", StringComparison.Ordinal)
                || s.StartsWith("ALTER", StringComparison.Ordinal)
                || s.StartsWith("DROP", StringComparison.Ordinal)
            );

        public IReadOnlyList<string> Warnings
        {
            get
            {
                lock (statements)
                    return [.. warnings];
            }
        }

        public string CategoryName => "mysql-schema-creation";

        public void Clear()
        {
            lock (statements)
            {
                statements.Clear();
                warnings.Clear();
            }
        }

        public bool IsEnabled(LogLevel level) => true;

        public void Log(LogLevel level, string message, Exception? exception = null)
        {
            if (level == LogLevel.Warning)
            {
                lock (statements)
                    warnings.Add(message);
                return;
            }
            if (level != LogLevel.Information || !message.StartsWith(Executed, StringComparison.Ordinal))
                return;
            int end = message.IndexOf("): ", StringComparison.Ordinal);
            lock (statements)
                statements.Add(end < 0 ? message : message[(end + 3)..]);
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
    }
}

public sealed class SchemaAuthor
{
    public int Id { get; set; }

    public string Name { get; set; } = "";
}

public sealed class SchemaBook
{
    public int Id { get; set; }

    public int AuthorId { get; set; }

    public string Title { get; set; } = "";
}

public sealed class SchemaNote
{
    public int Id { get; set; }

    public string? Text { get; set; }
}

public sealed class CleanupAuthor
{
    public int Id { get; set; }
}

public sealed class CleanupBroken
{
    public int Id { get; set; }

    public int Value { get; set; }
}

public sealed class CleanupZone
{
    public int Id { get; set; }
}

// Tables are created in the order of the types' full names: CleanupAuthor, then CleanupBroken, whose default does not
// parse, so CleanupZone is never reached.
public sealed class CleanupContext(DbContextOptions<CleanupContext> options) : DbContext(options)
{
    public DbSet<CleanupAuthor> CleanupAuthor => Set<CleanupAuthor>();

    public DbSet<CleanupBroken> CleanupBroken => Set<CleanupBroken>();

    public DbSet<CleanupZone> CleanupZone => Set<CleanupZone>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<CleanupBroken>().Property(x => x.Value).HasDefaultValueSql("1 +");
}

// With a schema, the model also maps SchemaNote into it; the schema is part of the model's cache key.
public sealed class SchemaCreationContext(DbContextOptions<SchemaCreationContext> options, string? schema = null)
    : DbContext(options)
{
    public DbSet<SchemaAuthor> SchemaAuthor => Set<SchemaAuthor>();

    public DbSet<SchemaBook> SchemaBook => Set<SchemaBook>();

    internal override object? ModelVariant => schema;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SchemaAuthor>().HasIndex(a => a.Name).IsUnique();
        modelBuilder.Entity<SchemaBook>(b =>
        {
            b.Property(x => x.Title).HasMaxLength(100);
            b.HasIndex(x => x.Title);
            b.HasOne<SchemaAuthor>().WithMany().HasForeignKey(x => x.AuthorId).OnDelete(Metadata.DeleteBehavior.Cascade);
        });
        if (schema is not null)
            modelBuilder.Entity<SchemaNote>().ToTable("SchemaNote", schema);
    }
}
#endif

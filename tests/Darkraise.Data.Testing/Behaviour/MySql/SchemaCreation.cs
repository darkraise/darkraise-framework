#if DATA_DRIVER_MYSQL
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
        }
        finally
        {
            await scope.ExecuteAsync($"DROP DATABASE IF EXISTS `{managed}`", CancellationToken.None).ConfigureAwait(false);
            await scope.ExecuteAsync($"DROP DATABASE IF EXISTS `{named}`", CancellationToken.None).ConfigureAwait(false);
        }
    }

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
        DatabaseSchema schema = context.Options.Provider!.Schema;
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

        public string CategoryName => "mysql-schema-creation";

        public void Clear()
        {
            lock (statements)
                statements.Clear();
        }

        public bool IsEnabled(LogLevel level) => true;

        public void Log(LogLevel level, string message, Exception? exception = null)
        {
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

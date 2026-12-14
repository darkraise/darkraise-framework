#if DATA_DRIVER_POSTGRES
using System.Globalization;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;
using Darkraise.Data.Testing.Model;
using Darkraise.Logging;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

/// <summary>An entity whose table name is over PostgreSQL's 63-byte identifier limit.</summary>
public sealed class LongShelf
{
    public int Id { get; set; }

    public string Name { get; set; } = "";
}

public sealed class LongNameContext(DbContextOptions<LongNameContext> options) : DbContext(options)
{
    // 6 + 30 two-byte characters: 36 characters, 66 bytes.
    public const string Table = "Regal_ääääääääääääääääääääääääääääää";

    public DbSet<LongShelf> LongShelf => Set<LongShelf>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<LongShelf>().ToTable(Table);
    }
}

// EnsureCreatedAsync and EnsureDeletedAsync over SchemaContext: its tables are unqualified, so in tables mode they live
// in the SchemaScope's schema (the first of its search_path); in database mode in a database darkraise_ensure_<guid>,
// which each row drops in a finally from the servers' own database.
public static class SchemaCreation
{
    private static readonly string[] ModelTables = ["\"Shelf\"", "\"Loan\"", "\"Note\""];

    public static async Task Dependent_view_blocks_delete(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using SchemaContext context = Context(scope.Source);
        Check.True(await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false), "the create");
        await scope
            .ExecuteAsync(
                $"CREATE VIEW {scope.Schema}.shelf_names AS SELECT \"Name\" FROM {scope.Schema}.\"Shelf\"",
                cancellation
            )
            .ConfigureAwait(false);

        DatabaseException failure = await Check
            .ThrowsAsync<DatabaseException>(
                () => context.Database.EnsureDeletedAsync(cancellation),
                "a delete under a view that depends on Shelf"
            )
            .ConfigureAwait(false);
        Check.Equal("2BP01", ServerError(failure).SqlState, "the server refuses to drop a table a view depends on");
        Check.Equal(3L, await ModelTablesAsync(scope.Source, cancellation).ConfigureAwait(false), "every model table is present");
    }

    public static async Task Database_mode(DatabaseServer server, CancellationToken cancellation)
    {
        string database = DatabaseName();
        await using PostgresSource source = ManagedSource(server, database);
        try
        {
            await using (
                var unmanaged = new SchemaContext(new DbContextOptionsBuilder<SchemaContext>().UsePostgres(source).Options)
            )
            {
                DatabaseException missing = await Check
                    .ThrowsAsync<DatabaseException>(
                        () => unmanaged.Database.EnsureCreatedAsync(cancellation),
                        "a create without ManageDatabase on a missing database"
                    )
                    .ConfigureAwait(false);
                Check.Equal("3D000", ServerError(missing).SqlState, "the missing database is the server's error");
            }
            Check.True(
                !await DatabaseExistsAsync(server, database, cancellation).ConfigureAwait(false),
                "without ManageDatabase no database is created"
            );

            await using SchemaContext context = ManagedContext(source);
            Check.True(await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false), "the create");
            Check.True(
                await DatabaseExistsAsync(server, database, cancellation).ConfigureAwait(false),
                "the database is created"
            );
            Check.Equal(3L, await ModelTablesAsync(source, cancellation).ConfigureAwait(false), "its model tables are created");
            context.Shelves.Add(new Shelf { Name = "pine" });
            await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
            Check.True(!await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false), "the second create");

            Check.True(await context.Database.EnsureDeletedAsync(cancellation).ConfigureAwait(false), "the delete");
            Check.True(
                !await DatabaseExistsAsync(server, database, cancellation).ConfigureAwait(false),
                "the database is dropped"
            );
            Check.True(!await context.Database.EnsureDeletedAsync(cancellation).ConfigureAwait(false), "the second delete");
        }
        finally
        {
            await DropDatabaseAsync(server, database).ConfigureAwait(false);
        }
    }

    public static async Task Database_drop_refused_while_connected(DatabaseServer server, CancellationToken cancellation)
    {
        string database = DatabaseName();
        await using PostgresSource source = ManagedSource(server, database);
        try
        {
            await using SchemaContext context = ManagedContext(source);
            Check.True(await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false), "the create");

            await using (var other = new PostgresSource(DatabaseOptions(server, database)))
            {
                DatabaseConnection session = await other.OpenConnectionAsync(cancellation).ConfigureAwait(false);
                await using (session.ConfigureAwait(false))
                {
                    DatabaseException failure = await Check
                        .ThrowsAsync<DatabaseException>(
                            () => context.Database.EnsureDeletedAsync(cancellation),
                            "a delete while another session is connected"
                        )
                        .ConfigureAwait(false);
                    Check.Equal("55006", ServerError(failure).SqlState, "the server refuses to drop a database in use");
                }
            }
            Check.True(
                await DatabaseExistsAsync(server, database, cancellation).ConfigureAwait(false),
                "the refused drop leaves the database"
            );
        }
        finally
        {
            await DropDatabaseAsync(server, database).ConfigureAwait(false);
        }
    }

    public static async Task Long_names(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        var log = new QsLog();
        await using var context = new LongNameContext(
            new DbContextOptionsBuilder<LongNameContext>().UsePostgres(scope.Source).UseLogger(log).Options
        );

        InvalidOperationException refusal = await Check
            .ThrowsAsync<InvalidOperationException>(
                () => context.Database.EnsureCreatedAsync(cancellation),
                "a create with a 66-byte table name"
            )
            .ConfigureAwait(false);
        Check.Equal(
            "EnsureCreatedAsync cannot create the model's tables:\n"
                + $"the table name {LongNameContext.Table} is 66 bytes, over PostgreSQL's 63 bytes.",
            refusal.Message,
            "the refusal names the table"
        );
        Check.Equal(0, Commands(log).Length, "the refusal runs no statement");
        Check.Equal(
            0L,
            await CountAsync(scope.Source, $"SELECT count(*) FROM pg_tables WHERE schemaname = '{scope.Schema}'", cancellation)
                .ConfigureAwait(false),
            "the refusal created nothing"
        );
    }

    private static SchemaContext Context(PostgresSource source, ISimpleLogger? logger = null)
    {
        DbContextOptionsBuilder<SchemaContext> builder = new DbContextOptionsBuilder<SchemaContext>().UsePostgres(source);
        if (logger is not null)
            builder.UseLogger(logger);
        return new SchemaContext(builder.Options);
    }

    private static SchemaContext ManagedContext(PostgresSource source) =>
        new(new DbContextOptionsBuilder<SchemaContext>().UsePostgres(source, postgres => postgres.ManageDatabase()).Options);

    internal static string DatabaseName() => "darkraise_ensure_" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);

    private static PostgresSourceOptions DatabaseOptions(DatabaseServer server, string database)
    {
        PostgresSourceOptions options = PostgresServers.Options(server);
        options.Database = database;
        return options;
    }

    internal static PostgresSource ManagedSource(DatabaseServer server, string database) =>
        new(DatabaseOptions(server, database));

    private static string[] Commands(QsLog log) =>
        [.. log.Lines(LogLevel.Information).Where(line => line.StartsWith("Executed", StringComparison.Ordinal))];

    private static Task<long> ModelTablesAsync(PostgresSource source, CancellationToken cancellation) =>
        CountAsync(
            source,
            "SELECT count(*) FROM unnest(ARRAY['"
                + string.Join("', '", ModelTables)
                + "']) AS n WHERE to_regclass(n) IS NOT NULL",
            cancellation
        );

    internal static async Task<bool> DatabaseExistsAsync(DatabaseServer server, string database, CancellationToken cancellation)
    {
        await using var source = new PostgresSource(PostgresServers.Options(server));
        return await CountAsync(source, $"SELECT count(*) FROM pg_database WHERE datname = '{database}'", cancellation)
                .ConfigureAwait(false) == 1;
    }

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

    // From the servers' own database, so no connection of the row's source keeps the database in use.
    internal static async Task DropDatabaseAsync(DatabaseServer server, string database)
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

    private static DatabaseServerException ServerError(Exception error)
    {
        for (Exception? current = error; current is not null; current = current.InnerException)
        {
            if (current is DatabaseServerException server)
                return server;
        }
        throw new BehaviourFailedException($"{error.GetType().Name} carries no server error: {error.Message}");
    }
}
#endif

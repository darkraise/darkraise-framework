#if DATA_DRIVER_SQLSERVER
using System.Globalization;
using System.Security.Cryptography;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;
using Darkraise.Data.Metadata;
using Darkraise.Data.Providers.SqlServer;
using Darkraise.Data.Testing.Behaviour.Orm;
using Darkraise.Logging;

namespace Darkraise.Data.Testing.Behaviour.SqlServer;

// Schema creation on SQL Server (A9): one transaction under an application lock, and the managed database created with
// READ_COMMITTED_SNAPSHOT on under a lock in master.
public static class SchemaCreation
{
    private const string Columns =
        "SELECT COLUMN_NAME, DATA_TYPE, CAST(CHARACTER_MAXIMUM_LENGTH AS int), CAST(NUMERIC_PRECISION AS int), "
        + "CAST(NUMERIC_SCALE AS int), CAST(DATETIME_PRECISION AS int), IS_NULLABLE FROM INFORMATION_SCHEMA.COLUMNS "
        + "WHERE TABLE_SCHEMA = SCHEMA_NAME() AND TABLE_NAME = N'Typed' ORDER BY COLUMN_NAME COLLATE Latin1_General_100_BIN2";

    // The store types of D10, as the server reports them, and the constraints beside them.
    public static async Task Sqlserver_schema_creation_store_types(DatabaseServer server, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await using (var context = new TypedContext(scope.Options<TypedContext>()))
            Check.True(await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false), "the create");

        IReadOnlyList<object?[]> columns = await scope.ReadAsync(Columns, cancellation).ConfigureAwait(false);
        Check.Equal(
            string.Join(
                "\n",
                "Binary varbinary(-1) null",
                "Counter bigint(19,0)",
                "Day date",
                "Flag bit",
                "Half real(24)",
                "Id int(10,0)",
                "Keyed nvarchar(450) null",
                "KeyedBinary varbinary(900)",
                "Large bigint(19,0)",
                "Level int(10,0)",
                "Limited nvarchar(40)",
                "LimitedBinary varbinary(16)",
                "Moment datetime2(7)",
                "Money decimal(38,18)",
                "Offset datetimeoffset(7)",
                "Priced decimal(18,2)",
                "Ratio float(53)",
                "Reference uniqueidentifier",
                "Small smallint(5,0)",
                "Span time(7) null",
                "Text nvarchar(-1)",
                "Time time(7)"
            ),
            string.Join("\n", columns.Select(Describe)),
            "the columns the create wrote"
        );

        IReadOnlyList<object?[]> indexes = await scope
            .ReadAsync(
                "SELECT i.name, i.is_unique, i.filter_definition FROM sys.indexes i "
                    + "WHERE i.object_id = OBJECT_ID(N'Typed') AND i.is_primary_key = 0 ORDER BY i.name",
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal(
            "IX_Typed_Keyed True ([Keyed] IS NOT NULL); IX_Typed_KeyedBinary False ",
            string.Join(
                "; ",
                indexes.Select(row => $"{row[0]} {Convert.ToBoolean(row[1], CultureInfo.InvariantCulture)} {row[2]}")
            ),
            "the indexes: a unique one over a nullable column leaves NULL out"
        );

        // Any number of rows may hold NULL under the unique index, as on the other providers.
        await using (var context = new TypedContext(scope.Options<TypedContext>()))
        {
            context.Typed.AddRange(Typed.Sample(null), Typed.Sample(null), Typed.Sample("one"));
            await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
            context.Typed.Add(Typed.Sample("one"));
            DbUpdateException duplicate = await Check
                .ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(cancellation), "a second row with the value one")
                .ConfigureAwait(false);
            Check.Equal(2601, (duplicate.InnerException as DatabaseServerException)?.ErrorNumber, "the unique index's error");
        }
    }

    // A failed create leaves nothing, whatever it had created before, its schema included.
    public static async Task Sqlserver_schema_creation_failures(DatabaseServer server, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        string named = scope.Home + "_s";

        await using (var twoPaths = new TwoPathContext(scope.Options<TwoPathContext>(), named))
        {
            DatabaseServerException refused = await Check
                .ThrowsAsync<DatabaseServerException>(
                    () => twoPaths.Database.EnsureCreatedAsync(cancellation),
                    "a create of a model with two cascade paths to one table"
                )
                .ConfigureAwait(false);
            Check.Equal(1785, refused.ErrorNumber, "the server's error");
            Check.True(
                refused.Message.Contains("multiple cascade paths", StringComparison.Ordinal),
                $"the failure says why: {refused.Message}"
            );
        }
        await NothingLeftAsync("a create refused at its last statements").ConfigureAwait(false);

        await using (var broken = new BrokenContext(scope.Options<BrokenContext>()))
        {
            await Check
                .ThrowsAsync<DatabaseServerException>(
                    () => broken.Database.EnsureCreatedAsync(cancellation),
                    "a create whose second table's default does not parse"
                )
                .ConfigureAwait(false);
        }
        await NothingLeftAsync("a create refused at its second table").ConfigureAwait(false);

        // Another session holds the tables' lock past the command timeout: the call fails, with no DDL.
        SqlServerSourceOptions options = SqlServerServers.Options(server, "admin");
        options.InitialCatalog = scope.DatabaseName;
        options.CommandTimeout = TimeSpan.FromSeconds(1);
        await using var impatient = new SqlServerSource(options);
        var log = new QsLog();
        await using (
            var context = new PairContext(
                new DbContextOptionsBuilder<PairContext>().UseSqlServer(impatient).UseLogger(log).Options,
                scope.Home
            )
        )
        {
            DatabaseConnection holder = await scope.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
            await using (holder.ConfigureAwait(false))
            {
                DatabaseTransaction transaction = await holder
                    .BeginTransactionAsync(System.Data.IsolationLevel.Unspecified, cancellation)
                    .ConfigureAwait(false);
                await using (transaction.ConfigureAwait(false))
                {
                    foreach (long key in SchemaManager.LockKeys(SchemaOperations.Tables(context.GetModel())))
                    {
                        DatabaseCommand command = holder.CreateCommand(SqlServerSchema.Lock);
                        command.Parameters.Add(key);
                        await command.ExecuteAsync(cancellation).ConfigureAwait(false);
                    }
                    await Check
                        .ThrowsAsync<DatabaseTimeoutException>(
                            () => context.Database.EnsureCreatedAsync(cancellation),
                            "a create waiting on a held lock"
                        )
                        .ConfigureAwait(false);
                    Check.Equal("", string.Join(" | ", Ddl(log)), "the DDL of the create that timed out");
                    await transaction.RollbackAsync(cancellation).ConfigureAwait(false);
                }
            }
        }
        // Without the short command timeout, which a loaded server can pass on a create that waits for nothing.
        await using (var released = new PairContext(scope.Options<PairContext>(), scope.Home))
        {
            Check.True(
                await released.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false),
                "the create once released"
            );
            Check.True(await released.Database.EnsureDeletedAsync(cancellation).ConfigureAwait(false), "its delete");
        }

        async Task NothingLeftAsync(string what)
        {
            IReadOnlyList<object?[]> left = await scope
                .ReadAsync(
                    "SELECT t.name FROM sys.tables t UNION ALL " + $"SELECT s.name FROM sys.schemas s WHERE s.name = N'{named}'",
                    cancellation
                )
                .ConfigureAwait(false);
            Check.Equal("", string.Join(" ", left.Select(row => row[0])), $"{what} leaves");
        }
    }

    // Contexts that share a schema and race: each set of tables is created once, and so is the schema.
    public static async Task Sqlserver_schema_creation_races(DatabaseServer server, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        string named = scope.Home + "_s";
        for (int round = 0; round < 5; round++)
        {
            await using var first = new PairContext(scope.Options<PairContext>(), named);
            await using var second = new PairContext(scope.Options<PairContext>(), named);
            await using var other = new LoopContext(scope.Options<LoopContext>(), named);
            bool[] created = await Task.WhenAll(
                    first.Database.EnsureCreatedAsync(cancellation),
                    second.Database.EnsureCreatedAsync(cancellation),
                    other.Database.EnsureCreatedAsync(cancellation)
                )
                .ConfigureAwait(false);
            Check.True(created[0] != created[1], $"one of two creates of one model runs: {string.Join(", ", created)}");
            Check.True(created[2], "another model's create in the same schema runs");

            bool[] deleted = await Task.WhenAll(
                    first.Database.EnsureDeletedAsync(cancellation),
                    second.Database.EnsureDeletedAsync(cancellation),
                    other.Database.EnsureDeletedAsync(cancellation)
                )
                .ConfigureAwait(false);
            Check.True(deleted[0] != deleted[1], $"one of two deletes of one model runs: {string.Join(", ", deleted)}");
            Check.True(deleted[2], "the other model's delete runs");
            await scope.ExecuteAsync($"DROP SCHEMA [{named}]", cancellation).ConfigureAwait(false);
        }
    }

    // DROP TABLE refuses a table another references, and these two reference each other, and one itself.
    public static async Task Sqlserver_schema_creation_drops_referencing_tables(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await using var context = new LoopContext(scope.Options<LoopContext>());
        const string keys = "SELECT name, delete_referential_action_desc FROM sys.foreign_keys ORDER BY name";
        Check.True(await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false), "the create");
        IReadOnlyList<object?[]> created = await scope.ReadAsync(keys, cancellation).ConfigureAwait(false);
        Check.Equal(
            "FK_LoopLeft_LoopLeft_ParentId:NO_ACTION FK_LoopLeft_LoopRight_RightId:SET_NULL FK_LoopRight_LoopLeft_LeftId:NO_ACTION",
            string.Join(" ", created.Select(row => $"{row[0]}:{row[1]}")),
            "the foreign keys; Restrict is written as no action"
        );

        // One of the model's tables is gone already: the delete drops the rest, with the key that referenced it.
        await scope
            .ExecuteAsync(
                "ALTER TABLE [LoopLeft] DROP CONSTRAINT [FK_LoopLeft_LoopRight_RightId]; DROP TABLE [LoopRight]",
                cancellation
            )
            .ConfigureAwait(false);
        Check.True(await context.Database.EnsureDeletedAsync(cancellation).ConfigureAwait(false), "a delete of what is left");
        Check.True(await context.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false), "the second create");
        Check.True(await context.Database.EnsureDeletedAsync(cancellation).ConfigureAwait(false), "the delete of all");
        Check.Equal(
            0,
            (await scope.ReadAsync("SELECT name FROM sys.tables", cancellation).ConfigureAwait(false)).Count,
            "tables"
        );
        Check.True(!await context.Database.EnsureDeletedAsync(cancellation).ConfigureAwait(false), "a delete of nothing");
    }

    // Two contexts race: one creates the database, and neither meets it before its settings are done. A create takes the
    // server about three seconds, nearly all of them in the setting's ROLLBACK IMMEDIATE.
    public static Task Sqlserver_schema_creation_managed_database(DatabaseServer server, CancellationToken cancellation) =>
        InManagedDatabaseAsync(
            server,
            async managed =>
            {
                for (int round = 0; round < 3; round++)
                {
                    var log = new QsLog();
                    await using PairContext first = ManagedDatabase.Context(managed.Source, log);
                    await using PairContext second = ManagedDatabase.Context(managed.Elsewhere, log);
                    bool[] created = await Task.WhenAll(
                            first.Database.EnsureCreatedAsync(cancellation),
                            second.Database.EnsureCreatedAsync(cancellation)
                        )
                        .ConfigureAwait(false);
                    Check.True(created.Any(c => c), $"a create ran: {string.Join(", ", created)}");
                    Check.Equal(1, Ddl(log).Count(s => s.Contains("CREATE DATABASE", StringComparison.Ordinal)), "creates sent");
                    Check.Equal(2, Ddl(log).Count(s => s.Contains("CREATE TABLE", StringComparison.Ordinal)), "tables created");
                    Check.Equal(
                        1L,
                        await managed.SnapshotAsync(cancellation).ConfigureAwait(false),
                        "READ_COMMITTED_SNAPSHOT is on"
                    );
                    Check.True(
                        !await first.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false),
                        "a create of what exists"
                    );

                    managed.Elsewhere.Pool!.ClearIdle();
                    Check.True(await first.Database.EnsureDeletedAsync(cancellation).ConfigureAwait(false), "the delete");
                    Check.Equal(
                        null,
                        await managed.SnapshotAsync(cancellation).ConfigureAwait(false),
                        "the database after the delete"
                    );
                    Check.True(!await second.Database.EnsureDeletedAsync(cancellation).ConfigureAwait(false), "a second delete");
                }

                await using var plain = new PairContext(
                    new DbContextOptionsBuilder<PairContext>().UseSqlServer(managed.Source).Options
                );
                await Check
                    .ThrowsAsync<DatabaseConnectionException>(
                        () => plain.Database.EnsureCreatedAsync(cancellation),
                        "a create without ManageDatabase on a missing database"
                    )
                    .ConfigureAwait(false);
                Check.Equal(
                    null,
                    await managed.SnapshotAsync(cancellation).ConfigureAwait(false),
                    "the database the plain create did not create"
                );
            },
            cancellation
        );

    // The idle connections of another source count as use. The server waits 20 seconds for them to go before it refuses.
    public static Task Sqlserver_schema_creation_managed_database_in_use(DatabaseServer server, CancellationToken cancellation) =>
        InManagedDatabaseAsync(
            server,
            async managed =>
            {
                await using PairContext first = ManagedDatabase.Context(managed.Source, new QsLog());
                await using PairContext second = ManagedDatabase.Context(managed.Elsewhere, new QsLog());
                Check.True(await first.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false), "the create");
                Check.True(!await second.Database.EnsureCreatedAsync(cancellation).ConfigureAwait(false), "the second create");
                DatabaseServerException inUse = await Check
                    .ThrowsAsync<DatabaseServerException>(
                        () => first.Database.EnsureDeletedAsync(cancellation),
                        "a delete of a database another source is connected to"
                    )
                    .ConfigureAwait(false);
                Check.Equal(3702, inUse.ErrorNumber, "the server's error");
                Check.True(inUse.Message.Contains("currently in use", StringComparison.Ordinal), $"it says why: {inUse.Message}");
                Check.Equal(
                    1L,
                    await managed.SnapshotAsync(cancellation).ConfigureAwait(false),
                    "the database after the refusal"
                );
            },
            cancellation
        );

    private static async Task InManagedDatabaseAsync(
        DatabaseServer server,
        Func<ManagedDatabase, Task> row,
        CancellationToken cancellation
    )
    {
        string database = "drt_" + RandomNumberGenerator.GetHexString(16, lowercase: true);
        SqlServerSourceOptions options = SqlServerServers.Options(server, "admin");
        options.InitialCatalog = database;
        await using var source = new SqlServerSource(options);
        await using var elsewhere = new SqlServerSource(options);
        DatabaseConnection admin = await SqlServerServers.Admin(server, cancellation).ConfigureAwait(false);
        await using (admin.ConfigureAwait(false))
        {
            try
            {
                await row(new ManagedDatabase(database, source, elsewhere, admin)).ConfigureAwait(false);
            }
            finally
            {
                await admin
                    .CreateCommand(
                        $"IF DB_ID(N'{database}') IS NOT NULL BEGIN "
                            + $"ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{database}]; END"
                    )
                    .ExecuteAsync(CancellationToken.None)
                    .ConfigureAwait(false);
            }
        }
    }

    private sealed record ManagedDatabase(
        string Name,
        SqlServerSource Source,
        SqlServerSource Elsewhere,
        DatabaseConnection Admin
    )
    {
        public static PairContext Context(SqlServerSource source, QsLog log) =>
            new(new DbContextOptionsBuilder<PairContext>().UseSqlServer(source, s => s.ManageDatabase()).UseLogger(log).Options);

        // 1 or 0 as READ_COMMITTED_SNAPSHOT is on or off; null for no database.
        public async Task<long?> SnapshotAsync(CancellationToken cancellation)
        {
            RowReader reader = await Admin
                .CreateCommand($"SELECT CAST(is_read_committed_snapshot_on AS bigint) FROM sys.databases WHERE name = N'{Name}'")
                .ExecuteReaderAsync(cancellation)
                .ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
                return await reader.ReadAsync(cancellation).ConfigureAwait(false) ? reader.GetInt64(0) : null;
        }
    }

    private static string[] Ddl(QsLog log) =>
        [
            .. log.Lines(LogLevel.Information)
                .Where(line =>
                    line.Contains("CREATE ", StringComparison.Ordinal) || line.Contains("ALTER ", StringComparison.Ordinal)
                ),
        ];

    private static string Describe(object?[] column)
    {
        string size =
            column[2] is { } length ? $"({length})"
            : column[4] is { } scale ? $"({column[3]},{scale})"
            : column[3] is { } bits ? $"({bits})"
            : column[5] is { } fraction && (string)column[1]! != "date" ? $"({fraction})"
            : "";
        return $"{column[0]} {column[1]}{size}{((string)column[6]! == "YES" ? " null" : "")}";
    }
}

public enum TypedLevel
{
    Low = 1,
}

public sealed class Typed
{
    public int Id { get; set; }

    public bool Flag { get; set; }

    public short Small { get; set; }

    public long Large { get; set; }

    public float Half { get; set; }

    public double Ratio { get; set; }

    public decimal Money { get; set; }

    public decimal Priced { get; set; }

    public Guid Reference { get; set; }

    public DateOnly Day { get; set; }

    public TimeOnly Time { get; set; }

    public TimeSpan? Span { get; set; }

    public DateTime Moment { get; set; }

    public DateTimeOffset Offset { get; set; }

    public string Text { get; set; } = "";

    public string Limited { get; set; } = "";

    public string? Keyed { get; set; }

    public byte[]? Binary { get; set; }

    public byte[] LimitedBinary { get; set; } = [];

    public byte[] KeyedBinary { get; set; } = [];

    public TypedLevel Level { get; set; }

    public uint Counter { get; set; }

    internal static Typed Sample(string? keyed) =>
        new()
        {
            Keyed = keyed,
            Day = new DateOnly(2026, 12, 17),
            Moment = new DateTime(2026, 12, 17, 8, 0, 0, DateTimeKind.Utc),
            Offset = new DateTimeOffset(2026, 12, 17, 8, 0, 0, TimeSpan.FromHours(7)),
            Level = TypedLevel.Low,
        };
}

public sealed class TypedContext(DbContextOptions<TypedContext> options) : DbContext(options)
{
    public DbSet<Typed> Typed => Set<Typed>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<Typed>(e =>
        {
            e.Property(x => x.Priced).HasColumnType("decimal(18,2)");
            e.Property(x => x.Limited).HasMaxLength(40);
            e.Property(x => x.LimitedBinary).HasMaxLength(16);
            e.Property(x => x.Counter).IsRowVersion();
            e.HasIndex(x => x.Keyed).IsUnique();
            e.HasIndex(x => x.KeyedBinary);
        });
}

public sealed class PairAuthor
{
    public int Id { get; set; }

    public string Name { get; set; } = "";
}

public sealed class PairBook
{
    public int Id { get; set; }

    public int AuthorId { get; set; }
}

public sealed class PairContext(DbContextOptions<PairContext> options, string? schema = null) : DbContext(options)
{
    internal override object? ModelVariant => schema;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PairAuthor>().ToTable("PairAuthor", schema);
        modelBuilder.Entity<PairBook>(b =>
        {
            b.ToTable("PairBook", schema);
            b.HasOne<PairAuthor>().WithMany().HasForeignKey(x => x.AuthorId);
        });
    }
}

public sealed class LoopLeft
{
    public int Id { get; set; }

    public int? ParentId { get; set; }

    public int? RightId { get; set; }
}

public sealed class LoopRight
{
    public int Id { get; set; }

    public int LeftId { get; set; }
}

public sealed class LoopContext(DbContextOptions<LoopContext> options, string? schema = null) : DbContext(options)
{
    internal override object? ModelVariant => schema;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<LoopLeft>(e =>
        {
            e.ToTable("LoopLeft", schema);
            e.HasOne<LoopLeft>().WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<LoopRight>().WithMany().HasForeignKey(x => x.RightId).OnDelete(DeleteBehavior.SetNull);
        });
        modelBuilder.Entity<LoopRight>(e =>
        {
            e.ToTable("LoopRight", schema);
            e.HasOne<LoopLeft>().WithMany().HasForeignKey(x => x.LeftId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}

public sealed class PathRoot
{
    public int Id { get; set; }
}

public sealed class PathMiddle
{
    public int Id { get; set; }

    public int RootId { get; set; }
}

public sealed class PathLeaf
{
    public int Id { get; set; }

    public int RootId { get; set; }

    public int MiddleId { get; set; }
}

// A delete of a root reaches a leaf both directly and through its middle.
public sealed class TwoPathContext(DbContextOptions<TwoPathContext> options, string? schema = null) : DbContext(options)
{
    internal override object? ModelVariant => schema;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<PathRoot>().ToTable("PathRoot", schema);
        modelBuilder.Entity<PathMiddle>(e =>
        {
            e.ToTable("PathMiddle", schema);
            e.HasOne<PathRoot>().WithMany().HasForeignKey(x => x.RootId);
        });
        modelBuilder.Entity<PathLeaf>(e =>
        {
            e.ToTable("PathLeaf", schema);
            e.HasOne<PathRoot>().WithMany().HasForeignKey(x => x.RootId);
            e.HasOne<PathMiddle>().WithMany().HasForeignKey(x => x.MiddleId);
        });
    }
}

public sealed class BrokenFirst
{
    public int Id { get; set; }
}

public sealed class BrokenSecond
{
    public int Id { get; set; }

    public int Value { get; set; }
}

// Tables are created in the order of the types' names, so BrokenFirst exists when BrokenSecond fails.
public sealed class BrokenContext(DbContextOptions<BrokenContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<BrokenFirst>();
        modelBuilder.Entity<BrokenSecond>().Property(x => x.Value).HasDefaultValueSql("1 +");
    }
}
#endif

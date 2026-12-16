#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
using System.Data;
using System.Diagnostics;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Testing.Behaviour.Orm;

// Saves the server refuses or blocks: each failed save leaves the server and the tracker as they were.
public static class SavingFailures
{
    private static string CodedTable(ServerScope scope, bool unique) =>
        scope.Ddl(
            $"CREATE TABLE \"Coded\" (\"Id\" int PRIMARY KEY, \"Code\" text NOT NULL{(unique ? " UNIQUE" : "")})",
            $"CREATE TABLE `Coded` (`Id` int PRIMARY KEY, `Code` varchar(255) NOT NULL{(unique ? " UNIQUE" : "")})",
            $"CREATE TABLE [Coded] ([Id] int PRIMARY KEY, [Code] nvarchar(255) NOT NULL{(unique ? " UNIQUE" : "")})"
        );

    /// <summary>
    /// Checks a server error by what tells the violations apart: PostgreSQL's SQLSTATE, and the error number elsewhere,
    /// where one SQLSTATE (23000) covers every integrity violation.
    /// </summary>
    internal static void CheckError(
        ServerScope scope,
        DatabaseServerException error,
        string sqlState,
        int mySqlError,
        int sqlServerError,
        string what
    )
    {
        if (scope.By(postgres: true, mysql: false, sqlserver: false))
            Check.Equal(sqlState, error.SqlState, $"{what}: the SQLSTATE");
        else
            Check.Equal(scope.By(0, mySqlError, sqlServerError), error.ErrorNumber, $"{what}: the error number");
    }

    /// <summary>A query that locks the row whose Id is 1 until its transaction ends.</summary>
    internal static string LockRow(ServerScope scope, string table)
    {
        string locking = $"SELECT {Q(scope, "Id")} FROM {Q(scope, table)} WHERE {Q(scope, "Id")} = 1 FOR UPDATE";
        return scope.Ddl(locking, locking, $"SELECT [Id] FROM [{table}] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = 1");
    }

    internal static string Q(ServerScope scope, string identifier) =>
        scope.Ddl("\"" + identifier + "\"", "`" + identifier + "`", "[" + identifier + "]");

    internal static async Task<long> CountAsync(ServerScope scope, string table, CancellationToken cancellation)
    {
        IReadOnlyList<object?[]> rows = await scope
            .ReadAsync($"SELECT count(*) FROM {Q(scope, table)}", cancellation)
            .ConfigureAwait(false);
        return (long)rows[0][0]!;
    }

    // The ids of a table in order, joined with commas.
    internal static async Task<T> ScalarAsync<T>(
        ServerScope scope,
        string sql,
        Func<RowReader, T> read,
        CancellationToken cancellation
    )
    {
        DatabaseConnection connection = await scope.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            RowReader reader = await connection.CreateCommand(sql).ExecuteReaderAsync(cancellation).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), $"{sql} returns a row");
                return read(reader);
            }
        }
    }

    internal static async Task<string> IdsAsync(ServerScope scope, string table, CancellationToken cancellation)
    {
        IReadOnlyList<object?[]> rows = await scope
            .ReadAsync($"SELECT {Q(scope, "Id")} FROM {Q(scope, table)} ORDER BY {Q(scope, "Id")}", cancellation)
            .ConfigureAwait(false);
        return string.Join(",", rows.Select(row => Convert.ToString(row[0], System.Globalization.CultureInfo.InvariantCulture)));
    }

    public static async Task Zero_row_update_commits_nothing(DatabaseServer server, CancellationToken cancellation)
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope.ExecuteAsync(CodedTable(scope, unique: false), cancellation).ConfigureAwait(false);
        await using var context = new SavingContext(scope.Options<SavingContext>());

        var gone = new Coded { Id = 1, Code = "a" };
        context.Coded.Add(gone);
        await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync($"DELETE FROM {Q(scope, "Coded")} WHERE {Q(scope, "Id")} = 1", cancellation)
            .ConfigureAwait(false);
        gone.Code = "b";
        var added = new Coded { Id = 2, Code = "c" };
        context.Coded.Add(added);

        DbUpdateConcurrencyException failure = await Check
            .ThrowsAsync<DbUpdateConcurrencyException>(() => context.SaveChangesAsync(cancellation), "the zero-row update")
            .ConfigureAwait(false);
        Check.Equal(1, failure.Entries.Count, "the failure names one entry");
        Check.True(ReferenceEquals(gone, failure.Entries[0].Entity), "the failure names the update's entry");
        Check.Equal(EntityState.Modified, context.Entry(gone).State, "the update's entry stays Modified");
        Check.Equal(EntityState.Added, context.Entry(added).State, "the insert's entry stays Added");
        Check.Equal(
            0L,
            await CountAsync(scope, "Coded", cancellation).ConfigureAwait(false),
            "rows on the server after the failed save"
        );
    }

    public static async Task Unique_violation_commits_nothing(DatabaseServer server, CancellationToken cancellation)
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                scope.Ddl(
                    "CREATE TABLE \"Tag\" (\"Id\" uuid PRIMARY KEY, \"Name\" text NOT NULL UNIQUE)",
                    "CREATE TABLE `Tag` (`Id` char(36) PRIMARY KEY, `Name` varchar(255) NOT NULL UNIQUE)",
                    "CREATE TABLE [Tag] ([Id] uniqueidentifier PRIMARY KEY, [Name] nvarchar(255) NOT NULL UNIQUE)"
                ),
                cancellation
            )
            .ConfigureAwait(false);
        await scope
            .ExecuteAsync($"INSERT INTO {Q(scope, "Tag")} VALUES ('00000000-0000-0000-0000-000000000001', 'taken')", cancellation)
            .ConfigureAwait(false);
        await using var context = new SavingContext(scope.Options<SavingContext>());

        Tag[] tags = [new() { Name = "a" }, new() { Name = "taken" }, new() { Name = "c" }];
        context.Tag.AddRange(tags);
        Guid[] keys = [.. tags.Select(t => t.Id)];

        DbUpdateException failure = await Check
            .ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(cancellation), "the unique violation")
            .ConfigureAwait(false);
        Check.True(failure is not DbUpdateConcurrencyException, "a unique violation is not a concurrency failure");
        Check.Equal(1, failure.Entries.Count, "the failure names one entry");
        Check.True(ReferenceEquals(tags[1], failure.Entries[0].Entity), "the failure names the violating insert");
        var inner = failure.InnerException as DatabaseServerException;
        Check.True(inner is not null, "the inner exception is the server's");
        CheckError(scope, inner!, "23505", 1062, 2627, "the inner error");
        Check.True(tags.All(t => context.Entry(t).State == EntityState.Added), "every entry stays Added");
        Check.Equal(
            1L,
            await CountAsync(scope, "Tag", cancellation).ConfigureAwait(false),
            "rows on the server after the failed save (the taken row only)"
        );

        tags[1].Name = "b";
        Check.Equal(3, await context.SaveChangesAsync(cancellation).ConfigureAwait(false), "the corrected save");
        Check.True(keys.SequenceEqual(tags.Select(t => t.Id)), "the keys are unchanged by the failure and the retry");
        IReadOnlyList<object?[]> stored = await scope
            .ReadAsync(
                $"SELECT {Q(scope, "Id")}, {Q(scope, "Name")} FROM {Q(scope, "Tag")} WHERE {Q(scope, "Name")} <> 'taken' "
                    + $"ORDER BY {Q(scope, "Name")}",
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal("a,b,c", string.Join(",", stored.Select(row => (string)row[1]!)), "the server holds the three tags");
        Check.True(
            keys.Order().SequenceEqual(stored.Select(row => row[0] is Guid g ? g : Guid.Parse((string)row[0]!)).Order()),
            "the server holds the tags under their assigned keys"
        );
    }

    public static async Task Cancel_a_lock_blocked_update(DatabaseServer server, CancellationToken cancellation)
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                scope.Ddl(
                    "CREATE TABLE \"Note\" (\"Id\" serial PRIMARY KEY, \"Body\" text NOT NULL, \"Topic\" text NOT NULL, "
                        + "\"Created\" timestamptz NOT NULL DEFAULT now())",
                    "CREATE TABLE `Note` (`Id` int AUTO_INCREMENT PRIMARY KEY, `Body` longtext NOT NULL, "
                        + "`Topic` longtext NOT NULL, `Created` datetime(6) NOT NULL DEFAULT (UTC_TIMESTAMP(6)))",
                    "CREATE TABLE [Note] ([Id] int IDENTITY PRIMARY KEY, [Body] nvarchar(max) NOT NULL, "
                        + "[Topic] nvarchar(max) NOT NULL, [Created] datetime2(7) NOT NULL DEFAULT SYSUTCDATETIME())"
                ),
                cancellation
            )
            .ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                scope.WithKeys(
                    "Note",
                    $"INSERT INTO {Q(scope, "Note")} ({Q(scope, "Id")}, {Q(scope, "Body")}, {Q(scope, "Topic")}) VALUES (1, 'old', 't')"
                ),
                cancellation
            )
            .ConfigureAwait(false);
        await using var context = new SavingContext(scope.Options<SavingContext>());
        Note? note = await context.Note.FindAsync([1], cancellation).ConfigureAwait(false);
        Check.True(note is not null, "the row is found");
        note!.Body = "new";

        DatabaseConnection locker = await scope.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (locker.ConfigureAwait(false))
        {
            DatabaseTransaction locking = await locker
                .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellation)
                .ConfigureAwait(false);
            await using (locking.ConfigureAwait(false))
            {
                await locker.CreateCommand(LockRow(scope, "Note")).ExecuteAsync(cancellation).ConfigureAwait(false);

                using var cancel = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                cancel.CancelAfter(TimeSpan.FromMilliseconds(500));
                var clock = Stopwatch.StartNew();
                await Check
                    .ThrowsAsync<OperationCanceledException>(
                        () => context.SaveChangesAsync(cancel.Token),
                        "the save blocked by the row lock"
                    )
                    .ConfigureAwait(false);
                clock.Stop();
                Check.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"the cancelled save ends within 5 s ({clock.Elapsed})");
                Check.Equal(EntityState.Modified, context.Entry(note).State, "the entry stays Modified");

                await locking.RollbackAsync(cancellation).ConfigureAwait(false);
            }
        }
        IReadOnlyList<object?[]> body = await scope
            .ReadAsync($"SELECT {Q(scope, "Body")} FROM {Q(scope, "Note")} WHERE {Q(scope, "Id")} = 1", cancellation)
            .ConfigureAwait(false);
        Check.Equal("old", (string)body[0][0]!, "the server row after the cancelled save");
    }

    // A15: a save of several statements outside a user transaction runs in a transaction of its own; one failing on its
    // last statement commits none of them, and the row version it would have moved stays the original in the tracker.
    public static async Task Failed_last_statement_commits_nothing(DatabaseServer server, CancellationToken cancellation)
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                scope.Ddl(
                    "CREATE TABLE \"Versioned\" (\"Id\" int PRIMARY KEY, \"Label\" text NOT NULL UNIQUE)",
                    "CREATE TABLE `Versioned` (`Id` int PRIMARY KEY, `Label` varchar(255) NOT NULL UNIQUE, "
                        + "`Version` int unsigned NOT NULL DEFAULT 0)",
                    "CREATE TABLE [Versioned] ([Id] int PRIMARY KEY, [Label] nvarchar(255) NOT NULL UNIQUE, "
                        + "[Version] bigint NOT NULL DEFAULT 0)"
                ),
                cancellation
            )
            .ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"INSERT INTO {Q(scope, "Versioned")} ({Q(scope, "Id")}, {Q(scope, "Label")}) VALUES (1, 'a'), (9, 'taken')",
                cancellation
            )
            .ConfigureAwait(false);
        await using var context = new VersionedContext(scope.Options<VersionedContext>());
        Versioned first =
            await context.Versioned.FindAsync([1], cancellation).ConfigureAwait(false)
            ?? throw new BehaviourFailedException("row 1 is not found");
        uint original = first.Version;
        first.Label = "b";
        var fine = new Versioned { Id = 2, Label = "c" };
        var clash = new Versioned { Id = 3, Label = "taken" };
        context.Versioned.AddRange(fine, clash);

        // Updates go before inserts, each kind in tracking order: the clash is the save's last statement.
        DbUpdateException failure = await Check
            .ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(cancellation), "a save failing on its last statement")
            .ConfigureAwait(false);
        Check.True(
            failure.Entries.Count == 1 && ReferenceEquals(clash, failure.Entries[0].Entity),
            "the failure names the last insert"
        );
        Check.Equal("1,9", await IdsAsync(scope, "Versioned", cancellation).ConfigureAwait(false), "rows after the failed save");
        IReadOnlyList<object?[]> label = await scope
            .ReadAsync($"SELECT {Q(scope, "Label")} FROM {Q(scope, "Versioned")} WHERE {Q(scope, "Id")} = 1", cancellation)
            .ConfigureAwait(false);
        Check.Equal("a", (string)label[0][0]!, "the update of the failed save is not committed");
        Check.Equal(original, first.Version, "the row version in the tracker after the failed save");
        Check.Equal(EntityState.Modified, context.Entry(first).State, "the update's entry stays Modified");

        context.Entry(clash).State = EntityState.Detached;
        Check.Equal(2, await context.SaveChangesAsync(cancellation).ConfigureAwait(false), "the save without the clash");
        Check.True(first.Version != original, "the committed update moves the row version");
    }

    public sealed class Versioned
    {
        public int Id { get; set; }

        public string Label { get; set; } = "";

        public uint Version { get; set; }
    }

    public sealed class VersionedContext(DbContextOptions<VersionedContext> options) : DbContext(options)
    {
        public DbSet<Versioned> Versioned => Set<Versioned>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            ArgumentNullException.ThrowIfNull(modelBuilder);
            modelBuilder.Entity<Versioned>(versioned =>
            {
                versioned.Property(v => v.Id).ValueGeneratedNever();
                versioned.Property(v => v.Version).IsRowVersion();
            });
        }
    }
}
#endif

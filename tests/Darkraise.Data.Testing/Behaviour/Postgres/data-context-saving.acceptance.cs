#if DATA_DRIVER_POSTGRES
using System.Data;
using System.Diagnostics;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;
using Darkraise.Logging;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

public sealed class QsNote
{
    public int Id { get; set; }

    public string Body { get; set; } = "";

    public int Rank { get; set; }
}

public sealed class QsDefaulted
{
    public int Id { get; set; }

    public string Title { get; set; } = "";

    public DateTime Created { get; set; }

    public int Level { get; set; }
}

public sealed class QsStamp
{
    public int Id { get; set; }

    public string Label { get; set; } = "";

    public long Version { get; set; }
}

public sealed class QsCoded
{
    public int Id { get; set; }

    public string Code { get; set; } = "";
}

public sealed class QsIso
{
    public int Id { get; set; }

    public string? Iso { get; set; }
}

public sealed class QsText
{
    public int Id { get; set; }

    public string Doc { get; set; } = "";

    public string Ci { get; set; } = "";

    public decimal Amount { get; set; }

    public int Qty { get; set; }

    public string Name { get; set; } = "";
}

public sealed class QsDefaults
{
    public int Id { get; set; }

    public DateTime Created { get; set; }
}

public sealed class QsOnlyKeys
{
    public int A { get; set; }

    public int B { get; set; }
}

public enum QsSmall : byte
{
    Low = 1,
    High = 2,
}

public sealed class QsEnumed
{
    public int Id { get; set; }

    public QsSmall Level { get; set; }
}

public sealed class QsDb(DbContextOptions<QsDb> options) : DbContext(options)
{
    public DbSet<QsNote> Notes => Set<QsNote>();

    public DbSet<QsDefaulted> Defaulted => Set<QsDefaulted>();

    public DbSet<QsStamp> Stamps => Set<QsStamp>();

    public DbSet<QsCoded> Coded => Set<QsCoded>();

    public DbSet<QsIso> Isos => Set<QsIso>();

    public DbSet<QsText> Texts => Set<QsText>();

    public DbSet<QsDefaults> Defaults => Set<QsDefaults>();

    public DbSet<QsOnlyKeys> OnlyKeys => Set<QsOnlyKeys>();

    public DbSet<QsEnumed> Enumed => Set<QsEnumed>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.Entity<QsNote>(note => note.Property(n => n.Id).ValueGeneratedOnAdd());
        modelBuilder.Entity<QsDefaulted>(defaulted =>
        {
            defaulted.Property(d => d.Created).HasDefaultValueSql("now()");
            defaulted.Property(d => d.Level).HasDefaultValueSql("5");
        });
        modelBuilder.Entity<QsStamp>(stamp =>
        {
            stamp.Property(s => s.Id).ValueGeneratedNever();
            stamp.Property(s => s.Version).ValueGeneratedOnAddOrUpdate();
        });
        modelBuilder.Entity<QsCoded>(coded => coded.Property(c => c.Id).ValueGeneratedNever());
        modelBuilder.Entity<QsIso>(iso =>
            iso.Property(i => i.Iso).HasDefaultValueSql("current_setting('transaction_isolation')")
        );
        modelBuilder.Entity<QsText>(text =>
        {
            text.Property(t => t.Id).ValueGeneratedNever();
            text.Property(t => t.Doc).HasColumnType("jsonb");
            text.Property(t => t.Ci).HasColumnType("citext");
            text.Property(t => t.Amount).HasColumnType("numeric(10,2)");
            text.Property(t => t.Qty).HasColumnType("numeric");
            text.Property(t => t.Name).HasColumnType("varchar(50)");
        });
        modelBuilder.Entity<QsDefaults>(defaults => defaults.Property(d => d.Created).HasDefaultValueSql("now()"));
        modelBuilder.Entity<QsOnlyKeys>(keys => keys.HasKey(nameof(QsOnlyKeys.A), nameof(QsOnlyKeys.B)));
        modelBuilder.Entity<QsEnumed>(enumed =>
        {
            enumed.Property(e => e.Id).ValueGeneratedNever();
            enumed.Property(e => e.Level).HasColumnType("smallint");
        });
    }
}

internal sealed class QsLog : ISimpleLogger
{
    private readonly List<(LogLevel Level, string Message)> entries = [];

    public string CategoryName => "qs";

    public bool IsEnabled(LogLevel level) => true;

    public void Log(LogLevel level, string message, Exception? exception = null)
    {
        lock (entries)
            entries.Add((level, message));
    }

    public void Log(LogLevel level, string message, IReadOnlyList<LogEventProperty> properties, Exception? exception = null) =>
        Log(level, message, exception);

    public void Log(LogEvent logEvent) => Log(logEvent.Level, logEvent.RenderedMessage, logEvent.Exception);

    public string[] Lines(LogLevel level)
    {
        lock (entries)
            return [.. entries.Where(entry => entry.Level == level).Select(entry => entry.Message)];
    }
}

// Acceptance tests of the data-context-saving spec that need a server, written from its Acceptance section. Each runs in
// its own schema (SchemaScope) and creates the tables it uses with SQL.
public static class ContextSavingServerAcceptance
{
    private static DbContextOptions<QsDb> Options(SchemaScope scope, ISimpleLogger? logger = null, bool sensitive = false)
    {
        DbContextOptionsBuilder<QsDb> builder = new DbContextOptionsBuilder<QsDb>().UsePostgres(scope.Source);
        if (logger is not null)
            builder.UseLogger(logger);
        return builder.EnableSensitiveDataLogging(sensitive).Options;
    }

    private static Task<long> CountAsync(SchemaScope scope, string table, string? where, CancellationToken cancellation) =>
        SavingFailures.ScalarAsync(
            scope,
            $"SELECT count(*) FROM \"{table}\"" + (where is null ? "" : " WHERE " + where),
            r => r.GetInt64(0),
            cancellation
        );

    private static Task Sql(SchemaScope scope, string sql, CancellationToken cancellation) =>
        scope.ExecuteAsync(sql, cancellation);

    private const string NotesTable = "\"Notes\" (\"Id\" serial PRIMARY KEY, \"Body\" text NOT NULL, \"Rank\" int NOT NULL)";

    // ---------------------------------------------------------------- A1

    public static async Task a1_insert_writes_one_row_per_entity_and_reads_back_the_generated_key(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await Sql(scope, $"CREATE TABLE {scope.Schema}.{NotesTable}", cancellation).ConfigureAwait(false);
        var log = new QsLog();
        await using var db = new QsDb(Options(scope, log));
        QsNote[] notes = [new() { Body = "a", Rank = 1 }, new() { Body = "b", Rank = 2 }, new() { Body = "c", Rank = 3 }];
        db.Notes.AddRange(notes);

        int written = await db.SaveChangesAsync(cancellation).ConfigureAwait(false);

        Check.Equal(3, written, "the rows written");
        Check.True(notes.All(n => n.Id > 0), "every key is read back");
        Check.Equal(3, notes.Select(n => n.Id).Distinct().Count(), "the keys are distinct");
        Check.True(notes.All(n => db.Entry(n).State == EntityState.Unchanged), "every entry is Unchanged");
        Check.Equal(3L, await CountAsync(scope, "Notes", null, cancellation).ConfigureAwait(false), "rows on the server");
        string[] inserts =
        [
            .. log.Lines(LogLevel.Information).Where(line => line.Contains("INSERT INTO", StringComparison.Ordinal)),
        ];
        Check.True(inserts.Length > 0, "the insert is logged");
        Check.True(
            inserts.All(line =>
                !line[..line.IndexOf("VALUES", StringComparison.Ordinal)].Contains("\"Id\"", StringComparison.Ordinal)
            ),
            "the generated key is omitted from the INSERT"
        );

        int logged = log.Lines(LogLevel.Information).Length;
        QsNote? again = await db.Notes.FindAsync([notes[1].Id], cancellation).ConfigureAwait(false);
        Check.True(ReferenceEquals(again, notes[1]), "FindAsync returns the same instance");
        Check.Equal(logged, log.Lines(LogLevel.Information).Length, "FindAsync of a tracked key does no I/O");
    }

    // ---------------------------------------------------------------- A3

    public static async Task a3_defaults_are_omitted_at_the_clr_default_and_generated_columns_are_never_written(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        string schema = scope.Schema;
        await Sql(
                scope,
                $"CREATE TABLE {scope.Schema}.\"Defaulted\" (\"Id\" serial PRIMARY KEY, \"Title\" text NOT NULL, "
                    + "\"Created\" timestamptz NOT NULL DEFAULT now(), \"Level\" int NOT NULL DEFAULT 5)",
                cancellation
            )
            .ConfigureAwait(false);
        await Sql(
                scope,
                $"CREATE TABLE {scope.Schema}.\"Stamps\" (\"Id\" int PRIMARY KEY, \"Label\" text NOT NULL, \"Version\" bigint NOT NULL DEFAULT 0)",
                cancellation
            )
            .ConfigureAwait(false);
        await Sql(
                scope,
                $"CREATE FUNCTION {schema}.drt_bump() RETURNS trigger LANGUAGE plpgsql AS "
                    + "'BEGIN IF TG_OP = ''INSERT'' THEN NEW.\"Version\" := 10; ELSE NEW.\"Version\" := OLD.\"Version\" + 1; END IF; RETURN NEW; END'",
                cancellation
            )
            .ConfigureAwait(false);
        await Sql(
                scope,
                $"CREATE TRIGGER drt_bump BEFORE INSERT OR UPDATE ON {schema}.\"Stamps\" FOR EACH ROW EXECUTE FUNCTION {schema}.drt_bump()",
                cancellation
            )
            .ConfigureAwait(false);
        var log = new QsLog();
        await using var db = new QsDb(Options(scope, log));
        var omitted = new QsDefaulted { Title = "a" };
        var written = new QsDefaulted
        {
            Title = "b",
            Level = 9,
            Created = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc),
        };
        db.Defaulted.Add(omitted);
        await db.SaveChangesAsync(cancellation).ConfigureAwait(false);
        db.Defaulted.Add(written);
        await db.SaveChangesAsync(cancellation).ConfigureAwait(false);

        Check.Equal(5, omitted.Level, "the database default is read back");
        Check.True(omitted.Created.Year >= 2026, "the database's now() is read back");
        Check.Equal(9, written.Level, "a value other than the CLR default is written");
        Check.Equal(2020, written.Created.Year, "a written timestamp is kept");
        Check.Equal(
            9,
            await SavingFailures
                .ScalarAsync(scope, "SELECT \"Level\" FROM \"Defaulted\" WHERE \"Title\" = 'b'", r => r.GetInt32(0), cancellation)
                .ConfigureAwait(false),
            "the stored level of the written row"
        );
        string[] defaultedInserts =
        [
            .. log.Lines(LogLevel.Information)
                .Where(line => line.Contains("INSERT INTO \"Defaulted\"", StringComparison.Ordinal)),
        ];
        Check.Equal(2, defaultedInserts.Length, "two inserts");
        string first = defaultedInserts[0][..defaultedInserts[0].IndexOf("VALUES", StringComparison.Ordinal)];
        string second = defaultedInserts[1][..defaultedInserts[1].IndexOf("VALUES", StringComparison.Ordinal)];
        Check.True(
            !first.Contains("\"Level\"", StringComparison.Ordinal) && !first.Contains("\"Created\"", StringComparison.Ordinal),
            "the defaulted columns holding their CLR defaults are omitted from the INSERT"
        );
        Check.True(
            second.Contains("\"Level\"", StringComparison.Ordinal) && second.Contains("\"Created\"", StringComparison.Ordinal),
            "the defaulted columns holding other values are in the INSERT"
        );

        var stamp = new QsStamp { Id = 1, Label = "a" };
        db.Stamps.Add(stamp);
        await db.SaveChangesAsync(cancellation).ConfigureAwait(false);
        Check.Equal(10L, stamp.Version, "the value generated by the INSERT is read back");
        stamp.Label = "b";
        await db.SaveChangesAsync(cancellation).ConfigureAwait(false);
        Check.Equal(11L, stamp.Version, "the value generated by the UPDATE is read back");
        stamp.Label = "c";
        await db.SaveChangesAsync(cancellation).ConfigureAwait(false);
        Check.Equal(12L, stamp.Version, "the value generated by a second UPDATE is read back");
        string[] statements =
        [
            .. log.Lines(LogLevel.Information).Where(line => line.Contains("\"Stamps\"", StringComparison.Ordinal)),
        ];
        Check.True(
            statements.All(line => !line.Contains("\"Version\" = $", StringComparison.Ordinal))
                && statements
                    .Where(line => line.Contains("INSERT", StringComparison.Ordinal))
                    .All(line =>
                        !line[..line.IndexOf("VALUES", StringComparison.Ordinal)]
                            .Contains("\"Version\"", StringComparison.Ordinal)
                    ),
            "a generated property is never written"
        );
    }

    // ---------------------------------------------------------------- A4

    public static async Task a4_an_update_sets_exactly_the_changed_column_and_an_unchanged_entity_sends_nothing(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await Sql(scope, $"CREATE TABLE {scope.Schema}.{NotesTable}", cancellation).ConfigureAwait(false);
        await Sql(scope, "INSERT INTO \"Notes\" (\"Id\", \"Body\", \"Rank\") VALUES (7, 'old', 4)", cancellation)
            .ConfigureAwait(false);
        var log = new QsLog();
        await using var db = new QsDb(Options(scope, log));
        QsNote? note = await db.Notes.FindAsync([7], cancellation).ConfigureAwait(false);
        Check.True(note is not null, "the row is found");
        Check.Equal(EntityState.Unchanged, db.Entry(note!).State, "the found row is Unchanged");

        int logged = log.Lines(LogLevel.Information).Length;
        Check.Equal(0, await db.SaveChangesAsync(cancellation).ConfigureAwait(false), "a save with no change returns 0");
        Check.Equal(logged, log.Lines(LogLevel.Information).Length, "a save with no change sends nothing");

        note!.Body = "new";
        Check.Equal(EntityState.Modified, db.Entry(note).State, "the changed entity is Modified");
        Check.Equal(1, await db.SaveChangesAsync(cancellation).ConfigureAwait(false), "the update's rows");
        string update = log.Lines(LogLevel.Information).Last(line => line.Contains("UPDATE", StringComparison.Ordinal));
        Check.True(
            update.Contains("SET \"Body\" = $1 WHERE \"Id\" = $2", StringComparison.Ordinal),
            "the UPDATE sets only Body: " + update
        );
        Check.Equal(
            "new/4",
            await SavingFailures
                .ScalarAsync(
                    scope,
                    "SELECT \"Body\" || '/' || \"Rank\" FROM \"Notes\" WHERE \"Id\" = 7",
                    r => r.GetString(0),
                    cancellation
                )
                .ConfigureAwait(false),
            "the row on the server"
        );
    }

    // ---------------------------------------------------------------- A9

    public static async Task a9_one_save_can_delete_a_row_and_insert_another_with_the_same_unique_value(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await Sql(
                scope,
                $"CREATE TABLE {scope.Schema}.\"Coded\" (\"Id\" int PRIMARY KEY, \"Code\" text NOT NULL UNIQUE)",
                cancellation
            )
            .ConfigureAwait(false);
        await Sql(scope, "INSERT INTO \"Coded\" VALUES (1, 'same')", cancellation).ConfigureAwait(false);
        await using var db = new QsDb(Options(scope));
        db.Coded.Add(new QsCoded { Id = 2, Code = "same" });
        QsCoded? old = await db.Coded.FindAsync([1], cancellation).ConfigureAwait(false);
        db.Coded.Remove(old!);

        Check.Equal(2, await db.SaveChangesAsync(cancellation).ConfigureAwait(false), "the delete and the insert");

        Check.Equal(
            "2",
            await SavingFailures
                .ScalarAsync(scope, "SELECT string_agg(\"Id\"::text, ',') FROM \"Coded\"", r => r.GetString(0), cancellation)
                .ConfigureAwait(false),
            "the row that holds the value now"
        );
    }

    // ---------------------------------------------------------------- A10, A11

    public static async Task a10_and_a11_a_failed_save_commits_none_of_its_statements(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await Sql(
                scope,
                $"CREATE TABLE {scope.Schema}.\"Coded\" (\"Id\" int PRIMARY KEY, \"Code\" text NOT NULL UNIQUE)",
                cancellation
            )
            .ConfigureAwait(false);
        await Sql(scope, "INSERT INTO \"Coded\" VALUES (1, 'a'), (3, 'c')", cancellation).ConfigureAwait(false);
        await using var db = new QsDb(Options(scope));

        var vanished = new QsCoded { Id = 2, Code = "gone" };
        db.Coded.Attach(vanished);
        vanished.Code = "changed";
        QsCoded? three = await db.Coded.FindAsync([3], cancellation).ConfigureAwait(false);
        db.Coded.Remove(three!);
        db.Coded.Add(new QsCoded { Id = 9, Code = "nine" });
        DbUpdateConcurrencyException zero = await Check
            .ThrowsAsync<DbUpdateConcurrencyException>(() => db.SaveChangesAsync(cancellation), "the update of a missing row")
            .ConfigureAwait(false);
        Check.True(
            zero.Entries.Count == 1 && ReferenceEquals(zero.Entries[0].Entity, vanished),
            "the failure names the update's entry"
        );
        Check.Equal(
            2L,
            await CountAsync(scope, "Coded", null, cancellation).ConfigureAwait(false),
            "no statement of the save is committed"
        );

        db.Entry(vanished).State = EntityState.Detached;
        db.Entry(three!).State = EntityState.Unchanged;
        var fine = new QsCoded { Id = 8, Code = "eight" };
        var clash = new QsCoded { Id = 10, Code = "a" };
        db.Coded.Add(fine);
        db.Coded.Add(clash);
        DbUpdateException violation = await Check
            .ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(cancellation), "the unique violation")
            .ConfigureAwait(false);
        Check.True(
            violation.Entries.Count == 1 && ReferenceEquals(violation.Entries[0].Entity, clash),
            "the failure names the violating insert"
        );
        Check.True(violation.InnerException is DatabaseServerException, "the inner exception is the server's");
        Check.Equal(
            2L,
            await CountAsync(scope, "Coded", null, cancellation).ConfigureAwait(false),
            "nothing of the failed save is committed"
        );
    }

    // ---------------------------------------------------------------- A16, A18

    public static async Task a16_transactions_run_at_their_level_and_commit_or_roll_back_their_saves(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await Sql(
                scope,
                $"CREATE TABLE {scope.Schema}.\"Isos\" (\"Id\" serial PRIMARY KEY, \"Iso\" text NOT NULL DEFAULT current_setting('transaction_isolation'))",
                cancellation
            )
            .ConfigureAwait(false);
        await using var db = new QsDb(Options(scope));

        foreach (
            (IsolationLevel level, string name) in new (IsolationLevel, string)[]
            {
                (IsolationLevel.Serializable, "serializable"),
                (IsolationLevel.RepeatableRead, "repeatable read"),
                (IsolationLevel.ReadCommitted, "read committed"),
            }
        )
        {
            var probe = new QsIso();
            await using IDbContextTransaction transaction = await db
                .Database.BeginTransactionAsync(level, cancellation)
                .ConfigureAwait(false);
            db.Isos.Add(probe);
            await db.SaveChangesAsync(cancellation).ConfigureAwait(false);
            Check.Equal(name, probe.Iso, $"the isolation level inside {level}");
            await transaction.CommitAsync(cancellation).ConfigureAwait(false);
        }
        Check.Equal(3L, await CountAsync(scope, "Isos", null, cancellation).ConfigureAwait(false), "the committed rows");

        await using (IDbContextTransaction rolled = await db.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false))
        {
            db.Isos.AddRange(new QsIso(), new QsIso());
            await db.SaveChangesAsync(cancellation).ConfigureAwait(false);
            db.Isos.Add(new QsIso());
            await db.SaveChangesAsync(cancellation).ConfigureAwait(false);
            Check.Equal(
                3L,
                await CountAsync(scope, "Isos", null, cancellation).ConfigureAwait(false),
                "uncommitted rows are invisible elsewhere"
            );
            await Check
                .ThrowsAsync<InvalidOperationException>(
                    () => db.Database.BeginTransactionAsync(cancellation),
                    "a second transaction while one is open"
                )
                .ConfigureAwait(false);
            await rolled.RollbackAsync(cancellation).ConfigureAwait(false);
        }
        Check.Equal(
            3L,
            await CountAsync(scope, "Isos", null, cancellation).ConfigureAwait(false),
            "a rolled back transaction leaves none of its rows"
        );

        await using (IDbContextTransaction disposed = await db.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false))
        {
            db.Isos.Add(new QsIso());
            await db.SaveChangesAsync(cancellation).ConfigureAwait(false);
            _ = disposed;
        }
        Check.Equal(
            3L,
            await CountAsync(scope, "Isos", null, cancellation).ConfigureAwait(false),
            "a transaction disposed without a commit rolls back"
        );

        await using (IDbContextTransaction kept = await db.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false))
        {
            db.Isos.AddRange(new QsIso(), new QsIso());
            await db.SaveChangesAsync(cancellation).ConfigureAwait(false);
            await kept.CommitAsync(cancellation).ConfigureAwait(false);
        }
        Check.Equal(
            5L,
            await CountAsync(scope, "Isos", null, cancellation).ConfigureAwait(false),
            "a committed transaction keeps all its rows"
        );
    }

    private static async Task<long> IdleInTransactionAsync(SchemaScope scope, CancellationToken cancellation) =>
        await SavingFailures
            .ScalarAsync(
                scope,
                "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND pid <> pg_backend_pid() "
                    + "AND state LIKE 'idle in transaction%'",
                r => r.GetInt64(0),
                cancellation
            )
            .ConfigureAwait(false);

    public static async Task a18_disposing_a_context_in_a_transaction_returns_a_connection_with_none_open(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await Sql(scope, $"CREATE TABLE {scope.Schema}.{NotesTable}", cancellation).ConfigureAwait(false);
        var first = new QsDb(Options(scope));
        await first.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false);
        first.Notes.Add(new QsNote { Body = "a" });
        await first.SaveChangesAsync(cancellation).ConfigureAwait(false);
        await first.DisposeAsync().ConfigureAwait(false);
        Check.Equal(
            0L,
            await IdleInTransactionAsync(scope, cancellation).ConfigureAwait(false),
            "no session left in a transaction after DisposeAsync"
        );
        Check.Equal(
            0L,
            await CountAsync(scope, "Notes", null, cancellation).ConfigureAwait(false),
            "the next rent sees no row of the transaction"
        );

        var second = new QsDb(Options(scope));
        await second.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false);
        second.Notes.Add(new QsNote { Body = "b" });
        await second.SaveChangesAsync(cancellation).ConfigureAwait(false);
        second.Dispose();
        var clock = Stopwatch.StartNew();
        while (
            await IdleInTransactionAsync(scope, cancellation).ConfigureAwait(false) != 0
            && clock.Elapsed < TimeSpan.FromSeconds(10)
        )
            await Task.Delay(50, cancellation).ConfigureAwait(false);
        Check.Equal(
            0L,
            await IdleInTransactionAsync(scope, cancellation).ConfigureAwait(false),
            "the connection reaches the pool after Dispose()"
        );
        Check.Equal(
            0L,
            await CountAsync(scope, "Notes", null, cancellation).ConfigureAwait(false),
            "Dispose() rolled the transaction back"
        );
    }

    // ---------------------------------------------------------------- A21

    public static async Task a21_an_out_of_range_enum_in_a_row_carries_its_value_only_with_sensitive_logging(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await Sql(
                scope,
                $"CREATE TABLE {scope.Schema}.\"Enumed\" (\"Id\" int PRIMARY KEY, \"Level\" smallint NOT NULL)",
                cancellation
            )
            .ConfigureAwait(false);
        await Sql(scope, "INSERT INTO \"Enumed\" VALUES (1, 31337)", cancellation).ConfigureAwait(false);

        foreach (bool sensitive in new[] { false, true })
        {
            await using var db = new QsDb(Options(scope, null, sensitive));
            Exception error = await Check
                .ThrowsAsync<Exception>(
                    async () => await db.Enumed.FindAsync([1], cancellation).ConfigureAwait(false),
                    "the row holding 31337"
                )
                .ConfigureAwait(false);
            string chain = "";
            for (Exception? next = error; next is not null; next = next.InnerException)
                chain += next.Message + " | ";
            Check.True(
                chain.Contains("31337", StringComparison.Ordinal) == sensitive,
                $"sensitive logging {sensitive}: the value in the message ({chain})"
            );
        }
    }

    // ---------------------------------------------------------------- A23

    public static async Task a23_jsonb_citext_numeric_and_varchar_columns_round_trip_and_default_only_inserts_work(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await Sql(
                scope,
                $"CREATE TABLE {scope.Schema}.\"Texts\" (\"Id\" int PRIMARY KEY, \"Doc\" jsonb NOT NULL, \"Ci\" citext NOT NULL, "
                    + "\"Amount\" numeric(10,2) NOT NULL, \"Qty\" numeric NOT NULL, \"Name\" varchar(50) NOT NULL)",
                cancellation
            )
            .ConfigureAwait(false);
        await Sql(
                scope,
                $"CREATE TABLE {scope.Schema}.\"Defaults\" (\"Id\" serial PRIMARY KEY, \"Created\" timestamptz NOT NULL DEFAULT now())",
                cancellation
            )
            .ConfigureAwait(false);
        await Sql(
                scope,
                $"CREATE TABLE {scope.Schema}.\"OnlyKeys\" (\"A\" int, \"B\" int, PRIMARY KEY (\"A\", \"B\"))",
                cancellation
            )
            .ConfigureAwait(false);
        await using (var writer = new QsDb(Options(scope)))
        {
            writer.Texts.Add(
                new QsText
                {
                    Id = 1,
                    Doc = "{\"a\": 1}",
                    Ci = "MiXed",
                    Amount = 12.34m,
                    Qty = 3,
                    Name = "name",
                }
            );
            Check.Equal(1, await writer.SaveChangesAsync(cancellation).ConfigureAwait(false), "the typed row is saved");
        }
        await using (var reader = new QsDb(Options(scope)))
        {
            QsText? found = await reader.Texts.FindAsync([1], cancellation).ConfigureAwait(false);
            Check.True(found is not null, "the typed row is found");
            Check.Equal("{\"a\": 1}", found!.Doc, "the jsonb value");
            Check.Equal("MiXed", found.Ci, "the citext value");
            Check.Equal(12.34m, found.Amount, "the numeric(10,2) value");
            Check.Equal(3, found.Qty, "the int over a numeric column");
            Check.Equal("name", found.Name, "the varchar value");
            found.Doc = "{\"b\": 2}";
            found.Qty = 4;
            found.Name = "other";
            Check.Equal(1, await reader.SaveChangesAsync(cancellation).ConfigureAwait(false), "the typed update");
        }
        await using (var again = new QsDb(Options(scope)))
        {
            QsText? found = await again.Texts.FindAsync([1], cancellation).ConfigureAwait(false);
            Check.Equal("{\"b\": 2}", found!.Doc, "the updated jsonb value");
            Check.Equal(4, found.Qty, "the updated quantity");
        }

        await using var db = new QsDb(Options(scope));
        var defaults = new QsDefaults();
        db.Defaults.Add(defaults);
        Check.Equal(1, await db.SaveChangesAsync(cancellation).ConfigureAwait(false), "the DEFAULT VALUES insert");
        Check.True(defaults.Id > 0 && defaults.Created.Year >= 2026, "both generated columns are read back");

        var keys = new QsOnlyKeys { A = 1, B = 2 };
        db.OnlyKeys.Update(keys);
        Check.Equal(
            0,
            await db.SaveChangesAsync(cancellation).ConfigureAwait(false),
            "an update of key columns only counts no row"
        );
        Check.Equal(EntityState.Unchanged, db.Entry(keys).State, "and leaves the entity Unchanged");
    }

    // ---------------------------------------------------------------- A26

    public static async Task a26_the_saving_tests_run_twice_in_a_row_and_leave_no_schema_behind(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using var admin = new PostgresSource(PostgresServers.Options(server));
        async Task<string> SchemasAsync()
        {
            DatabaseConnection connection = await admin.OpenConnectionAsync(cancellation).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                RowReader reader = await connection
                    .CreateCommand(
                        "SELECT coalesce(string_agg(nspname, ',' ORDER BY nspname), '') FROM pg_namespace WHERE nspname LIKE 'drt\\_%'"
                    )
                    .ExecuteReaderAsync(cancellation)
                    .ConfigureAwait(false);
                await using (reader.ConfigureAwait(false))
                {
                    Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), "the schema list has a row");
                    return reader.GetString(0);
                }
            }
        }

        string before = await SchemasAsync().ConfigureAwait(false);
        Type[] epic = [typeof(Saving), typeof(SavingFailures), typeof(ContextTransactions), typeof(ReadmeSaving)];
        BehaviourTest[] tests =
        [
            .. BehaviourSuite.All.Where(test => test.AppliesTo(server) && epic.Contains(test.Run.Method.DeclaringType)),
        ];
        Check.True(tests.Length >= 10, $"the epic's tests are listed ({tests.Length})");
        for (int run = 0; run < 2; run++)
        {
            foreach (BehaviourTest test in tests)
                await test.Run(server, cancellation).ConfigureAwait(false);
            Check.Equal(before, await SchemasAsync().ConfigureAwait(false), $"the schemas left after run {run + 1}");
        }
    }

    // ---------------------------------------------------------------- A29

    public static async Task a29_the_readme_sample_runs_against_the_server(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await Sql(
                scope,
                $"CREATE TABLE {scope.Schema}.\"Notes\" (\"Id\" serial PRIMARY KEY, \"Body\" text NOT NULL)",
                cancellation
            )
            .ConfigureAwait(false);

        (int written, int updated, EntityState state, ReadmeSaving.Note note, ReadmeSaving.Note? found) = await ReadmeSaving
            .SampleAsync(scope.Options<ReadmeSaving.AppDb>(), cancellation)
            .ConfigureAwait(false);

        Check.Equal((1, 1, EntityState.Modified), (written, updated, state), "the sample's results");
        Check.True(note.Id > 0 && ReferenceEquals(note, found), "the sample's note is found by its key");
        Check.Equal(
            0L,
            await CountAsync(scope, "Notes", null, cancellation).ConfigureAwait(false),
            "the sample's committed delete"
        );
    }

    // ---------------------------------------------------------------- A31

    public static async Task a31_a_save_blocked_on_a_row_lock_ends_within_five_seconds_of_its_cancellation(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await Sql(scope, $"CREATE TABLE {scope.Schema}.{NotesTable}", cancellation).ConfigureAwait(false);
        await Sql(scope, "INSERT INTO \"Notes\" VALUES (1, 'old', 1)", cancellation).ConfigureAwait(false);
        await using var db = new QsDb(Options(scope));
        QsNote? note = await db.Notes.FindAsync([1], cancellation).ConfigureAwait(false);
        note!.Body = "new";
        DatabaseConnection locker = await scope.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (locker.ConfigureAwait(false))
        {
            DatabaseTransaction locking = await locker
                .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellation)
                .ConfigureAwait(false);
            await using (locking.ConfigureAwait(false))
            {
                await locker
                    .CreateCommand("SELECT \"Id\" FROM \"Notes\" WHERE \"Id\" = 1 FOR UPDATE")
                    .ExecuteAsync(cancellation)
                    .ConfigureAwait(false);
                using var cancel = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                cancel.CancelAfter(TimeSpan.FromMilliseconds(700));
                var clock = Stopwatch.StartNew();

                await Check
                    .ThrowsAsync<OperationCanceledException>(
                        () => db.SaveChangesAsync(cancel.Token),
                        "the save blocked by the row lock"
                    )
                    .ConfigureAwait(false);

                Check.True(clock.Elapsed < TimeSpan.FromSeconds(5.7), $"the save ended {clock.Elapsed} after it started");
                Check.Equal(EntityState.Modified, db.Entry(note).State, "the entry is as before the save");
                await locking.RollbackAsync(cancellation).ConfigureAwait(false);
            }
        }
        Check.Equal(
            "old",
            await SavingFailures
                .ScalarAsync(scope, "SELECT \"Body\" FROM \"Notes\" WHERE \"Id\" = 1", r => r.GetString(0), cancellation)
                .ConfigureAwait(false),
            "the row is unchanged"
        );
    }

    // ---------------------------------------------------------------- A32

    public static async Task a32_a_failed_save_in_a_user_transaction_is_undone_to_its_savepoint(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await Sql(
                scope,
                $"CREATE TABLE {scope.Schema}.\"Coded\" (\"Id\" int PRIMARY KEY, \"Code\" text NOT NULL UNIQUE)",
                cancellation
            )
            .ConfigureAwait(false);
        await Sql(scope, "INSERT INTO \"Coded\" VALUES (50, 'fifty')", cancellation).ConfigureAwait(false);
        await using var db = new QsDb(Options(scope));
        await using IDbContextTransaction transaction = await db
            .Database.BeginTransactionAsync(cancellation)
            .ConfigureAwait(false);

        var first = new QsCoded { Id = 1, Code = "a" };
        db.Coded.Add(first);
        Check.Equal(1, await db.SaveChangesAsync(cancellation).ConfigureAwait(false), "the first save");

        QsCoded fifty = db.Coded.Attach(new QsCoded { Id = 50, Code = "fifty" }).Entity;
        db.Coded.Remove(fifty);
        var missing = new QsCoded { Id = 60, Code = "missing" };
        db.Coded.Attach(missing);
        missing.Code = "changed";
        DbUpdateConcurrencyException zero = await Check
            .ThrowsAsync<DbUpdateConcurrencyException>(
                () => db.SaveChangesAsync(cancellation),
                "a zero-row update after a successful delete"
            )
            .ConfigureAwait(false);
        Check.True(
            zero.Entries.Count == 1 && ReferenceEquals(zero.Entries[0].Entity, missing),
            "the entry is the failing statement's, unshifted"
        );
        db.Entry(fifty).State = EntityState.Detached;
        db.Entry(missing).State = EntityState.Detached;

        var third = new QsCoded { Id = 3, Code = "c" };
        db.Coded.Add(third);
        Check.Equal(1, await db.SaveChangesAsync(cancellation).ConfigureAwait(false), "a further save in the same transaction");

        var five = new QsCoded { Id = 5, Code = "e" };
        var clash = new QsCoded { Id = 4, Code = "a" };
        db.Coded.Add(five);
        db.Coded.Add(clash);
        DbUpdateException violation = await Check
            .ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(cancellation), "a unique violation")
            .ConfigureAwait(false);
        Check.True(
            violation.Entries.Count == 1 && ReferenceEquals(violation.Entries[0].Entity, clash),
            "the violation's entry is the failing statement's, unshifted"
        );
        db.Entry(five).State = EntityState.Detached;
        db.Entry(clash).State = EntityState.Detached;

        db.Coded.Add(new QsCoded { Id = 6, Code = "f" });
        Check.Equal(1, await db.SaveChangesAsync(cancellation).ConfigureAwait(false), "a save after the violation");
        await transaction.CommitAsync(cancellation).ConfigureAwait(false);

        Check.Equal(
            "1,3,6,50",
            await SavingFailures
                .ScalarAsync(
                    scope,
                    "SELECT string_agg(\"Id\"::text, ',' ORDER BY \"Id\") FROM \"Coded\"",
                    r => r.GetString(0),
                    cancellation
                )
                .ConfigureAwait(false),
            "the rows after the commit: each of the successful saves once, nothing of the failed ones"
        );
    }

    // ---------------------------------------------------------------- A35

    public static async Task a35_a_deferred_violation_and_a_skipped_insert_fail_a_one_statement_save(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        string schema = scope.Schema;
        await Sql(
                scope,
                $"CREATE TABLE {scope.Schema}.\"Coded\" (\"Id\" int PRIMARY KEY, \"Code\" text NOT NULL, "
                    + "CONSTRAINT drt_qs_code UNIQUE (\"Code\") DEFERRABLE INITIALLY DEFERRED)",
                cancellation
            )
            .ConfigureAwait(false);
        await Sql(scope, "INSERT INTO \"Coded\" VALUES (1, 'x')", cancellation).ConfigureAwait(false);
        await using (var db = new QsDb(Options(scope)))
        {
            var clash = new QsCoded { Id = 2, Code = "x" };
            db.Coded.Add(clash);

            DbUpdateException failure = await Check
                .ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(cancellation), "the deferred unique violation")
                .ConfigureAwait(false);

            Check.True(failure is not DbUpdateConcurrencyException, "a deferred violation is not a concurrency failure");
            Check.True(
                failure.Entries.Count == 1 && ReferenceEquals(failure.Entries[0].Entity, clash),
                "the failure names the entry"
            );
            Check.Equal(EntityState.Added, db.Entry(clash).State, "the entry stays Added");
        }
        Check.Equal(1L, await CountAsync(scope, "Coded", null, cancellation).ConfigureAwait(false), "no row of the failed save");

        await Sql(
                scope,
                $"CREATE FUNCTION {schema}.drt_qs_skip() RETURNS trigger LANGUAGE plpgsql AS 'BEGIN RETURN NULL; END'",
                cancellation
            )
            .ConfigureAwait(false);
        await Sql(
                scope,
                $"CREATE TRIGGER drt_qs_skip BEFORE INSERT ON {schema}.\"Coded\" FOR EACH ROW EXECUTE FUNCTION {schema}.drt_qs_skip()",
                cancellation
            )
            .ConfigureAwait(false);
        await using (var db = new QsDb(Options(scope)))
        {
            var skipped = new QsCoded { Id = 3, Code = "y" };
            db.Coded.Add(skipped);

            DbUpdateConcurrencyException failure = await Check
                .ThrowsAsync<DbUpdateConcurrencyException>(() => db.SaveChangesAsync(cancellation), "an insert the trigger skips")
                .ConfigureAwait(false);

            Check.True(
                failure.Entries.Count == 1 && ReferenceEquals(failure.Entries[0].Entity, skipped),
                "the failure names the entry"
            );
        }
    }
}
#endif

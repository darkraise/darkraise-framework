#if DATA_DRIVER_POSTGRES
using System.Data;
using System.Diagnostics;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;
using Darkraise.Data.Testing.Behaviour.Orm;
using Darkraise.Logging;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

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

    // ---------------------------------------------------------------- A3

    // ---------------------------------------------------------------- A4

    // ---------------------------------------------------------------- A9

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
        Type[] epic =
        [
            typeof(Saving),
            typeof(SavingFailures),
            typeof(ContextTransactions),
            typeof(Orm.SavingFailures),
            typeof(Orm.ContextTransactions),
            typeof(Orm.ReadmeSaving),
        ];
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

#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
using System.Data;
using System.Diagnostics;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Logging;
using static Darkraise.Data.Testing.Behaviour.Orm.SavingFailures;

namespace Darkraise.Data.Testing.Behaviour.Orm;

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

/// <summary>The saving acceptance rows' entities that need no PostgreSQL column type, under the set names of the PostgreSQL rows' QsDb.</summary>
public sealed class QsSaveDb(DbContextOptions<QsSaveDb> options) : DbContext(options)
{
    public DbSet<QsNote> Notes => Set<QsNote>();

    public DbSet<QsDefaulted> Defaulted => Set<QsDefaulted>();

    public DbSet<QsStamp> Stamps => Set<QsStamp>();

    public DbSet<QsCoded> Coded => Set<QsCoded>();

    public DbSet<QsEnumed> Enumed => Set<QsEnumed>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        string now = Options.By("now()", "CURRENT_TIMESTAMP(6)", "SYSUTCDATETIME()");
        modelBuilder.Entity<QsNote>(note => note.Property(n => n.Id).ValueGeneratedOnAdd());
        modelBuilder.Entity<QsDefaulted>(defaulted =>
        {
            defaulted.Property(d => d.Created).HasDefaultValueSql(now);
            defaulted.Property(d => d.Level).HasDefaultValueSql("5");
        });
        modelBuilder.Entity<QsStamp>(stamp =>
        {
            stamp.Property(s => s.Id).ValueGeneratedNever();
            stamp.Property(s => s.Version).ValueGeneratedOnAddOrUpdate();
            // SQL Server reads the values of a table with triggers back after them; the others ignore the declaration.
            stamp.ToTable(table => table.HasTrigger("drt_bump_insert").HasTrigger("drt_bump_update"));
            // MySQL generates on add only an AUTO_INCREMENT key or a column default: the table's DEFAULT 0 is declared.
            if (Options.By(postgres: false, mysql: true, sqlserver: false))
                stamp.Property(s => s.Version).HasDefaultValueSql("0");
        });
        modelBuilder.Entity<QsCoded>(coded => coded.Property(c => c.Id).ValueGeneratedNever());
        modelBuilder.Entity<QsEnumed>(enumed =>
        {
            enumed.Property(e => e.Id).ValueGeneratedNever();
            enumed.Property(e => e.Level).HasColumnType("smallint");
        });
    }
}

// Acceptance tests of the data-context-saving spec that need a server and no PostgreSQL feature, over the neutral
// saving entities; the others stay in Behaviour/Postgres under the same class name.
public static class ContextSavingServerAcceptance
{
    // The insert's column list: SQL Server writes the columns it returns behind it, before VALUES.
    private static string InsertedColumns(string line)
    {
        int insert = line.IndexOf("INSERT INTO", StringComparison.Ordinal);
        return line[insert..line.IndexOf(')', insert)];
    }

    private static string CodedTable(ServerScope scope) =>
        scope.Ddl(
            "CREATE TABLE \"Coded\" (\"Id\" int PRIMARY KEY, \"Code\" text NOT NULL UNIQUE)",
            "CREATE TABLE `Coded` (`Id` int PRIMARY KEY, `Code` varchar(255) NOT NULL UNIQUE)",
            "CREATE TABLE [Coded] ([Id] int PRIMARY KEY, [Code] nvarchar(255) NOT NULL UNIQUE)"
        );

    private static DbContextOptions<QsSaveDb> Options(ServerScope scope, ISimpleLogger? logger = null, bool sensitive = false) =>
        scope.Options<QsSaveDb>(builder =>
        {
            if (logger is not null)
                builder.UseLogger(logger);
            builder.EnableSensitiveDataLogging(sensitive);
        });

    private static Task<long> RowsAsync(ServerScope scope, string table, string? where, CancellationToken cancellation) =>
        ScalarAsync(
            scope,
            $"SELECT count(*) FROM {Q(scope, table)}" + (where is null ? "" : " WHERE " + where),
            r => r.GetInt64(0),
            cancellation
        );

    private static string Schema(ServerScope scope) => scope.Home;

    public static async Task a10_and_a11_a_failed_save_commits_none_of_its_statements(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope.ExecuteAsync(CodedTable(scope), cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync($"INSERT INTO {Q(scope, "Coded")} VALUES (1, 'a'), (3, 'c')", cancellation)
            .ConfigureAwait(false);
        await using var db = new SavingContext(scope.Options<SavingContext>());

        var vanished = new Coded { Id = 2, Code = "gone" };
        db.Coded.Attach(vanished);
        vanished.Code = "changed";
        Coded? three = await db.Coded.FindAsync([3], cancellation).ConfigureAwait(false);
        db.Coded.Remove(three!);
        db.Coded.Add(new Coded { Id = 9, Code = "nine" });
        DbUpdateConcurrencyException zero = await Check
            .ThrowsAsync<DbUpdateConcurrencyException>(() => db.SaveChangesAsync(cancellation), "the update of a missing row")
            .ConfigureAwait(false);
        Check.True(
            zero.Entries.Count == 1 && ReferenceEquals(zero.Entries[0].Entity, vanished),
            "the failure names the update's entry"
        );
        Check.Equal(
            "1,3",
            await IdsAsync(scope, "Coded", cancellation).ConfigureAwait(false),
            "no statement of the save is committed"
        );

        db.Entry(vanished).State = EntityState.Detached;
        db.Entry(three!).State = EntityState.Unchanged;
        var fine = new Coded { Id = 8, Code = "eight" };
        var clash = new Coded { Id = 10, Code = "a" };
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
            "1,3",
            await IdsAsync(scope, "Coded", cancellation).ConfigureAwait(false),
            "nothing of the failed save is committed"
        );
    }

    public static async Task a31_a_save_blocked_on_a_row_lock_ends_within_five_seconds_of_its_cancellation(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope.ExecuteAsync(CodedTable(scope), cancellation).ConfigureAwait(false);
        await scope.ExecuteAsync($"INSERT INTO {Q(scope, "Coded")} VALUES (1, 'old')", cancellation).ConfigureAwait(false);
        await using var db = new SavingContext(scope.Options<SavingContext>());
        Coded? row = await db.Coded.FindAsync([1], cancellation).ConfigureAwait(false);
        row!.Code = "new";
        DatabaseConnection locker = await scope.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (locker.ConfigureAwait(false))
        {
            DatabaseTransaction locking = await locker
                .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellation)
                .ConfigureAwait(false);
            await using (locking.ConfigureAwait(false))
            {
                await locker
                    .CreateCommand(SavingFailures.LockRow(scope, "Coded"))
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
                Check.Equal(EntityState.Modified, db.Entry(row).State, "the entry is as before the save");
                await locking.RollbackAsync(cancellation).ConfigureAwait(false);
            }
        }
        IReadOnlyList<object?[]> code = await scope
            .ReadAsync($"SELECT {Q(scope, "Code")} FROM {Q(scope, "Coded")} WHERE {Q(scope, "Id")} = 1", cancellation)
            .ConfigureAwait(false);
        Check.Equal("old", (string)code[0][0]!, "the row is unchanged");
    }

    public static async Task a32_a_failed_save_in_a_user_transaction_is_undone_to_its_savepoint(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope.ExecuteAsync(CodedTable(scope), cancellation).ConfigureAwait(false);
        await scope.ExecuteAsync($"INSERT INTO {Q(scope, "Coded")} VALUES (50, 'fifty')", cancellation).ConfigureAwait(false);
        await using var db = new SavingContext(scope.Options<SavingContext>());
        await using IDbContextTransaction transaction = await db
            .Database.BeginTransactionAsync(cancellation)
            .ConfigureAwait(false);

        db.Coded.Add(new Coded { Id = 1, Code = "a" });
        Check.Equal(1, await db.SaveChangesAsync(cancellation).ConfigureAwait(false), "the first save");

        Coded fifty = db.Coded.Attach(new Coded { Id = 50, Code = "fifty" }).Entity;
        db.Coded.Remove(fifty);
        var missing = new Coded { Id = 60, Code = "missing" };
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

        db.Coded.Add(new Coded { Id = 3, Code = "c" });
        Check.Equal(1, await db.SaveChangesAsync(cancellation).ConfigureAwait(false), "a further save in the same transaction");

        var five = new Coded { Id = 5, Code = "e" };
        var clash = new Coded { Id = 4, Code = "a" };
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

        db.Coded.Add(new Coded { Id = 6, Code = "f" });
        Check.Equal(1, await db.SaveChangesAsync(cancellation).ConfigureAwait(false), "a save after the violation");
        await transaction.CommitAsync(cancellation).ConfigureAwait(false);

        Check.Equal(
            "1,3,6,50",
            await IdsAsync(scope, "Coded", cancellation).ConfigureAwait(false),
            "the rows after the commit: each of the successful saves once, nothing of the failed ones"
        );
    }

    public static async Task a29_the_readme_sample_runs_against_the_server(DatabaseServer server, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                scope.Ddl(
                    "CREATE TABLE \"Notes\" (\"Id\" serial PRIMARY KEY, \"Body\" text NOT NULL)",
                    "CREATE TABLE `Notes` (`Id` int AUTO_INCREMENT PRIMARY KEY, `Body` longtext NOT NULL)",
                    "CREATE TABLE [Notes] ([Id] int IDENTITY PRIMARY KEY, [Body] nvarchar(max) NOT NULL)"
                ),
                cancellation
            )
            .ConfigureAwait(false);

        (int written, int updated, EntityState state, ReadmeSaving.Note note, ReadmeSaving.Note? found) = await ReadmeSaving
            .SampleAsync(scope.Options<ReadmeSaving.AppDb>(), cancellation)
            .ConfigureAwait(false);

        Check.Equal((1, 1, EntityState.Modified), (written, updated, state), "the sample's results");
        Check.True(note.Id > 0 && ReferenceEquals(note, found), "the sample's note is found by its key");
        Check.Equal(0L, await CountAsync(scope, "Notes", cancellation).ConfigureAwait(false), "the sample's committed delete");
    }

    public static async Task a1_insert_writes_one_row_per_entity_and_reads_back_the_generated_key(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                scope.Ddl(
                    $"CREATE TABLE {Schema(scope)}.\"Notes\" (\"Id\" serial PRIMARY KEY, \"Body\" text NOT NULL, \"Rank\" int NOT NULL)",
                    "CREATE TABLE `Notes` (`Id` int AUTO_INCREMENT PRIMARY KEY, `Body` longtext NOT NULL, `Rank` int NOT NULL)",
                    "CREATE TABLE [Notes] ([Id] int IDENTITY PRIMARY KEY, [Body] nvarchar(max) NOT NULL, [Rank] int NOT NULL)"
                ),
                cancellation
            )
            .ConfigureAwait(false);
        var log = new QsLog();
        await using var db = new QsSaveDb(Options(scope, log));
        QsNote[] notes = [new() { Body = "a", Rank = 1 }, new() { Body = "b", Rank = 2 }, new() { Body = "c", Rank = 3 }];
        db.Notes.AddRange(notes);

        int written = await db.SaveChangesAsync(cancellation).ConfigureAwait(false);

        Check.Equal(3, written, "the rows written");
        Check.True(notes.All(n => n.Id > 0), "every key is read back");
        Check.Equal(3, notes.Select(n => n.Id).Distinct().Count(), "the keys are distinct");
        Check.True(notes.All(n => db.Entry(n).State == EntityState.Unchanged), "every entry is Unchanged");
        Check.Equal(3L, await RowsAsync(scope, "Notes", null, cancellation).ConfigureAwait(false), "rows on the server");
        string[] inserts =
        [
            .. log.Lines(LogLevel.Information).Where(line => line.Contains("INSERT INTO", StringComparison.Ordinal)),
        ];
        Check.True(inserts.Length > 0, "the insert is logged");
        Check.True(
            inserts.All(line => !InsertedColumns(line).Contains(Q(scope, "Id"), StringComparison.Ordinal)),
            "the generated key is omitted from the INSERT"
        );

        int logged = log.Lines(LogLevel.Information).Length;
        QsNote? again = await db.Notes.FindAsync([notes[1].Id], cancellation).ConfigureAwait(false);
        Check.True(ReferenceEquals(again, notes[1]), "FindAsync returns the same instance");
        Check.Equal(logged, log.Lines(LogLevel.Information).Length, "FindAsync of a tracked key does no I/O");
    }

    public static async Task a3_defaults_are_omitted_at_the_clr_default_and_generated_columns_are_never_written(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        string schema = Schema(scope);
        string[] ddl =
        [
            .. scope.By<string[]>(
                mysql:
                [
                    "CREATE TABLE `Defaulted` (`Id` int AUTO_INCREMENT PRIMARY KEY, `Title` longtext NOT NULL, "
                        + "`Created` datetime(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6), `Level` int NOT NULL DEFAULT 5)",
                    "CREATE TABLE `Stamps` (`Id` int PRIMARY KEY, `Label` longtext NOT NULL, `Version` bigint NOT NULL DEFAULT 0)",
                    "CREATE TRIGGER drt_bump_insert BEFORE INSERT ON `Stamps` FOR EACH ROW SET NEW.`Version` = 10",
                    "CREATE TRIGGER drt_bump_update BEFORE UPDATE ON `Stamps` FOR EACH ROW SET NEW.`Version` = OLD.`Version` + 1",
                ],
                sqlserver:
                [
                    "CREATE TABLE [Defaulted] ([Id] int IDENTITY PRIMARY KEY, [Title] nvarchar(max) NOT NULL, "
                        + "[Created] datetime2(7) NOT NULL DEFAULT SYSUTCDATETIME(), [Level] int NOT NULL DEFAULT 5)",
                    "CREATE TABLE [Stamps] ([Id] int PRIMARY KEY, [Label] nvarchar(max) NOT NULL, [Version] bigint NOT NULL DEFAULT 0)",
                    "CREATE TRIGGER drt_bump_insert ON [Stamps] AFTER INSERT AS "
                        + "UPDATE s SET [Version] = 10 FROM [Stamps] AS s JOIN inserted AS i ON i.[Id] = s.[Id]",
                    "CREATE TRIGGER drt_bump_update ON [Stamps] AFTER UPDATE AS IF TRIGGER_NESTLEVEL() = 1 "
                        + "UPDATE s SET [Version] = d.[Version] + 1 FROM [Stamps] AS s JOIN deleted AS d ON d.[Id] = s.[Id]",
                ],
                postgres:
                [
                    $"CREATE TABLE {schema}.\"Defaulted\" (\"Id\" serial PRIMARY KEY, \"Title\" text NOT NULL, "
                        + "\"Created\" timestamptz NOT NULL DEFAULT now(), \"Level\" int NOT NULL DEFAULT 5)",
                    $"CREATE TABLE {schema}.\"Stamps\" (\"Id\" int PRIMARY KEY, \"Label\" text NOT NULL, \"Version\" bigint NOT NULL DEFAULT 0)",
                    $"CREATE FUNCTION {schema}.drt_bump() RETURNS trigger LANGUAGE plpgsql AS "
                        + "'BEGIN IF TG_OP = ''INSERT'' THEN NEW.\"Version\" := 10; ELSE NEW.\"Version\" := OLD.\"Version\" + 1; END IF; RETURN NEW; END'",
                    $"CREATE TRIGGER drt_bump BEFORE INSERT OR UPDATE ON {schema}.\"Stamps\" FOR EACH ROW EXECUTE FUNCTION {schema}.drt_bump()",
                ]
            ),
        ];
        foreach (string statement in ddl)
            await scope.ExecuteAsync(statement, cancellation).ConfigureAwait(false);
        var log = new QsLog();
        await using var db = new QsSaveDb(Options(scope, log));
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
                .ScalarAsync(
                    scope,
                    $"SELECT {Q(scope, "Level")} FROM {Q(scope, "Defaulted")} WHERE {Q(scope, "Title")} = 'b'",
                    r => r.GetInt32(0),
                    cancellation
                )
                .ConfigureAwait(false),
            "the stored level of the written row"
        );
        string[] defaultedInserts =
        [
            .. log.Lines(LogLevel.Information)
                .Where(line => line.Contains("INSERT INTO " + Q(scope, "Defaulted"), StringComparison.Ordinal)),
        ];
        Check.Equal(2, defaultedInserts.Length, "two inserts");
        string first = InsertedColumns(defaultedInserts[0]);
        string second = InsertedColumns(defaultedInserts[1]);
        Check.True(
            !first.Contains(Q(scope, "Level"), StringComparison.Ordinal)
                && !first.Contains(Q(scope, "Created"), StringComparison.Ordinal),
            "the defaulted columns holding their CLR defaults are omitted from the INSERT"
        );
        Check.True(
            second.Contains(Q(scope, "Level"), StringComparison.Ordinal)
                && second.Contains(Q(scope, "Created"), StringComparison.Ordinal),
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
            .. log.Lines(LogLevel.Information).Where(line => line.Contains(Q(scope, "Stamps"), StringComparison.Ordinal)),
        ];
        Check.True(
            statements.All(line =>
                !line.Contains(Q(scope, "Version") + scope.Ddl(" = $", " = ?", " = @p"), StringComparison.Ordinal)
            )
                && statements
                    .Where(line => line.Contains("INSERT", StringComparison.Ordinal))
                    .All(line => !InsertedColumns(line).Contains(Q(scope, "Version"), StringComparison.Ordinal)),
            "a generated property is never written"
        );
    }

    public static async Task a4_an_update_sets_exactly_the_changed_column_and_an_unchanged_entity_sends_nothing(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                scope.Ddl(
                    $"CREATE TABLE {Schema(scope)}.\"Notes\" (\"Id\" serial PRIMARY KEY, \"Body\" text NOT NULL, \"Rank\" int NOT NULL)",
                    "CREATE TABLE `Notes` (`Id` int AUTO_INCREMENT PRIMARY KEY, `Body` longtext NOT NULL, `Rank` int NOT NULL)",
                    "CREATE TABLE [Notes] ([Id] int IDENTITY PRIMARY KEY, [Body] nvarchar(max) NOT NULL, [Rank] int NOT NULL)"
                ),
                cancellation
            )
            .ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                scope.Ddl(
                    "INSERT INTO \"Notes\" (\"Id\", \"Body\", \"Rank\") VALUES (7, 'old', 4)",
                    "INSERT INTO `Notes` (`Id`, `Body`, `Rank`) VALUES (7, 'old', 4)",
                    "SET IDENTITY_INSERT [Notes] ON; INSERT INTO [Notes] ([Id], [Body], [Rank]) VALUES (7, 'old', 4); "
                        + "SET IDENTITY_INSERT [Notes] OFF"
                ),
                cancellation
            )
            .ConfigureAwait(false);
        var log = new QsLog();
        await using var db = new QsSaveDb(Options(scope, log));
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
            update.Contains(
                scope.Ddl(
                    "SET \"Body\" = $1 WHERE \"Id\" = $2",
                    "SET `Body` = ? WHERE `Id` = ?",
                    "SET [Body] = @p0 WHERE [Id] = @p1"
                ),
                StringComparison.Ordinal
            ),
            "the UPDATE sets only Body: " + update
        );
        Check.Equal(
            "new/4",
            await SavingFailures
                .ScalarAsync(
                    scope,
                    scope.Ddl(
                        "SELECT \"Body\" || '/' || \"Rank\" FROM \"Notes\" WHERE \"Id\" = 7",
                        "SELECT CONCAT(`Body`, '/', `Rank`) FROM `Notes` WHERE `Id` = 7",
                        "SELECT CONCAT([Body], '/', [Rank]) FROM [Notes] WHERE [Id] = 7"
                    ),
                    r => r.GetString(0),
                    cancellation
                )
                .ConfigureAwait(false),
            "the row on the server"
        );
    }

    public static async Task a9_one_save_can_delete_a_row_and_insert_another_with_the_same_unique_value(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                scope.Ddl(
                    $"CREATE TABLE {Schema(scope)}.\"Coded\" (\"Id\" int PRIMARY KEY, \"Code\" text NOT NULL UNIQUE)",
                    "CREATE TABLE `Coded` (`Id` int PRIMARY KEY, `Code` varchar(255) NOT NULL UNIQUE)",
                    "CREATE TABLE [Coded] ([Id] int PRIMARY KEY, [Code] nvarchar(255) NOT NULL UNIQUE)"
                ),
                cancellation
            )
            .ConfigureAwait(false);
        await scope.ExecuteAsync($"INSERT INTO {Q(scope, "Coded")} VALUES (1, 'same')", cancellation).ConfigureAwait(false);
        await using var db = new QsSaveDb(Options(scope));
        db.Coded.Add(new QsCoded { Id = 2, Code = "same" });
        QsCoded? old = await db.Coded.FindAsync([1], cancellation).ConfigureAwait(false);
        db.Coded.Remove(old!);

        Check.Equal(2, await db.SaveChangesAsync(cancellation).ConfigureAwait(false), "the delete and the insert");

        Check.Equal(
            "2",
            await SavingFailures
                .ScalarAsync(
                    scope,
                    scope.Ddl(
                        "SELECT string_agg(\"Id\"::text, ',') FROM \"Coded\"",
                        "SELECT GROUP_CONCAT(`Id`) FROM `Coded`",
                        "SELECT STRING_AGG(CAST([Id] AS nvarchar(max)), ',') FROM [Coded]"
                    ),
                    r => r.GetString(0),
                    cancellation
                )
                .ConfigureAwait(false),
            "the row that holds the value now"
        );
    }

    public static async Task a21_an_out_of_range_enum_in_a_row_carries_its_value_only_with_sensitive_logging(
        DatabaseServer server,
        CancellationToken cancellation
    )
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE TABLE {(Schema(scope) is { Length: > 0 } s ? s + "." : "")}{Q(scope, "Enumed")} ({Q(scope, "Id")} int PRIMARY KEY, {Q(scope, "Level")} smallint NOT NULL)",
                cancellation
            )
            .ConfigureAwait(false);
        await scope.ExecuteAsync($"INSERT INTO {Q(scope, "Enumed")} VALUES (1, 31337)", cancellation).ConfigureAwait(false);

        foreach (bool sensitive in new[] { false, true })
        {
            await using var db = new QsSaveDb(Options(scope, null, sensitive));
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
}
#endif

#if DATA_DRIVER_SQLSERVER
using System.Data;
using System.Globalization;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;
using Darkraise.Data.Testing.Behaviour.Orm;

namespace Darkraise.Data.Testing.Behaviour.SqlServer;

// Saving on SQL Server alone: tables with triggers, explicit identity values, and saves the server ends.
public static class Saving
{
    // A5: a trigger neither hides a conflict nor changes a count, a declared one leaves the entity with the row's final
    // values, and an undeclared one that stops the read-back is named.
    public static async Task Sqlserver_saving_triggers(DatabaseServer server, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        foreach (
            string statement in (string[])
                [
                    "CREATE TABLE [Log] ([Id] int IDENTITY PRIMARY KEY, [Text] nvarchar(50) NOT NULL)",
                    "CREATE TABLE [Plain] ([Id] int PRIMARY KEY, [Label] nvarchar(50) NOT NULL)",
                    "CREATE TRIGGER [plain_log] ON [Plain] AFTER INSERT, UPDATE, DELETE AS INSERT INTO [Log] ([Text]) VALUES (N'one')",
                    "CREATE TABLE [Audited] ([Id] int IDENTITY PRIMARY KEY, [Name] nvarchar(50) NOT NULL, "
                        + "[Revision] bigint NULL DEFAULT 0, [Stamp] rowversion NOT NULL)",
                    "CREATE TRIGGER [audited_revision] ON [Audited] AFTER INSERT, UPDATE AS IF TRIGGER_NESTLEVEL() = 1 "
                        + "UPDATE a SET [Revision] = CASE WHEN i.[Name] = N'lost' THEN NULL ELSE a.[Revision] + 1 END "
                        + "FROM [Audited] AS a JOIN inserted AS i ON i.[Id] = a.[Id]",
                ]
        )
            await scope.ExecuteAsync(statement, cancellation).ConfigureAwait(false);

        await PlainAsync(scope, cancellation).ConfigureAwait(false);
        await DeclaredAsync(scope, cancellation).ConfigureAwait(false);

        foreach (int rows in new[] { 1, 2 })
        {
            await using var undeclared = new UndeclaredContext(scope.Options<UndeclaredContext>());
            undeclared.Audited.AddRange(Enumerable.Range(0, rows).Select(i => new Audited { Name = $"undeclared {i}" }));
            DbUpdateException refused = await Check
                .ThrowsAsync<DbUpdateException>(
                    () => undeclared.SaveChangesAsync(cancellation),
                    $"a save of {rows} rows with values to read back past an undeclared trigger"
                )
                .ConfigureAwait(false);
            Check.Equal(334, (refused.InnerException as DatabaseServerException)?.ErrorNumber, "the server's error");
            Check.True(
                refused.Message.Contains("HasTrigger(\"name\")", StringComparison.Ordinal),
                $"the failure names HasTrigger: {refused.Message}"
            );
        }
        Check.Equal(
            0L,
            await ScalarAsync(scope, "SELECT count(*) FROM [Audited] WHERE [Name] LIKE N'undeclared%'", cancellation)
                .ConfigureAwait(false),
            "rows the refused saves wrote"
        );
    }

    private static async Task PlainAsync(ServerScope scope, CancellationToken cancellation)
    {
        await using var context = new TriggerContext(scope.Options<TriggerContext>());
        Plain[] plain = [.. Enumerable.Range(1, 4).Select(i => new Plain { Id = i, Label = "a" })];
        context.Plain.AddRange(plain);
        Check.Equal(4, await context.SaveChangesAsync(cancellation).ConfigureAwait(false), "rows saved past a logging trigger");

        // The trigger runs, and writes its one row, also for an update that finds no row.
        await scope.ExecuteAsync("DELETE FROM [Plain] WHERE [Id] = 1", cancellation).ConfigureAwait(false);
        foreach (int changed in new[] { 1, 2 })
        {
            for (int i = 0; i < changed; i++)
                plain[i].Label = $"stale {changed}";
            DbUpdateConcurrencyException conflict = await Check
                .ThrowsAsync<DbUpdateConcurrencyException>(
                    () => context.SaveChangesAsync(cancellation),
                    $"a save of {changed} updates, one of a deleted row, whose trigger writes one row"
                )
                .ConfigureAwait(false);
            Check.True(ReferenceEquals(plain[0], conflict.Entries.Single().Entity), "the conflict names the deleted row");
        }
        context.Entry(plain[0]).State = EntityState.Detached;
        Check.Equal(1, await context.SaveChangesAsync(cancellation).ConfigureAwait(false), "the save without the deleted row");

        var fine = new Plain { Id = 10, Label = "b" };
        var clash = new Plain { Id = 3, Label = "b" };
        await using (var second = new TriggerContext(scope.Options<TriggerContext>()))
        {
            second.Plain.AddRange(fine, clash, new Plain { Id = 11, Label = "b" });
            DbUpdateException duplicate = await Check
                .ThrowsAsync<DbUpdateException>(() => second.SaveChangesAsync(cancellation), "a duplicate key inside a batch")
                .ConfigureAwait(false);
            Check.True(duplicate is not DbUpdateConcurrencyException, "a duplicate key is not reported as a conflict");
            Check.Equal(2627, (duplicate.InnerException as DatabaseServerException)?.ErrorNumber, "the duplicate key's error");
            Check.True(ReferenceEquals(clash, duplicate.Entries.Single().Entity), "the failure names the duplicate");
        }

        Check.Equal(
            3,
            await context
                .Plain.Where(p => p.Id > 0)
                .ExecuteUpdateAsync(set => set.SetProperty(p => p.Label, "bulk"), cancellation)
                .ConfigureAwait(false),
            "the bulk update's own count"
        );
        Check.Equal(
            0,
            await context.Plain.Where(p => p.Id > 100).ExecuteDeleteAsync(cancellation).ConfigureAwait(false),
            "a bulk delete of no row, whose trigger writes one"
        );
        Check.Equal(
            2,
            await context.Plain.Where(p => p.Id > 2).ExecuteDeleteAsync(cancellation).ConfigureAwait(false),
            "the bulk delete's own count"
        );
    }

    private static async Task DeclaredAsync(ServerScope scope, CancellationToken cancellation)
    {
        await using var context = new TriggerContext(scope.Options<TriggerContext>());
        var lone = new Audited { Name = "a" };
        context.Audited.Add(lone);
        Check.Equal(1, await context.SaveChangesAsync(cancellation).ConfigureAwait(false), "a lone insert past a trigger");
        await FinalAsync(scope, lone, 1, "after the insert", cancellation).ConfigureAwait(false);

        // Each update checks the rowversion the save before it read back, which the trigger moved after the statement.
        for (int save = 2; save <= 3; save++)
        {
            lone.Name = $"a{save}";
            Check.Equal(1, await context.SaveChangesAsync(cancellation).ConfigureAwait(false), $"save {save}");
            await FinalAsync(scope, lone, save, $"after save {save}", cancellation).ConfigureAwait(false);
        }

        Audited[] batch = [new() { Name = "b" }, new() { Name = "c" }];
        context.Audited.AddRange(batch);
        lone.Name = "a4";
        Check.Equal(3, await context.SaveChangesAsync(cancellation).ConfigureAwait(false), "an update and two inserts");
        await FinalAsync(scope, lone, 4, "in a batch", cancellation).ConfigureAwait(false);
        foreach (Audited inserted in batch)
            await FinalAsync(scope, inserted, 1, "inserted in a batch", cancellation).ConfigureAwait(false);

        await scope.ExecuteAsync($"DELETE FROM [Audited] WHERE [Id] = {batch[0].Id}", cancellation).ConfigureAwait(false);
        batch[0].Name = "gone";
        await Check
            .ThrowsAsync<DbUpdateConcurrencyException>(
                () => context.SaveChangesAsync(cancellation),
                "an update of a deleted row past a trigger"
            )
            .ConfigureAwait(false);
        context.Entry(batch[0]).State = EntityState.Detached;

        // The trigger leaves NULL where the property takes none: the read-back fails after the insert ran, and even a lone
        // insert leaves nothing behind.
        context.Audited.Add(new Audited { Name = "lost" });
        await Check
            .ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(cancellation), "a read-back the property refuses")
            .ConfigureAwait(false);
        Check.Equal(
            0L,
            await ScalarAsync(scope, "SELECT count(*) FROM [Audited] WHERE [Name] = N'lost'", cancellation).ConfigureAwait(false),
            "rows the failed save wrote"
        );
    }

    private static async Task FinalAsync(
        ServerScope scope,
        Audited entity,
        long revision,
        string when,
        CancellationToken cancellation
    )
    {
        IReadOnlyList<object?[]> row = await scope
            .ReadAsync($"SELECT [Name], [Revision], [Stamp] FROM [Audited] WHERE [Id] = {entity.Id}", cancellation)
            .ConfigureAwait(false);
        Check.Equal(1, row.Count, $"rows with the entity's key, {when}");
        Check.Equal(
            (entity.Name, revision, revision),
            ((string)row[0][0]!, (long)row[0][1]!, entity.Revision),
            $"the name and the trigger's revision, {when}"
        );
        Check.True(entity.Stamp.SequenceEqual((byte[])row[0][2]!), $"the entity holds the row's final rowversion, {when}");
    }

    // A8: an explicit identity value is stored as it is, the next generated key follows it, and a login that may not turn
    // IDENTITY_INSERT on gets the server's error with nothing written.
    public static async Task Sqlserver_identity_values(DatabaseServer server, CancellationToken cancellation)
    {
        foreach (bool binary in new[] { true, false })
        {
            await using ServerScope scope = binary
                ? await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false)
                : await SqlServerServerScope.OpenWithServerDefaultCollationAsync(server, cancellation).ConfigureAwait(false);
            await scope
                .ExecuteAsync("CREATE TABLE [Items] ([Id] int IDENTITY PRIMARY KEY, [Name] nvarchar(100))", cancellation)
                .ConfigureAwait(false);
            await using var context = new ScopeContext(scope.Options<ScopeContext>());

            var chosen = new ScopeItem { Id = 40, Name = "chosen" };
            context.Items.Add(chosen);
            Check.Equal(1, await context.SaveChangesAsync(cancellation).ConfigureAwait(false), "a lone explicit key");
            var generated = new ScopeItem { Name = "generated" };
            context.Items.Add(generated);
            await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
            Check.Equal((40, 41), (chosen.Id, generated.Id), "the explicit key, and the generated one after it");

            // One batch: the setting is on for the explicit insert alone, so the generated ones beside it still work.
            ScopeItem[] mixed = [new() { Name = "x" }, new() { Id = 90, Name = "y" }, new() { Name = "z" }];
            context.Items.AddRange(mixed);
            Check.Equal(3, await context.SaveChangesAsync(cancellation).ConfigureAwait(false), "explicit and generated keys");
            Check.Equal("42,90,91", string.Join(',', mixed.Select(item => item.Id)), "the keys of a mixed save");
            Check.Equal(
                "40:chosen 41:generated 42:x 90:y 91:z",
                string.Join(
                    ' ',
                    (
                        await scope
                            .ReadAsync("SELECT [Id], [Name] FROM [Items] ORDER BY [Id]", cancellation)
                            .ConfigureAwait(false)
                    ).Select(row => $"{row[0]}:{row[1]}")
                ),
                "the stored rows"
            );

            // The login owns its schema; a table that is dbo's takes its inserts and refuses its ALTER.
            string table = $"[{scope.Home}].[Items]";
            await AdministerAsync(
                    server,
                    scope,
                    cancellation,
                    $"ALTER AUTHORIZATION ON OBJECT::{table} TO [dbo]",
                    $"DENY ALTER ON OBJECT::{table} TO [{scope.Home}]"
                )
                .ConfigureAwait(false);
            foreach (int rows in new[] { 1, 2 })
            {
                await using var guest = new ScopeContext(scope.Options<ScopeContext>());
                guest.Items.AddRange(Enumerable.Range(200, rows).Select(id => new ScopeItem { Id = id, Name = "refused" }));
                DbUpdateException refused = await Check
                    .ThrowsAsync<DbUpdateException>(
                        () => guest.SaveChangesAsync(cancellation),
                        "an explicit key without the permission to ALTER the table"
                    )
                    .ConfigureAwait(false);
                Check.Equal(1088, (refused.InnerException as DatabaseServerException)?.ErrorNumber, "the server's error");
            }
            Check.Equal(
                5L,
                await ScalarAsync(scope, "SELECT count(*) FROM [Items]", cancellation).ConfigureAwait(false),
                "rows after the refused saves"
            );
            context.Items.Add(new ScopeItem { Name = "allowed" });
            Check.Equal(
                1,
                await context.SaveChangesAsync(cancellation).ConfigureAwait(false),
                "a generated key needs no ALTER permission"
            );
        }
    }

    // A7: a save the server ended before its commit, by a deadlock or by ending its session, is run again; a lone
    // statement whose session ended may have committed, so it is not.
    public static async Task Sqlserver_saving_retries(DatabaseServer server, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync("CREATE TABLE [Plain] ([Id] int PRIMARY KEY, [Label] nvarchar(50) NOT NULL)", cancellation)
            .ConfigureAwait(false);
        await scope.ExecuteAsync("INSERT INTO [Plain] VALUES (1, N'a'), (2, N'b')", cancellation).ConfigureAwait(false);

        foreach (bool kill in new[] { false, true })
        {
            await BlockedSaveAsync(
                    kill ? "killed" : "deadlocked",
                    [1, 2],
                    async (holder, session) =>
                    {
                        if (kill)
                        {
                            await AdministerAsync(server, scope, cancellation, $"KILL {session}").ConfigureAwait(false);
                            return;
                        }
                        await holder
                            .CreateCommand("UPDATE [Plain] SET [Label] = N'held' WHERE [Id] = 1")
                            .ExecuteAsync(cancellation)
                            .ConfigureAwait(false);
                    },
                    async (save, _) =>
                        Check.Equal(2, await save.ConfigureAwait(false), $"rows the replayed save wrote (killed: {kill})")
                )
                .ConfigureAwait(false);
            IReadOnlyList<object?[]> rows = await scope
                .ReadAsync("SELECT [Label] FROM [Plain] ORDER BY [Id]", cancellation)
                .ConfigureAwait(false);
            string label = kill ? "killed" : "deadlocked";
            Check.Equal($"{label},{label}", string.Join(',', rows.Select(row => row[0])), "the stored rows");
        }

        await BlockedSaveAsync(
                "alone",
                [2],
                (_, session) => AdministerAsync(server, scope, cancellation, $"KILL {session}"),
                async (save, context) =>
                {
                    DbUpdateException lost = await Check
                        .ThrowsAsync<DbUpdateException>(() => save, "a lone statement whose session ended")
                        .ConfigureAwait(false);
                    Check.Equal((true, false), (lost.OutcomeUnknown, lost.IsTransient), "OutcomeUnknown and IsTransient");
                    Check.Equal(
                        EntityState.Modified,
                        context.Entry((await context.Plain.FindAsync([2], cancellation).ConfigureAwait(false))!).State,
                        "the entry of the lost save"
                    );
                }
            )
            .ConfigureAwait(false);

        await CountingTriggerAsync().ConfigureAwait(false);
        await RawTextAsync().ConfigureAwait(false);

        // A trigger that sends a row count before its error: the driver cannot tell what of the lone statement stands, so
        // even an error that is transient by itself, the lock timeout, is not retried. The sequence counts the runs.
        async Task CountingTriggerAsync()
        {
            foreach (
                string statement in (string[])
                    [
                        "CREATE TABLE [Log] ([Id] int IDENTITY PRIMARY KEY, [Text] nvarchar(50) NOT NULL)",
                        "CREATE SEQUENCE [runs] AS bigint START WITH 1",
                        "CREATE TRIGGER [plain_counted] ON [Plain] AFTER INSERT AS BEGIN DECLARE @run bigint = NEXT VALUE FOR [runs]; "
                            + "INSERT INTO [Log] ([Text]) VALUES (N'counted'); SET LOCK_TIMEOUT 0; "
                            + "SET @run = (SELECT count(*) FROM [Plain] WITH (READCOMMITTEDLOCK) WHERE [Id] = 2); END",
                    ]
            )
                await scope.ExecuteAsync(statement, cancellation).ConfigureAwait(false);
            await using var context = new TriggerContext(
                scope.Options<TriggerContext>(builder => builder.EnableRetryOnFailure(3))
            );
            DatabaseConnection holder = await scope.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
            await using (holder.ConfigureAwait(false))
            {
                DatabaseTransaction held = await holder
                    .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellation)
                    .ConfigureAwait(false);
                await using (held.ConfigureAwait(false))
                {
                    await holder
                        .CreateCommand("UPDATE [Plain] SET [Label] = N'held' WHERE [Id] = 2")
                        .ExecuteAsync(cancellation)
                        .ConfigureAwait(false);
                    context.Plain.Add(new Plain { Id = 50, Label = "counted" });
                    DbUpdateException lost = await Check
                        .ThrowsAsync<DbUpdateException>(
                            () => context.SaveChangesAsync(cancellation),
                            "a lone insert whose trigger counts a row and then fails"
                        )
                        .ConfigureAwait(false);
                    Check.Equal(
                        (1222, true, false),
                        ((lost.InnerException as DatabaseServerException)?.ErrorNumber, lost.OutcomeUnknown, lost.IsTransient),
                        "the save's error, OutcomeUnknown and IsTransient"
                    );
                }
            }
            Check.Equal(
                2L,
                await ScalarAsync(scope, "SELECT NEXT VALUE FOR [runs]", cancellation).ConfigureAwait(false),
                "the sequence after one run of the trigger"
            );
            Check.Equal(
                0L,
                await ScalarAsync(scope, "SELECT count(*) FROM [Plain] WHERE [Id] = 50", cancellation).ConfigureAwait(false),
                "rows the failed save left"
            );
            await scope.ExecuteAsync("DROP TRIGGER [plain_counted]", cancellation).ConfigureAwait(false);
        }

        // NOCOUNT hides from the driver that a statement of the text finished, so only the rollback of all of it makes the
        // replay safe.
        async Task RawTextAsync()
        {
            SqlServerSourceOptions options = SqlServerServers.Options(server, "admin");
            options.InitialCatalog = scope.DatabaseName;
            options.CommandTimeout = TimeSpan.FromSeconds(2);
            await using var impatient = new SqlServerSource(options);
            string table = $"[{scope.Home}].[Plain]";
            var log = new QsLog();
            await using var context = new TriggerContext(
                new DbContextOptionsBuilder<TriggerContext>()
                    .UseSqlServer(impatient)
                    .EnableRetryOnFailure(3)
                    .UseLogger(log)
                    .Options
            );

            DatabaseConnection holder = await scope.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
            await using (holder.ConfigureAwait(false))
            {
                DatabaseTransaction held = await holder
                    .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellation)
                    .ConfigureAwait(false);
                await using (held.ConfigureAwait(false))
                {
                    await holder
                        .CreateCommand("UPDATE [Plain] SET [Label] = N'held' WHERE [Id] = 2")
                        .ExecuteAsync(cancellation)
                        .ConfigureAwait(false);
                    await LostQueryAsync(40, sql => context.Database.SqlQueryRaw<int>(sql, 40).ToListAsync(cancellation))
                        .ConfigureAwait(false);
                    await LostQueryAsync(
                            41,
                            async sql =>
                            {
                                IAsyncEnumerable<int> stream = context.Database.SqlQueryRaw<int>(sql, 41).AsAsyncEnumerable();
                                await foreach (int _ in stream.WithCancellation(cancellation).ConfigureAwait(false)) { }
                            }
                        )
                        .ConfigureAwait(false);
                    Task<int> text = context.Database.ExecuteSqlRawAsync(
                        $"SET NOCOUNT ON; INSERT INTO {table} VALUES ({{0}}, N'once'); SET LOCK_TIMEOUT 0; "
                            + $"UPDATE {table} SET [Label] = N'raw' WHERE [Id] = 2",
                        [30],
                        cancellation
                    );
                    while (!text.IsCompleted && !Retried())
                        await Task.Delay(10, cancellation).ConfigureAwait(false);
                    await held.RollbackAsync(cancellation).ConfigureAwait(false);
                    await text.ConfigureAwait(false);
                }
            }
            Check.True(Retried(), "the text's lock timeout is retried");
            Check.Equal(
                "once,raw",
                string.Join(
                    ',',
                    (
                        await scope
                            .ReadAsync("SELECT [Label] FROM [Plain] WHERE [Id] IN (2, 30) ORDER BY [Id] DESC", cancellation)
                            .ConfigureAwait(false)
                    ).Select(row => row[0])
                ),
                "the rows of the replayed text"
            );

            DatabaseTimeoutException timeout = await Check
                .ThrowsAsync<DatabaseTimeoutException>(
                    () =>
                        context.Database.ExecuteSqlRawAsync(
                            $"SET NOCOUNT ON; INSERT INTO {table} VALUES ({{0}}, N'never'); WAITFOR DELAY '00:00:30'",
                            [31],
                            cancellation
                        ),
                    "a text that runs past the command timeout"
                )
                .ConfigureAwait(false);
            Check.True(!timeout.OutcomeUnknown, "a text stopped by the timeout reports that nothing was written");
            DatabaseTimeoutException slow = await Check
                .ThrowsAsync<DatabaseTimeoutException>(
                    () =>
                        context
                            .Database.SqlQueryRaw<int>("WAITFOR DELAY '00:00:30'; SELECT {0} AS [Value]", 1)
                            .ToListAsync(cancellation),
                    "a raw query that runs past the command timeout"
                )
                .ConfigureAwait(false);
            Check.True(
                slow.OutcomeUnknown && slow.Message.Contains("if anything, stands", StringComparison.Ordinal),
                $"a raw query stopped by the timeout says it may have written: {slow.Message}"
            );
            Check.Equal(
                0L,
                await ScalarAsync(scope, "SELECT count(*) FROM [Plain] WHERE [Id] = 31", cancellation).ConfigureAwait(false),
                "rows of the text that timed out"
            );

            // A query runs in no transaction, so the part that committed stays: its failure is reported as unknown, and the
            // text is not sent again.
            async Task LostQueryAsync(int id, Func<string, Task> read)
            {
                DatabaseServerException lost = await Check
                    .ThrowsAsync<DatabaseServerException>(
                        () =>
                            read(
                                $"SET NOCOUNT ON; INSERT INTO {table} VALUES ({{0}}, N'query'); SET LOCK_TIMEOUT 0; "
                                    + $"UPDATE {table} SET [Label] = N'raw' WHERE [Id] = 2; SELECT 1 AS [Value]"
                            ),
                        "a raw query whose second statement meets a lock"
                    )
                    .ConfigureAwait(false);
                Check.Equal(
                    (1222, true, false),
                    (lost.ErrorNumber, lost.OutcomeUnknown, lost.IsTransient),
                    "the query's failure"
                );
                Check.True(!Retried(), "a raw query that may have written is not retried");
                Check.Equal(
                    "query",
                    (
                        await scope
                            .ReadAsync(
                                string.Create(CultureInfo.InvariantCulture, $"SELECT [Label] FROM [Plain] WHERE [Id] = {id}"),
                                cancellation
                            )
                            .ConfigureAwait(false)
                    ).Single()[0],
                    "the part that committed"
                );
            }

            bool Retried() =>
                log.Lines(Logging.LogLevel.Warning).Any(line => line.StartsWith("Retry 1 of 3", StringComparison.Ordinal));
        }

        // Holds row 2, waits until the save of `ids` is blocked on it, ends the save's attempt, lets go and judges.
        async Task BlockedSaveAsync(
            string label,
            int[] ids,
            Func<DatabaseConnection, long, Task> endAttempt,
            Func<Task<int>, TriggerContext, Task> judge
        )
        {
            var log = new QsLog();
            await using var context = new TriggerContext(
                scope.Options<TriggerContext>(builder => builder.EnableRetryOnFailure(3).UseLogger(log))
            );
            foreach (Plain row in await context.Plain.ToListAsync(cancellation).ConfigureAwait(false))
            {
                if (ids.Contains(row.Id))
                    row.Label = label;
            }
            DatabaseConnection holder = await scope.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
            await using (holder.ConfigureAwait(false))
            {
                await holder.CreateCommand("SET DEADLOCK_PRIORITY HIGH").ExecuteAsync(cancellation).ConfigureAwait(false);
                DatabaseTransaction held = await holder
                    .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellation)
                    .ConfigureAwait(false);
                await using (held.ConfigureAwait(false))
                {
                    await holder
                        .CreateCommand("UPDATE [Plain] SET [Label] = N'held' WHERE [Id] = 2")
                        .ExecuteAsync(cancellation)
                        .ConfigureAwait(false);
                    Task<int> save = context.SaveChangesAsync(cancellation);
                    long session = await BlockedSessionAsync(scope, save, cancellation).ConfigureAwait(false);
                    await endAttempt(holder, session).ConfigureAwait(false);
                    await held.RollbackAsync(cancellation).ConfigureAwait(false);
                    await judge(save, context).ConfigureAwait(false);
                }
            }
            Check.Equal(
                ids.Length == 2,
                log.Lines(Logging.LogLevel.Warning).Any(line => line.StartsWith("Retry 1 of 3", StringComparison.Ordinal)),
                $"a retry is logged ({label})"
            );
        }
    }

    // The session of the scope's login that waits on another's lock.
    private static async Task<long> BlockedSessionAsync(ServerScope scope, Task save, CancellationToken cancellation)
    {
        string blocked =
            "SELECT CAST(r.session_id AS bigint) FROM sys.dm_exec_requests r JOIN sys.dm_exec_sessions s "
            + $"ON s.session_id = r.session_id WHERE s.login_name = N'{scope.Home}' AND r.blocking_session_id <> 0";
        for (int poll = 0; poll < 600; poll++)
        {
            IReadOnlyList<object?[]> waiting = await scope.ReadAsync(blocked, cancellation).ConfigureAwait(false);
            if (waiting.Count > 0)
                return (long)waiting[0][0]!;
            Check.True(!save.IsCompleted, "the save waits on the holder's lock");
            await Task.Delay(50, cancellation).ConfigureAwait(false);
        }
        throw new BehaviourFailedException("the save never blocked on the holder's lock");
    }

    internal static async Task AdministerAsync(
        DatabaseServer server,
        ServerScope scope,
        CancellationToken cancellation,
        params string[] statements
    )
    {
        SqlServerSourceOptions options = SqlServerServers.Options(server, "admin");
        options.InitialCatalog = scope.DatabaseName;
        options.Pooling = false;
        await using var admin = new SqlServerSource(options);
        DatabaseConnection connection = await admin.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            foreach (string statement in statements)
                await connection.CreateCommand(statement).ExecuteAsync(cancellation).ConfigureAwait(false);
        }
    }

    private static async Task<long> ScalarAsync(ServerScope scope, string sql, CancellationToken cancellation) =>
        (long)(await scope.ReadAsync(sql, cancellation).ConfigureAwait(false))[0][0]!;

    public sealed class Plain
    {
        public int Id { get; set; }

        public string Label { get; set; } = "";
    }

    public sealed class Audited
    {
        public int Id { get; set; }

        public string Name { get; set; } = "";

        public long Revision { get; set; }

        public byte[] Stamp { get; set; } = [];
    }

    public sealed class TriggerContext(DbContextOptions<TriggerContext> options) : DbContext(options)
    {
        public DbSet<Plain> Plain => Set<Plain>();

        public DbSet<Audited> Audited => Set<Audited>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            ArgumentNullException.ThrowIfNull(modelBuilder);
            // Plain's trigger is not declared: its saves read nothing back, so they need no declaration.
            modelBuilder.Entity<Plain>(plain => plain.Property(p => p.Id).ValueGeneratedNever());
            modelBuilder.Entity<Audited>(audited =>
            {
                audited.ToTable(table => table.HasTrigger("audited_revision"));
                audited.Property(a => a.Revision).ValueGeneratedOnAddOrUpdate();
                audited.Property(a => a.Stamp).IsRowVersion();
            });
        }
    }

    public sealed class UndeclaredContext(DbContextOptions<UndeclaredContext> options) : DbContext(options)
    {
        public DbSet<Audited> Audited => Set<Audited>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            ArgumentNullException.ThrowIfNull(modelBuilder);
            modelBuilder.Entity<Audited>(audited =>
            {
                audited.Property(a => a.Revision).ValueGeneratedOnAddOrUpdate();
                audited.Property(a => a.Stamp).IsRowVersion();
            });
        }
    }
}
#endif

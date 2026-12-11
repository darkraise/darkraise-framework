#if DATA_DRIVER_MYSQL
using System.Globalization;
using System.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Data.Testing.Behaviour.Orm;
using Darkraise.Logging;
using static Darkraise.Data.Testing.Behaviour.MySql.RowVersions;

namespace Darkraise.Data.Testing.Behaviour.MySql;

// Saving on MySQL alone: the read-back select spec §3.6 pairs with a statement when the database has no RETURNING.
public static class Saving
{
    // A14: the table lacks a column the model reads back, so the insert's read-back select fails; the insert ran in the
    // save's own transaction, which rolls back, so no row is committed.
    public static async Task Mysql_saving_failed_read_back_commits_nothing(DatabaseServer server, CancellationToken cancellation)
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                "CREATE TABLE `Note` (`Id` int AUTO_INCREMENT PRIMARY KEY, `Body` longtext NOT NULL, `Topic` longtext NOT NULL)",
                cancellation
            )
            .ConfigureAwait(false);
        await using var context = new SavingContext(scope.Options<SavingContext>());
        var note = new Note { Body = "a" };
        context.Note.Add(note);

        DbUpdateException failure = await Check
            .ThrowsAsync<DbUpdateException>(
                () => context.SaveChangesAsync(cancellation),
                "a read-back select of a missing column"
            )
            .ConfigureAwait(false);
        Check.True(failure.Entries.Any(e => ReferenceEquals(e.Entity, note)), "the failure names the insert's entry");
        Check.Equal(0, note.Id, "no key reaches the entity");
        IReadOnlyList<object?[]> rows = await scope.ReadAsync("SELECT count(*) FROM `Note`", cancellation).ConfigureAwait(false);
        Check.Equal(0L, (long)rows[0][0]!, "rows committed");
    }

    // A17: a save outside a user transaction that InnoDB picks as a deadlock's victim is replayed by the retrying
    // strategy; its row-versioned entities end one version above their originals, bumped once for the save that
    // committed.
    public static async Task Mysql_saving_retried_deadlock(DatabaseServer server, CancellationToken cancellation)
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                "CREATE TABLE `Ticket` (`Id` int NOT NULL PRIMARY KEY, `Title` longtext NOT NULL, "
                    + "`Version` int unsigned NOT NULL DEFAULT 0)",
                cancellation
            )
            .ConfigureAwait(false);
        await scope.ExecuteAsync("CREATE TABLE `Filler` (`Id` int NOT NULL PRIMARY KEY)", cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync("INSERT INTO `Ticket` (`Id`, `Title`) VALUES (1, 'a'), (2, 'b')", cancellation)
            .ConfigureAwait(false);
        var log = new LineLogger();
        await using var context = new TicketContext(
            scope.Options<TicketContext>(builder => builder.EnableRetryOnFailure(3).UseLogger(log))
        );
        Ticket first = await TicketAsync(context, 1, cancellation).ConfigureAwait(false);
        Ticket second = await TicketAsync(context, 2, cancellation).ConfigureAwait(false);

        DatabaseConnection other = await scope.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (other.ConfigureAwait(false))
        {
            DatabaseTransaction holder = await other
                .BeginTransactionAsync(IsolationLevel.Unspecified, cancellation)
                .ConfigureAwait(false);
            await using (holder.ConfigureAwait(false))
            {
                // The holder writes 41 rows, so InnoDB rolls back the save's lighter transaction.
                DatabaseBatch heavy = other.CreateBatch();
                for (int i = 0; i < 40; i++)
                    heavy.Add("INSERT INTO `Filler` (`Id`) VALUES (?)").Add(1000 + i);
                heavy.Add("UPDATE `Ticket` SET `Title` = 'held' WHERE `Id` = 2");
                await heavy.ExecuteAsync(cancellation).ConfigureAwait(false);

                // Updates in tracking order: the save locks ticket 1, then waits for ticket 2.
                first.Title = "a2";
                second.Title = "b2";
                Task<int> save = context.SaveChangesAsync(cancellation);
                // The save waits on ticket 2 once an UPDATE of the scope's database has run for a second: an unblocked
                // one ends at once. A user without PROCESS sees its own sessions in PROCESSLIST.
                string blocked =
                    $"SELECT count(*) FROM information_schema.PROCESSLIST WHERE DB = '{scope.DatabaseName}' "
                    + "AND COMMAND <> 'Sleep' AND ID <> CONNECTION_ID() AND INFO LIKE 'UPDATE %' AND TIME >= 1";
                for (int poll = 0; ; poll++)
                {
                    IReadOnlyList<object?[]> waiting = await scope.ReadAsync(blocked, cancellation).ConfigureAwait(false);
                    if (Convert.ToInt64(waiting[0][0], CultureInfo.InvariantCulture) > 0)
                        break;
                    Check.True(poll < 600 && !save.IsCompleted, "the save waits on the holder's lock of ticket 2");
                    await Task.Delay(50, cancellation).ConfigureAwait(false);
                }
                await other
                    .CreateCommand("UPDATE `Ticket` SET `Title` = 'held' WHERE `Id` = 1")
                    .ExecuteAsync(cancellation)
                    .ConfigureAwait(false);
                await holder.RollbackAsync(cancellation).ConfigureAwait(false);

                Check.Equal(2, await save.ConfigureAwait(false), "rows the replayed save wrote");
            }
        }

        Check.True(
            log.Lines.Any(line => line.StartsWith("Retry 1 of 3", StringComparison.Ordinal)),
            "the deadlocked save was retried"
        );
        Check.Equal((1u, 1u), (first.Version, second.Version), "the tracked versions, one above the originals");
        IReadOnlyList<object?[]> rows = await scope
            .ReadAsync("SELECT `Title`, `Version` FROM `Ticket` ORDER BY `Id`", cancellation)
            .ConfigureAwait(false);
        Check.Equal(
            "a2:1,b2:1",
            string.Join(",", rows.Select(row => $"{row[0]}:{row[1]}")),
            "the stored rows after the replayed save"
        );
    }

    // A38: a failed save's exception and log carry a parameter value only with sensitive logging on; a session the
    // server ended inside a context transaction disposes without throwing, and the log shows no ROLLBACK, none being sent.
    public static async Task Mysql_saving_sensitive_logging(DatabaseServer server, CancellationToken cancellation)
    {
        const string Secret = "secret-7f3a";
        await using var scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync("CREATE TABLE `Coded` (`Id` int PRIMARY KEY, `Code` varchar(255) NOT NULL UNIQUE)", cancellation)
            .ConfigureAwait(false);
        // The clashing value is the secret, so MySQL's own 1062 message ("Duplicate entry '<value>' ...") would carry it.
        await scope.ExecuteAsync($"INSERT INTO `Coded` VALUES (1, '{Secret}')", cancellation).ConfigureAwait(false);

        foreach (bool sensitive in new[] { false, true })
        {
            var log = new LineLogger();
            await using var context = new SavingContext(
                scope.Options<SavingContext>(builder => builder.UseLogger(log).EnableSensitiveDataLogging(sensitive))
            );
            context.Coded.Add(new Coded { Id = 2, Code = Secret });
            DbUpdateException failure = await Check
                .ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(cancellation), "a save with a unique violation")
                .ConfigureAwait(false);
            string logged = string.Join("\n", log.Lines);
            if (sensitive)
            {
                Check.True(
                    logged.Contains(Secret, StringComparison.Ordinal),
                    "the log carries the value with sensitive logging on"
                );
            }
            else
            {
                Check.True(!failure.ToString().Contains(Secret, StringComparison.Ordinal), "the exception carries no value");
                Check.True(!logged.Contains(Secret, StringComparison.Ordinal), "the log carries no value");
            }
        }

        // One pooled connection, so the context's session is the one whose id is read here.
        var single = (MySqlSource)scope.CreateSource(settings => settings.MaximumPoolSize = 1);
        long session;
        DatabaseConnection probe = await single.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (probe.ConfigureAwait(false))
        {
            RowReader reader = await probe
                .CreateCommand("SELECT CONNECTION_ID()")
                .ExecuteReaderAsync(cancellation)
                .ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), "CONNECTION_ID() returns a row");
                session = reader.GetInt64(0);
            }
        }
        var ended = new LineLogger();
        await using (
            var context = new SavingContext(
                new DbContextOptionsBuilder<SavingContext>().UseMySql(single).UseLogger(ended).Options
            )
        )
        {
            IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                context.Coded.Add(new Coded { Id = 10, Code = "ten" });
                Check.Equal(1, await context.SaveChangesAsync(cancellation).ConfigureAwait(false), "the save in the transaction");
                await scope.ExecuteAsync($"KILL {session}", cancellation).ConfigureAwait(false);
                await Check
                    .ThrowsAsync<DatabaseException>(
                        () => context.Coded.AsNoTracking().ToListAsync(cancellation),
                        "a query on the session the server ended"
                    )
                    .ConfigureAwait(false);
            }
        }
        Check.True(
            !ended.Lines.Any(line => line.EndsWith(": ROLLBACK", StringComparison.Ordinal)),
            "the log shows no ROLLBACK for the ended session"
        );
        IReadOnlyList<object?[]> rows = await scope
            .ReadAsync("SELECT count(*) FROM `Coded` WHERE `Id` = 10", cancellation)
            .ConfigureAwait(false);
        Check.Equal(0L, (long)rows[0][0]!, "the ended session's row is not committed");
    }

    private static async Task<Ticket> TicketAsync(TicketContext context, int id, CancellationToken cancellation) =>
        await context.Ticket.FindAsync([id], cancellation).ConfigureAwait(false)
        ?? throw new BehaviourFailedException($"ticket {id} is not found");

    private sealed class LineLogger : ISimpleLogger
    {
        private readonly List<string> lines = [];

        public string[] Lines
        {
            get
            {
                lock (lines)
                    return [.. lines];
            }
        }

        public string CategoryName => "mysql-saving";

        public bool IsEnabled(LogLevel level) => true;

        public void Log(LogLevel level, string message, Exception? exception = null)
        {
            lock (lines)
                lines.Add(message);
        }

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) => Log(level, message, exception);

        public void Log(LogEvent logEvent) => Log(logEvent.Level, logEvent.RenderedMessage, logEvent.Exception);
    }
}
#endif

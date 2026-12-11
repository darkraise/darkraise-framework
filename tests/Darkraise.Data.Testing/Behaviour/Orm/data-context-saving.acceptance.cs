#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL
using System.Data;
using System.Diagnostics;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using static Darkraise.Data.Testing.Behaviour.Orm.SavingFailures;

namespace Darkraise.Data.Testing.Behaviour.Orm;

// Acceptance tests of the data-context-saving spec that need a server and no PostgreSQL feature, over the neutral
// saving entities; the others stay in Behaviour/Postgres under the same class name.
public static class ContextSavingServerAcceptance
{
    private static string CodedTable(ServerScope scope) =>
        scope.Ddl(
            "CREATE TABLE \"Coded\" (\"Id\" int PRIMARY KEY, \"Code\" text NOT NULL UNIQUE)",
            "CREATE TABLE `Coded` (`Id` int PRIMARY KEY, `Code` varchar(255) NOT NULL UNIQUE)"
        );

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
                    .CreateCommand($"SELECT {Q(scope, "Id")} FROM {Q(scope, "Coded")} WHERE {Q(scope, "Id")} = 1 FOR UPDATE")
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
                    "CREATE TABLE `Notes` (`Id` int AUTO_INCREMENT PRIMARY KEY, `Body` longtext NOT NULL)"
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
}
#endif

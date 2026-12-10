#if DATA_DRIVER_POSTGRES
using System.Diagnostics;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Testing.Behaviour.Orm;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

// Saves the server refuses or blocks: each failed save leaves the server and the tracker as they were.
public static class SavingFailures
{
    public static async Task Zero_row_update_commits_nothing(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync($"CREATE TABLE {scope.Schema}.\"Coded\" (\"Id\" int PRIMARY KEY, \"Code\" text NOT NULL)", cancellation)
            .ConfigureAwait(false);
        await using var context = new SavingContext(scope.Options<SavingContext>());

        var gone = new Coded { Id = 1, Code = "a" };
        context.Coded.Add(gone);
        await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
        await scope.ExecuteAsync("DELETE FROM \"Coded\" WHERE \"Id\" = 1", cancellation).ConfigureAwait(false);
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
            await ScalarAsync(scope, "SELECT count(*) FROM \"Coded\"", r => r.GetInt64(0), cancellation).ConfigureAwait(false),
            "rows on the server after the failed save"
        );
    }

    public static async Task Unique_violation_commits_nothing(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE TABLE {scope.Schema}.\"Tag\" (\"Id\" uuid PRIMARY KEY, \"Name\" text NOT NULL UNIQUE)",
                cancellation
            )
            .ConfigureAwait(false);
        await scope
            .ExecuteAsync("INSERT INTO \"Tag\" VALUES ('00000000-0000-0000-0000-000000000001', 'taken')", cancellation)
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
        Check.True(failure.InnerException is DatabaseServerException, "the inner exception is the server's");
        Check.Equal("23505", ((DatabaseServerException)failure.InnerException!).SqlState, "the inner SQLSTATE");
        Check.True(tags.All(t => context.Entry(t).State == EntityState.Added), "every entry stays Added");
        Check.Equal(
            1L,
            await ScalarAsync(scope, "SELECT count(*) FROM \"Tag\"", r => r.GetInt64(0), cancellation).ConfigureAwait(false),
            "rows on the server after the failed save (the taken row only)"
        );

        tags[1].Name = "b";
        Check.Equal(3, await context.SaveChangesAsync(cancellation).ConfigureAwait(false), "the corrected save");
        Check.True(keys.SequenceEqual(tags.Select(t => t.Id)), "the keys are unchanged by the failure and the retry");
        string stored = await ScalarAsync(
                scope,
                "SELECT string_agg(\"Name\", ',' ORDER BY \"Name\") FROM \"Tag\" WHERE \"Name\" <> 'taken'",
                r => r.GetString(0),
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal("a,b,c", stored, "the server holds the three tags");
        Check.Equal(
            3L,
            await ScalarAsync(
                    scope,
                    $"SELECT count(*) FROM \"Tag\" WHERE \"Id\" IN ('{keys[0]}', '{keys[1]}', '{keys[2]}')",
                    r => r.GetInt64(0),
                    cancellation
                )
                .ConfigureAwait(false),
            "the server holds the tags under their assigned keys"
        );
    }

    public static async Task Deferred_constraint_fails_a_lone_save(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        string schema = scope.Schema;
        await scope
            .ExecuteAsync(
                $"CREATE TABLE {schema}.\"Coded\" (\"Id\" int PRIMARY KEY, \"Code\" text NOT NULL, "
                    + "CONSTRAINT drt_code UNIQUE (\"Code\") DEFERRABLE INITIALLY DEFERRED)",
                cancellation
            )
            .ConfigureAwait(false);
        await scope.ExecuteAsync("INSERT INTO \"Coded\" VALUES (1, 'x')", cancellation).ConfigureAwait(false);

        await using (var context = new SavingContext(scope.Options<SavingContext>()))
        {
            var clash = new Coded { Id = 2, Code = "x" };
            context.Coded.Add(clash);
            DbUpdateException failure = await Check
                .ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(cancellation), "the deferred unique violation")
                .ConfigureAwait(false);
            Check.True(failure is not DbUpdateConcurrencyException, "a deferred violation is not a concurrency failure");
            Check.True(
                failure.Entries.Count == 1 && ReferenceEquals(clash, failure.Entries[0].Entity),
                "the failure names the save's entry"
            );
            Check.Equal(EntityState.Added, context.Entry(clash).State, "the entry stays Added");
        }
        Check.Equal(
            1L,
            await ScalarAsync(scope, "SELECT count(*) FROM \"Coded\"", r => r.GetInt64(0), cancellation).ConfigureAwait(false),
            "rows on the server after the deferred violation"
        );

        await scope
            .ExecuteAsync(
                $"CREATE FUNCTION {schema}.drt_skip() RETURNS trigger LANGUAGE plpgsql AS 'BEGIN RETURN NULL; END'",
                cancellation
            )
            .ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE TRIGGER drt_skip BEFORE INSERT ON {schema}.\"Coded\" FOR EACH ROW EXECUTE FUNCTION {schema}.drt_skip()",
                cancellation
            )
            .ConfigureAwait(false);
        await using (var context = new SavingContext(scope.Options<SavingContext>()))
        {
            var skipped = new Coded { Id = 3, Code = "y" };
            context.Coded.Add(skipped);
            DbUpdateConcurrencyException failure = await Check
                .ThrowsAsync<DbUpdateConcurrencyException>(
                    () => context.SaveChangesAsync(cancellation),
                    "an insert the trigger skips"
                )
                .ConfigureAwait(false);
            Check.True(
                failure.Entries.Count == 1 && ReferenceEquals(skipped, failure.Entries[0].Entity),
                "the failure names the skipped insert"
            );
            Check.Equal(EntityState.Added, context.Entry(skipped).State, "the skipped entry stays Added");
        }
    }

    public static async Task Cancel_a_lock_blocked_update(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE TABLE {scope.Schema}.\"Note\" (\"Id\" serial PRIMARY KEY, \"Body\" text NOT NULL, "
                    + "\"Topic\" text NOT NULL, \"Created\" timestamptz NOT NULL DEFAULT now())",
                cancellation
            )
            .ConfigureAwait(false);
        await scope
            .ExecuteAsync("INSERT INTO \"Note\" (\"Id\", \"Body\", \"Topic\") VALUES (1, 'old', 't')", cancellation)
            .ConfigureAwait(false);
        await using var context = new SavingContext(scope.Options<SavingContext>());
        Note? note = await context.Note.FindAsync([1], cancellation).ConfigureAwait(false);
        Check.True(note is not null, "the row is found");
        note!.Body = "new";

        DatabaseConnection locker = await scope.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (locker.ConfigureAwait(false))
        {
            DatabaseTransaction locking = await locker
                .BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, cancellation)
                .ConfigureAwait(false);
            await using (locking.ConfigureAwait(false))
            {
                await locker
                    .CreateCommand("SELECT \"Id\" FROM \"Note\" WHERE \"Id\" = 1 FOR UPDATE")
                    .ExecuteAsync(cancellation)
                    .ConfigureAwait(false);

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
        string body = await ScalarAsync(
                scope,
                "SELECT \"Body\" FROM \"Note\" WHERE \"Id\" = 1",
                r => r.GetString(0),
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal("old", body, "the server row after the cancelled save");
    }

    internal static async Task<T> ScalarAsync<T>(
        SchemaScope scope,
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
}
#endif

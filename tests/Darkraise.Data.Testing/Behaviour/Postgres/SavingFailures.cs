#if DATA_DRIVER_POSTGRES
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Testing.Behaviour.Orm;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

// Saves the server refuses or blocks: each failed save leaves the server and the tracker as they were.
public static class SavingFailures
{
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

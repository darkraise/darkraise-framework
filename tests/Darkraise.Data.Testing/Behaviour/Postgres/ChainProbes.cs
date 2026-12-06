#if DATA_DRIVER_POSTGRES
using System.Data;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

// What a PostgreSQL WITH chain of data-modifying members does, which chained saves rely on (spec §5): the members share
// one snapshot, a unique release and take in one statement succeed or fail by the order the members run, a suppressed
// insert counts 0, and a chain inside BEGIN rolls back whole.
// Each probe runs in a transaction it rolls back.
public static class ChainProbes
{
    public static async Task UpdateOfRowInsertedInSameStatement(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync($"CREATE TABLE {scope.Schema}.\"P\" (\"Id\" serial PRIMARY KEY, \"V\" int NOT NULL)", cancellation)
            .ConfigureAwait(false);

        long updated = await InRolledBackTransactionAsync(
                scope,
                async connection =>
                    await ReadInt64Async(
                            connection,
                            """
                            WITH "c0" AS (INSERT INTO "P" ("V") VALUES (1) RETURNING "Id"),
                                 "c1" AS (UPDATE "P" SET "V" = 2 WHERE "Id" = (SELECT "Id" FROM "c0") RETURNING 1)
                            SELECT (SELECT count(*) FROM "c1")
                            """,
                            0,
                            cancellation
                        )
                        .ConfigureAwait(false),
                cancellation
            )
            .ConfigureAwait(false);

        Check.Equal(0L, updated, "an update of the row the same statement inserts sees no row");
    }

    public static async Task UniqueReleaseAndTakeInOneStatement(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE TABLE {scope.Schema}.\"U\" (\"Id\" int PRIMARY KEY, \"Code\" text NOT NULL UNIQUE)",
                cancellation
            )
            .ConfigureAwait(false);
        await scope.ExecuteAsync("INSERT INTO \"U\" VALUES (1, 'a')", cancellation).ConfigureAwait(false);

        const string Members = """
            WITH "c0" AS (UPDATE "U" SET "Code" = 'b' WHERE "Id" = 1 RETURNING 1),
                 "c1" AS (INSERT INTO "U" VALUES (2, 'a') RETURNING 1)
            """;
        long released = await InRolledBackTransactionAsync(
                scope,
                connection =>
                    ReadInt64Async(
                        connection,
                        Members + " SELECT (SELECT count(*) FROM \"c0\") + (SELECT count(*) FROM \"c1\")",
                        0,
                        cancellation
                    ),
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal(2L, released, "the release read first");

        DatabaseServerException failure = await Check
            .ThrowsAsync<DatabaseServerException>(
                () =>
                    InRolledBackTransactionAsync(
                        scope,
                        connection =>
                            ReadInt64Async(
                                connection,
                                Members + " SELECT (SELECT count(*) FROM \"c1\") + (SELECT count(*) FROM \"c0\")",
                                0,
                                cancellation
                            ),
                        cancellation
                    ),
                "the take read first"
            )
            .ConfigureAwait(false);

        Check.Equal("23505", failure.SqlState, "the SQLSTATE of the take read first");
    }

    public static async Task TriggerSuppressedInsertCountsZero(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync($"CREATE TABLE {scope.Schema}.\"P\" (\"Id\" serial PRIMARY KEY, \"V\" int NOT NULL)", cancellation)
            .ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE TABLE {scope.Schema}.\"D\" (\"Id\" serial PRIMARY KEY, \"PId\" int NOT NULL REFERENCES \"P\" (\"Id\"))",
                cancellation
            )
            .ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE FUNCTION {scope.Schema}.suppress() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RETURN NULL; END $$",
                cancellation
            )
            .ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE TRIGGER suppress BEFORE INSERT ON \"P\" FOR EACH ROW EXECUTE FUNCTION {scope.Schema}.suppress()",
                cancellation
            )
            .ConfigureAwait(false);

        (long inserted, long dependents, long stored) = await InRolledBackTransactionAsync(
                scope,
                async connection =>
                {
                    RowReader reader = await connection
                        .CreateCommand(
                            """
                            WITH "c0" AS (INSERT INTO "P" ("V") VALUES (1) RETURNING "Id"),
                                 "c1" AS (INSERT INTO "D" ("PId") SELECT "Id" FROM "c0" RETURNING 1)
                            SELECT (SELECT count(*) FROM "c0"), (SELECT count(*) FROM "c1")
                            """
                        )
                        .ExecuteReaderAsync(cancellation)
                        .ConfigureAwait(false);
                    long first;
                    long second;
                    await using (reader.ConfigureAwait(false))
                    {
                        Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), "the chain returns a row");
                        first = reader.GetInt64(0);
                        second = reader.GetInt64(1);
                    }
                    long rows = await ReadInt64Async(connection, "SELECT count(*) FROM \"D\"", 0, cancellation)
                        .ConfigureAwait(false);
                    return (first, second, rows);
                },
                cancellation
            )
            .ConfigureAwait(false);

        Check.Equal(0L, inserted, "the suppressed insert's count");
        Check.Equal(0L, dependents, "the dependent insert selecting from it");
        Check.Equal(0L, stored, "dependent rows stored");
    }

    public static async Task FailedCheckRollsBack(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync($"CREATE TABLE {scope.Schema}.\"P\" (\"Id\" serial PRIMARY KEY, \"V\" int NOT NULL)", cancellation)
            .ConfigureAwait(false);

        (long inserted, long updated) = await InRolledBackTransactionAsync(
                scope,
                async connection =>
                {
                    RowReader reader = await connection
                        .CreateCommand(
                            """
                            WITH "c0" AS (INSERT INTO "P" ("V") VALUES (1) RETURNING "Id"),
                                 "c1" AS (UPDATE "P" SET "V" = 2 WHERE "Id" = -1 RETURNING 1)
                            SELECT (SELECT count(*) FROM "c0"), (SELECT count(*) FROM "c1")
                            """
                        )
                        .ExecuteReaderAsync(cancellation)
                        .ConfigureAwait(false);
                    await using (reader.ConfigureAwait(false))
                    {
                        Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), "the chain returns a row");
                        return (reader.GetInt64(0), reader.GetInt64(1));
                    }
                },
                cancellation
            )
            .ConfigureAwait(false);

        Check.Equal(1L, inserted, "the chain's insert count");
        Check.Equal(0L, updated, "the chain's update count, the failed check");
        Check.Equal(
            0L,
            await SavingFailures
                .ScalarAsync(scope, "SELECT count(*) FROM \"P\"", reader => reader.GetInt64(0), cancellation)
                .ConfigureAwait(false),
            "rows of the chain after the rollback"
        );
    }

    private static async Task<T> InRolledBackTransactionAsync<T>(
        SchemaScope scope,
        Func<DatabaseConnection, Task<T>> probe,
        CancellationToken cancellation
    )
    {
        DatabaseConnection connection = await scope.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            DatabaseTransaction transaction = await connection
                .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellation)
                .ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                T result = await probe(connection).ConfigureAwait(false);
                await transaction.RollbackAsync(cancellation).ConfigureAwait(false);
                return result;
            }
        }
    }

    private static async Task<long> ReadInt64Async(
        DatabaseConnection connection,
        string sql,
        int column,
        CancellationToken cancellation
    )
    {
        RowReader reader = await connection.CreateCommand(sql).ExecuteReaderAsync(cancellation).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), $"{sql} returns a row");
            return reader.GetInt64(column);
        }
    }
}
#endif

#if DATA_DRIVER_POSTGRES
using System.Data;
using System.Security.Cryptography;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

public static class Transactions
{
    private static readonly (IsolationLevel Level, string Setting)[] Levels =
    [
        (IsolationLevel.ReadUncommitted, "read uncommitted"),
        (IsolationLevel.ReadCommitted, "read committed"),
        (IsolationLevel.RepeatableRead, "repeatable read"),
        (IsolationLevel.Serializable, "serializable"),
    ];

    public static async Task Levels_rollback_and_dispose(DatabaseServer server, CancellationToken cancellation)
    {
        await using var source = new PostgresSource(PostgresServers.Options(server));
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            foreach ((IsolationLevel level, string setting) in Levels)
            {
                DatabaseTransaction transaction = await connection
                    .BeginTransactionAsync(level, cancellation)
                    .ConfigureAwait(false);
                await using (transaction.ConfigureAwait(false))
                {
                    Check.Equal(
                        setting,
                        await IsolationAsync(connection, cancellation).ConfigureAwait(false),
                        $"transaction_isolation in a {level} transaction"
                    );
                    await transaction.CommitAsync(cancellation).ConfigureAwait(false);
                }
            }

            await Check
                .ThrowsAsync<NotSupportedException>(
                    () => connection.BeginTransactionAsync(IsolationLevel.Snapshot, cancellation).AsTask(),
                    "a Snapshot transaction"
                )
                .ConfigureAwait(false);

            string schema = "drt_" + RandomNumberGenerator.GetHexString(8, lowercase: true);
            await ExecuteAsync(connection, $"CREATE SCHEMA {schema}", cancellation).ConfigureAwait(false);
            try
            {
                await ExecuteAsync(connection, $"CREATE TABLE {schema}.items (id int)", cancellation).ConfigureAwait(false);

                DatabaseTransaction disposed = await connection
                    .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellation)
                    .ConfigureAwait(false);
                await using (disposed.ConfigureAwait(false))
                {
                    await ExecuteAsync(connection, $"INSERT INTO {schema}.items VALUES (1)", cancellation).ConfigureAwait(false);
                }

                Check.Equal(
                    0L,
                    await CountAsync(connection, schema, cancellation).ConfigureAwait(false),
                    "rows after disposing an uncommitted transaction"
                );

                DatabaseTransaction failed = await connection
                    .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellation)
                    .ConfigureAwait(false);
                await using (failed.ConfigureAwait(false))
                {
                    await ExecuteAsync(connection, $"INSERT INTO {schema}.items VALUES (2)", cancellation).ConfigureAwait(false);
                    await Check
                        .ThrowsAsync<DatabaseServerException>(
                            () => ExecuteAsync(connection, $"INSERT INTO {schema}.items VALUES (1 / 0)", cancellation),
                            "a failing statement in the transaction"
                        )
                        .ConfigureAwait(false);
                    DatabaseException commit = await Check
                        .ThrowsAsync<DatabaseException>(
                            () => failed.CommitAsync(cancellation).AsTask(),
                            "the commit of a failed transaction"
                        )
                        .ConfigureAwait(false);
                    Check.Equal(typeof(DatabaseException), commit.GetType(), "the commit failure's type");
                    Check.True(
                        commit.Message.Contains("rolled back", StringComparison.Ordinal),
                        "the commit failure says the transaction was rolled back"
                    );
                }

                Check.Equal(
                    0L,
                    await CountAsync(connection, schema, cancellation).ConfigureAwait(false),
                    "rows after the failed commit"
                );

                DatabaseTransaction committed = await connection
                    .BeginTransactionAsync(IsolationLevel.Serializable, cancellation)
                    .ConfigureAwait(false);
                await using (committed.ConfigureAwait(false))
                {
                    await ExecuteAsync(connection, $"INSERT INTO {schema}.items VALUES (3)", cancellation).ConfigureAwait(false);
                    await committed.CommitAsync(cancellation).ConfigureAwait(false);
                }

                Check.Equal(1L, await CountAsync(connection, schema, cancellation).ConfigureAwait(false), "rows after a commit");
            }
            finally
            {
                await ExecuteAsync(connection, $"DROP SCHEMA {schema} CASCADE", cancellation).ConfigureAwait(false);
            }
        }
    }

    // An insert inside a transaction stays invisible to another connection until the commit, and a rollback discards it,
    // at every isolation level the driver accepts.
    public static async Task Begin_commits_only_on_commit(DatabaseServer server, CancellationToken cancellation)
    {
        await using var source = new PostgresSource(PostgresServers.Options(server));
        DatabaseConnection writer = await source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (writer.ConfigureAwait(false))
        {
            DatabaseConnection observer = await source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
            await using (observer.ConfigureAwait(false))
            {
                string schema = "drt_" + RandomNumberGenerator.GetHexString(8, lowercase: true);
                await ExecuteAsync(writer, $"CREATE SCHEMA {schema}", cancellation).ConfigureAwait(false);
                try
                {
                    await ExecuteAsync(writer, $"CREATE TABLE {schema}.items (id int)", cancellation).ConfigureAwait(false);
                    long committed = 0;
                    IsolationLevel[] levels = [IsolationLevel.Unspecified, .. Levels.Select(l => l.Level)];
                    foreach (IsolationLevel level in levels)
                    {
                        DatabaseTransaction kept = await writer.BeginTransactionAsync(level, cancellation).ConfigureAwait(false);
                        await using (kept.ConfigureAwait(false))
                        {
                            await ExecuteAsync(writer, $"INSERT INTO {schema}.items VALUES (1)", cancellation)
                                .ConfigureAwait(false);
                            Check.Equal(
                                committed,
                                await CountAsync(observer, schema, cancellation).ConfigureAwait(false),
                                $"rows another connection sees before the {level} commit"
                            );
                            await kept.CommitAsync(cancellation).ConfigureAwait(false);
                        }

                        committed++;
                        Check.Equal(
                            committed,
                            await CountAsync(observer, schema, cancellation).ConfigureAwait(false),
                            $"rows another connection sees after the {level} commit"
                        );

                        DatabaseTransaction discarded = await writer
                            .BeginTransactionAsync(level, cancellation)
                            .ConfigureAwait(false);
                        await using (discarded.ConfigureAwait(false))
                        {
                            await ExecuteAsync(writer, $"INSERT INTO {schema}.items VALUES (2)", cancellation)
                                .ConfigureAwait(false);
                            await discarded.RollbackAsync(cancellation).ConfigureAwait(false);
                        }

                        Check.Equal(
                            committed,
                            await CountAsync(observer, schema, cancellation).ConfigureAwait(false),
                            $"rows after the {level} rollback"
                        );
                    }
                }
                finally
                {
                    await ExecuteAsync(writer, $"DROP SCHEMA {schema} CASCADE", cancellation).ConfigureAwait(false);
                }
            }
        }
    }

    // A BEGIN the server refuses runs none of the statements sent with it: they would otherwise run, and commit, outside
    // any transaction.
    public static async Task A_refused_begin_runs_no_statement(DatabaseServer server, CancellationToken cancellation)
    {
        PostgresSourceOptions options = PostgresServers.Options(server);
        // The seam is set on the connection itself, which only an unpooled source hands out.
        options.Pooling = false;
        await using var source = new PostgresSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            DatabaseConnection observer = await source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
            await using (observer.ConfigureAwait(false))
            {
                string schema = "drt_" + RandomNumberGenerator.GetHexString(8, lowercase: true);
                await ExecuteAsync(connection, $"CREATE SCHEMA {schema}", cancellation).ConfigureAwait(false);
                try
                {
                    await ExecuteAsync(connection, $"CREATE TABLE {schema}.items (id int)", cancellation).ConfigureAwait(false);
                    ((PostgresConnection)connection).BeginTextForTests = "BEGIN ISOLATION LEVEL NOPE";
                    DatabaseTransaction transaction = await connection
                        .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellation)
                        .ConfigureAwait(false);
                    await using (transaction.ConfigureAwait(false))
                    {
                        DatabaseServerException refused = await Check
                            .ThrowsAsync<DatabaseServerException>(
                                () => ExecuteAsync(connection, $"INSERT INTO {schema}.items VALUES (1)", cancellation),
                                "the first command of a transaction whose BEGIN the server refuses"
                            )
                            .ConfigureAwait(false);
                        Check.Equal("42601", refused.SqlState, "the refused BEGIN's SQLSTATE");
                        await transaction.RollbackAsync(cancellation).ConfigureAwait(false);
                    }

                    Check.Equal(
                        0L,
                        await CountAsync(observer, schema, cancellation).ConfigureAwait(false),
                        "rows inserted by the command sent with a refused BEGIN"
                    );
                }
                finally
                {
                    await ExecuteAsync(observer, $"DROP SCHEMA {schema} CASCADE", cancellation).ConfigureAwait(false);
                }
            }
        }
    }

    private static async Task ExecuteAsync(DatabaseConnection connection, string sql, CancellationToken cancellation) =>
        await connection.CreateCommand(sql).ExecuteAsync(cancellation).ConfigureAwait(false);

    private static async Task<string> IsolationAsync(DatabaseConnection connection, CancellationToken cancellation)
    {
        RowReader reader = await connection
            .CreateCommand("SELECT current_setting('transaction_isolation')")
            .ExecuteReaderAsync(cancellation)
            .ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), "a row");
            return reader.GetString(0);
        }
    }

    private static async Task<long> CountAsync(DatabaseConnection connection, string schema, CancellationToken cancellation)
    {
        RowReader reader = await connection
            .CreateCommand($"SELECT count(*) FROM {schema}.items")
            .ExecuteReaderAsync(cancellation)
            .ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), "a row");
            return reader.GetInt64(0);
        }
    }
}
#endif

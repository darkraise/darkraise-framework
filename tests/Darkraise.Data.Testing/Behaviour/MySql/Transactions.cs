#if DATA_DRIVER_MYSQL
using System.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;

namespace Darkraise.Data.Testing.Behaviour.MySql;

public static class Transactions
{
    private static readonly (IsolationLevel Level, string Name)[] Levels =
    [
        (IsolationLevel.ReadUncommitted, "READ UNCOMMITTED"),
        (IsolationLevel.ReadCommitted, "READ COMMITTED"),
        (IsolationLevel.RepeatableRead, "REPEATABLE READ"),
        (IsolationLevel.Serializable, "SERIALIZABLE"),
    ];

    // A14: each level reaches the server for one transaction only, and every end restores autocommit.
    public static async Task Mysql_transactions_isolation_and_autocommit(
        DatabaseServer server,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(server);
        string table = $"tx_{Guid.NewGuid().ToString("N")[..12]}";
        await using MySqlSource source = Source(server);
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        DatabaseConnection other = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        await using (other.ConfigureAwait(false))
        {
            await connection
                .ExecuteScriptAsync($"CREATE TABLE {table} (id INT PRIMARY KEY)", cancellationToken)
                .ConfigureAwait(false);
            try
            {
                string serverDefault = await TextAsync(connection, "SELECT @@session.transaction_isolation", cancellationToken)
                    .ConfigureAwait(false);
                int id = 0;
                foreach ((IsolationLevel level, string name) in Levels)
                {
                    bool commit = id % 2 == 0;
                    DatabaseTransaction transaction = await connection
                        .BeginTransactionAsync(level, cancellationToken)
                        .ConfigureAwait(false);
                    await using (transaction.ConfigureAwait(false))
                    {
                        await InsertAsync(connection, table, ++id, cancellationToken).ConfigureAwait(false);
                        string seen = await TextAsync(
                                connection,
                                "SELECT ISOLATION_LEVEL FROM performance_schema.events_transactions_current WHERE THREAD_ID = PS_CURRENT_THREAD_ID()",
                                cancellationToken
                            )
                            .ConfigureAwait(false);
                        Check.Equal(name, seen, $"the level the server reports for a {level} transaction");
                        if (commit)
                        {
                            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                        }
                        else
                        {
                            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                        }
                    }

                    string after = commit ? "commit" : "rollback";
                    Check.Equal(
                        serverDefault,
                        await TextAsync(connection, "SELECT @@session.transaction_isolation", cancellationToken)
                            .ConfigureAwait(false),
                        $"the session's level after a {level} transaction's {after}"
                    );
                    Check.Equal(
                        1L,
                        await AutocommitAsync(connection, cancellationToken).ConfigureAwait(false),
                        $"@@autocommit after {after}"
                    );
                    Check.Equal(
                        commit ? 1L : 0L,
                        await CountAsync(other, table, id, cancellationToken).ConfigureAwait(false),
                        $"the {level} transaction's row seen from another session after its {after}"
                    );

                    // A later lone INSERT commits by itself.
                    await InsertAsync(connection, table, 100 + id, cancellationToken).ConfigureAwait(false);
                    Check.Equal(
                        1L,
                        await CountAsync(other, table, 100 + id, cancellationToken).ConfigureAwait(false),
                        $"an INSERT after the {after}, seen from another session"
                    );
                }

                DatabaseTransaction disposed = await connection
                    .BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
                    .ConfigureAwait(false);
                await using (disposed.ConfigureAwait(false))
                {
                    await InsertAsync(connection, table, 50, cancellationToken).ConfigureAwait(false);
                }

                Check.Equal(
                    0L,
                    await CountAsync(connection, table, 50, cancellationToken).ConfigureAwait(false),
                    "a disposed transaction's row"
                );
                Check.Equal(
                    1L,
                    await AutocommitAsync(connection, cancellationToken).ConfigureAwait(false),
                    "@@autocommit after disposal"
                );

                DatabaseConnection next = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
                await using (next.ConfigureAwait(false))
                {
                    Check.Equal(
                        serverDefault,
                        await TextAsync(next, "SELECT @@session.transaction_isolation", cancellationToken).ConfigureAwait(false),
                        "the level on the next connection"
                    );
                }
            }
            finally
            {
                await connection
                    .ExecuteScriptAsync($"DROP TABLE IF EXISTS {table}", CancellationToken.None)
                    .ConfigureAwait(false);
            }
        }
    }

    // A12 and A43: a deadlock's victim, a caller's DDL, a failed DDL and a caller's BEGIN each lose the transaction; a
    // savepoint rolled back does not.
    public static async Task Mysql_transactions_deadlock_and_lost(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        string suffix = Guid.NewGuid().ToString("N")[..12];
        string table = $"lost_{suffix}";
        string locks = $"lost_locks_{suffix}";
        await using MySqlSource source = Source(server);
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        DatabaseConnection other = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        await using (other.ConfigureAwait(false))
        {
            await connection
                .ExecuteScriptAsync(
                    $"CREATE TABLE {table} (id INT PRIMARY KEY); CREATE TABLE {locks} (id INT PRIMARY KEY, v INT); INSERT INTO {locks} VALUES (1, 0), (2, 0)",
                    cancellationToken
                )
                .ConfigureAwait(false);
            try
            {
                await DeadlockAsync(connection, other, table, locks, cancellationToken).ConfigureAwait(false);

                // A caller's ALTER TABLE commits the work before it and ends the transaction, alone or followed by INSERTs
                // that run in a new implicit transaction.
                DatabaseTransaction altered = await connection
                    .BeginTransactionAsync(IsolationLevel.Unspecified, cancellationToken)
                    .ConfigureAwait(false);
                await using (altered.ConfigureAwait(false))
                {
                    await InsertAsync(connection, table, 1, cancellationToken).ConfigureAwait(false);
                    await connection
                        .CreateCommand($"ALTER TABLE {table} ADD COLUMN a INT")
                        .ExecuteAsync(cancellationToken)
                        .ConfigureAwait(false);
                    await LostAsync(
                            connection,
                            altered,
                            "ended by the caller at statement 0",
                            "a caller's ALTER TABLE",
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                }

                DatabaseTransaction alteredInBatch = await connection
                    .BeginTransactionAsync(IsolationLevel.Unspecified, cancellationToken)
                    .ConfigureAwait(false);
                await using (alteredInBatch.ConfigureAwait(false))
                {
                    await InsertAsync(connection, table, 2, cancellationToken).ConfigureAwait(false);
                    DatabaseBatch batch = connection.CreateBatch();
                    batch.Add($"ALTER TABLE {table} ADD COLUMN b INT");
                    batch.Add($"INSERT INTO {table} (id) VALUES (?)").Add(3);
                    batch.Add($"INSERT INTO {table} (id) VALUES (?)").Add(4);
                    await batch.ExecuteAsync(cancellationToken).ConfigureAwait(false);
                    await LostAsync(
                            connection,
                            alteredInBatch,
                            "ended by the caller at statement 0",
                            "a caller's ALTER TABLE followed by INSERTs",
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                }

                Check.Equal(
                    1L,
                    await CountAsync(other, table, 2, cancellationToken).ConfigureAwait(false),
                    "the row the ALTER TABLE committed"
                );
                Check.Equal(
                    0L,
                    await CountAsync(other, table, 3, cancellationToken).ConfigureAwait(false),
                    "a row after the ALTER TABLE"
                );

                // CREATE TABLE of an existing table commits implicitly, then fails with 1050.
                DatabaseTransaction created = await connection
                    .BeginTransactionAsync(IsolationLevel.Unspecified, cancellationToken)
                    .ConfigureAwait(false);
                await using (created.ConfigureAwait(false))
                {
                    DatabaseBatch batch = connection.CreateBatch();
                    batch.Add($"INSERT INTO {table} (id) VALUES (?)").Add(5);
                    batch.Add($"CREATE TABLE {table} (id INT)");
                    batch.Add($"INSERT INTO {table} (id) VALUES (?)").Add(6);
                    DatabaseServerException exists = await Check
                        .ThrowsAsync<DatabaseServerException>(
                            () => batch.ExecuteAsync(cancellationToken).AsTask(),
                            "a CREATE TABLE of an existing table"
                        )
                        .ConfigureAwait(false);
                    Check.Equal(1050, exists.ErrorNumber, "the CREATE TABLE's error number");
                    DatabaseException commit = await Check
                        .ThrowsAsync<DatabaseException>(
                            () => created.CommitAsync(cancellationToken).AsTask(),
                            "the commit after a failed CREATE TABLE"
                        )
                        .ConfigureAwait(false);
                    Check.True(commit.OutcomeUnknown, "the commit after a failed CREATE TABLE has an unknown outcome");
                    await created.RollbackAsync(cancellationToken).ConfigureAwait(false);
                }

                Check.Equal(
                    1L,
                    await CountAsync(other, table, 5, cancellationToken).ConfigureAwait(false),
                    "the row before the failed CREATE TABLE"
                );
                Check.Equal(
                    0L,
                    await CountAsync(other, table, 6, cancellationToken).ConfigureAwait(false),
                    "the row after the failed CREATE TABLE"
                );

                // A caller's BEGIN after a write commits that write and starts a transaction the driver did not begin.
                DatabaseTransaction begun = await connection
                    .BeginTransactionAsync(IsolationLevel.Unspecified, cancellationToken)
                    .ConfigureAwait(false);
                await using (begun.ConfigureAwait(false))
                {
                    DatabaseBatch batch = connection.CreateBatch();
                    batch.Add($"INSERT INTO {table} (id) VALUES (?)").Add(7);
                    batch.Add("BEGIN");
                    await batch.ExecuteAsync(cancellationToken).ConfigureAwait(false);
                    await LostAsync(
                            connection,
                            begun,
                            "ended by the caller at statement 1",
                            "a caller's BEGIN",
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                }

                Check.Equal(
                    1L,
                    await CountAsync(other, table, 7, cancellationToken).ConfigureAwait(false),
                    "the row the caller's BEGIN committed"
                );

                // A savepoint rolled back keeps the transaction.
                DatabaseTransaction saved = await connection
                    .BeginTransactionAsync(IsolationLevel.Unspecified, cancellationToken)
                    .ConfigureAwait(false);
                await using (saved.ConfigureAwait(false))
                {
                    DatabaseBatch batch = connection.CreateBatch();
                    batch.Add($"INSERT INTO {table} (id) VALUES (?)").Add(8);
                    batch.Add("SAVEPOINT s1");
                    batch.Add($"INSERT INTO {table} (id) VALUES (?)").Add(9);
                    batch.Add("ROLLBACK TO SAVEPOINT s1");
                    batch.Add($"INSERT INTO {table} (id) VALUES (?)").Add(10);
                    await batch.ExecuteAsync(cancellationToken).ConfigureAwait(false);
                    await saved.CommitAsync(cancellationToken).ConfigureAwait(false);
                }

                Check.Equal(
                    1L,
                    await CountAsync(other, table, 8, cancellationToken).ConfigureAwait(false),
                    "the row before the savepoint"
                );
                Check.Equal(
                    0L,
                    await CountAsync(other, table, 9, cancellationToken).ConfigureAwait(false),
                    "the row rolled back to the savepoint"
                );
                Check.Equal(
                    1L,
                    await CountAsync(other, table, 10, cancellationToken).ConfigureAwait(false),
                    "the row after the savepoint's rollback"
                );
            }
            finally
            {
                await connection
                    .ExecuteScriptAsync($"DROP TABLE IF EXISTS {table}, {locks}", CancellationToken.None)
                    .ConfigureAwait(false);
            }
        }
    }

    // A12: the victim runs its batch inside a driver transaction as a save does (begin, batch, rollback on failure).
    // The other session is made the heavier transaction, so InnoDB picks the victim's.
    private static async Task DeadlockAsync(
        DatabaseConnection victim,
        DatabaseConnection other,
        string table,
        string locks,
        CancellationToken cancellationToken
    )
    {
        DatabaseTransaction holder = await other
            .BeginTransactionAsync(IsolationLevel.Unspecified, cancellationToken)
            .ConfigureAwait(false);
        await using (holder.ConfigureAwait(false))
        {
            DatabaseBatch heavy = other.CreateBatch();
            for (int i = 0; i < 40; i++)
            {
                heavy.Add($"INSERT INTO {table} (id) VALUES (?)").Add(1000 + i);
            }

            heavy.Add($"UPDATE {locks} SET v = v + 1 WHERE id = ?").Add(2);
            await heavy.ExecuteAsync(cancellationToken).ConfigureAwait(false);

            DatabaseTransaction transaction = await victim
                .BeginTransactionAsync(IsolationLevel.Unspecified, cancellationToken)
                .ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                DatabaseBatch batch = victim.CreateBatch();
                batch.Add($"UPDATE {locks} SET v = v + 1 WHERE id = ?").Add(1);
                batch.Add($"INSERT INTO {table} (id) VALUES (?)").Add(500);
                batch.Add($"UPDATE {locks} SET v = v + 1 WHERE id = ?").Add(2);
                batch.Add($"INSERT INTO {table} (id) VALUES (?)").Add(501);
                Task<long> blocked = batch.ExecuteAsync(cancellationToken).AsTask();
                await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
                await other
                    .CreateCommand($"UPDATE {locks} SET v = v + 1 WHERE id = 1")
                    .ExecuteAsync(cancellationToken)
                    .ConfigureAwait(false);

                DatabaseServerException deadlock = await Check
                    .ThrowsAsync<DatabaseServerException>(() => blocked, "the victim's batch")
                    .ConfigureAwait(false);
                Check.Equal(1213, deadlock.ErrorNumber, "the victim's error number");
                Check.Equal(2, deadlock.StatementIndex, "the victim's failing statement");
                await Check
                    .ThrowsAsync<InvalidOperationException>(
                        () => victim.CreateCommand("SELECT 1").ExecuteAsync(cancellationToken).AsTask(),
                        "a command after the deadlock"
                    )
                    .ConfigureAwait(false);
                DatabaseException commit = await Check
                    .ThrowsAsync<DatabaseException>(
                        () => transaction.CommitAsync(cancellationToken).AsTask(),
                        "the commit after the deadlock"
                    )
                    .ConfigureAwait(false);
                Check.True(!commit.OutcomeUnknown, "the deadlock's commit failure has a known outcome");
                Check.True(
                    commit.Message.Contains("rolled back", StringComparison.Ordinal),
                    "the commit says it was rolled back"
                );
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            }

            await holder.RollbackAsync(cancellationToken).ConfigureAwait(false);
        }

        Check.Equal(
            1L,
            await AutocommitAsync(victim, cancellationToken).ConfigureAwait(false),
            "@@autocommit after the deadlock's rollback"
        );
        foreach (int id in new[] { 500, 501 })
        {
            Check.Equal(
                0L,
                await CountAsync(other, table, id, cancellationToken).ConfigureAwait(false),
                $"the victim's row {id}"
            );
        }
    }

    // The lost transaction refuses a command and the commit with an unknown outcome; the rollback restores autocommit.
    private static async Task LostAsync(
        DatabaseConnection connection,
        DatabaseTransaction transaction,
        string state,
        string what,
        CancellationToken cancellationToken
    )
    {
        InvalidOperationException refused = await Check
            .ThrowsAsync<InvalidOperationException>(
                () => connection.CreateCommand("SELECT 1").ExecuteAsync(cancellationToken).AsTask(),
                $"a command after {what}"
            )
            .ConfigureAwait(false);
        Check.True(
            refused.Message.Contains(state, StringComparison.Ordinal),
            $"the refusal after {what} says '{state}': {refused.Message}"
        );
        DatabaseException commit = await Check
            .ThrowsAsync<DatabaseException>(() => transaction.CommitAsync(cancellationToken).AsTask(), $"the commit after {what}")
            .ConfigureAwait(false);
        Check.True(commit.OutcomeUnknown, $"the commit after {what} has an unknown outcome");
        await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
        Check.Equal(1L, await AutocommitAsync(connection, cancellationToken).ConfigureAwait(false), $"@@autocommit after {what}");
    }

    private static MySqlSource Source(DatabaseServer server)
    {
        MySqlSourceOptions options = MySqlServers.Options(server);
        options.Pooling = false;
        return new MySqlSource(options);
    }

    private static async Task InsertAsync(
        DatabaseConnection connection,
        string table,
        int id,
        CancellationToken cancellationToken
    )
    {
        DatabaseCommand command = connection.CreateCommand($"INSERT INTO {table} (id) VALUES (?)");
        command.Parameters.Add(id);
        await command.ExecuteAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<long> CountAsync(
        DatabaseConnection connection,
        string table,
        int id,
        CancellationToken cancellationToken
    )
    {
        DatabaseCommand command = connection.CreateCommand($"SELECT COUNT(*) FROM {table} WHERE id = ?");
        command.Parameters.Add(id);
        RowReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), "a count returns a row");
            return reader.GetInt64(0);
        }
    }

    private static async Task<long> AutocommitAsync(DatabaseConnection connection, CancellationToken cancellationToken)
    {
        RowReader reader = await connection
            .CreateCommand("SELECT CAST(@@autocommit AS SIGNED)")
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), "@@autocommit returns a row");
            return reader.GetInt64(0);
        }
    }

    private static async Task<string> TextAsync(DatabaseConnection connection, string sql, CancellationToken cancellationToken)
    {
        RowReader reader = await connection.CreateCommand(sql).ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), $"{sql} returns a row");
            return reader.GetString(0);
        }
    }
}
#endif

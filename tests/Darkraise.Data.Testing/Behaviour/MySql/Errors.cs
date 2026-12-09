#if DATA_DRIVER_MYSQL
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;

namespace Darkraise.Data.Testing.Behaviour.MySql;

public static class Errors
{
    private const string Deadlock = "Deadlock found when trying to get lock; try restarting transaction";

    public static async Task Mysql_errors_server_errors(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        string table = $"errors_{Guid.NewGuid():N}";
        const string value = "dup-v4lue@example";
        await using var source = new MySqlSource(Unpooled(server));
        await ScriptAsync(
                source,
                $"CREATE TABLE {table} (id INT PRIMARY KEY, n INT NOT NULL, v VARCHAR(40) UNIQUE)",
                cancellationToken
            )
            .ConfigureAwait(false);
        try
        {
            await ScriptAsync(source, $"INSERT INTO {table} VALUES (1, 0, '{value}'), (2, 0, NULL)", cancellationToken)
                .ConfigureAwait(false);
            DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                DatabaseCommand insert = connection.CreateCommand($"INSERT INTO {table} (id, n, v) VALUES (?, 0, ?)");
                insert.Parameters.Add(3);
                insert.Parameters.Add(value);
                DatabaseServerException duplicate = await Check
                    .ThrowsAsync<DatabaseServerException>(
                        () => insert.ExecuteAsync(cancellationToken).AsTask(),
                        "a duplicate key"
                    )
                    .ConfigureAwait(false);
                Check.Equal(1062, duplicate.ErrorNumber, "a duplicate key's error number");
                Check.Equal("23000", duplicate.SqlState, "a duplicate key's SQLSTATE");
                Check.Equal(null, duplicate.MessageText, "a duplicate key's text, redacted");
                Check.True(!duplicate.ToString().Contains(value, StringComparison.Ordinal), "the duplicate value stays out");
                Check.True(!duplicate.IsTransient, "a duplicate key is not transient");
            }

            MySqlSourceOptions wrong = Unpooled(server);
            wrong.Password = "not-the-password";
            await using var refused = new MySqlSource(wrong);
            DatabaseConnectionException denied = await Check
                .ThrowsAsync<DatabaseConnectionException>(
                    async () => await refused.OpenConnectionAsync(cancellationToken).ConfigureAwait(false),
                    "a wrong password"
                )
                .ConfigureAwait(false);
            Check.True(!denied.IsTransient, "a wrong password is not transient");
            Check.Equal(1045, (denied.InnerException as DatabaseServerException)?.ErrorNumber, "a wrong password's inner error");

            DatabaseServerException victim = await DeadlockAsync(source, table, cancellationToken).ConfigureAwait(false);
            Check.Equal(1213, victim.ErrorNumber, "the deadlock victim's error number");
            Check.Equal("40001", victim.SqlState, "the deadlock victim's SQLSTATE");
            Check.True(victim.IsTransient, "a deadlock is transient");
            Check.True(!victim.OutcomeUnknown, "a deadlock applied nothing");
        }
        finally
        {
            await ScriptAsync(source, $"DROP TABLE IF EXISTS {table}", CancellationToken.None).ConfigureAwait(false);
        }
    }

    // Each number the plan added to the allowlist, provoked with values the server's text must not hold, and compared
    // with the text built from the test's own identifiers.
    public static async Task Mysql_errors_allowlisted_messages_hold_identifiers_only(
        DatabaseServer server,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(server);
        // Short names: the server cuts an error's text at 256 characters, and the foreign key texts name each table twice.
        string suffix = Guid.NewGuid().ToString("N")[..12];
        string parent = $"parent_{suffix}";
        string child = $"child_{suffix}";
        string constraint = $"fk_{suffix}";
        string foreignKey =
            $"(`{server.Database}`.`{child}`, CONSTRAINT `{constraint}` FOREIGN KEY (`parent_id`) REFERENCES `{parent}` (`id`))";
        await using var source = new MySqlSource(Unpooled(server));
        await ScriptAsync(source, $"CREATE TABLE {parent} (id INT PRIMARY KEY, n INT NOT NULL)", cancellationToken)
            .ConfigureAwait(false);
        try
        {
            await ScriptAsync(
                    source,
                    $"CREATE TABLE {child} (id INT PRIMARY KEY, parent_id INT NOT NULL, note VARCHAR(20) NOT NULL, "
                        + $"CONSTRAINT {constraint} FOREIGN KEY (parent_id) REFERENCES {parent} (id))",
                    cancellationToken
                )
                .ConfigureAwait(false);
            await ScriptAsync(source, $"INSERT INTO {parent} VALUES (41, 0), (42, 0)", cancellationToken).ConfigureAwait(false);
            await ScriptAsync(source, $"INSERT INTO {child} VALUES (1, 41, 'kept')", cancellationToken).ConfigureAwait(false);

            DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (connection.ConfigureAwait(false))
            {
                await connection
                    .ExecuteScriptAsync("SET SESSION sql_mode = 'STRICT_TRANS_TABLES'", cancellationToken)
                    .ConfigureAwait(false);

                DatabaseCommand nullNote = connection.CreateCommand(
                    $"INSERT INTO {child} (id, parent_id, note) VALUES (?, ?, ?)"
                );
                nullNote.Parameters.Add(7301);
                nullNote.Parameters.Add(41);
                nullNote.Parameters.AddNull();
                await ExpectAsync(nullNote, 1048, "Column 'note' cannot be null", cancellationToken).ConfigureAwait(false);

                DatabaseCommand noNote = connection.CreateCommand($"INSERT INTO {child} (id, parent_id) VALUES (?, ?)");
                noNote.Parameters.Add(7302);
                noNote.Parameters.Add(41);
                await ExpectAsync(noNote, 1364, "Field 'note' doesn't have a default value", cancellationToken)
                    .ConfigureAwait(false);

                DatabaseCommand orphan = connection.CreateCommand($"INSERT INTO {child} (id, parent_id, note) VALUES (?, ?, ?)");
                orphan.Parameters.Add(7303);
                orphan.Parameters.Add(7999);
                orphan.Parameters.Add("orphan-n0te");
                await ExpectAsync(
                        orphan,
                        1452,
                        $"Cannot add or update a child row: a foreign key constraint fails {foreignKey}",
                        cancellationToken
                    )
                    .ConfigureAwait(false);

                DatabaseCommand referenced = connection.CreateCommand($"DELETE FROM {parent} WHERE id = ?");
                referenced.Parameters.Add(41);
                await ExpectAsync(
                        referenced,
                        1451,
                        $"Cannot delete or update a parent row: a foreign key constraint fails {foreignKey}",
                        cancellationToken
                    )
                    .ConfigureAwait(false);
            }

            DatabaseServerException timeout = await LockWaitTimeoutAsync(source, parent, cancellationToken).ConfigureAwait(false);
            Matches(timeout, 1205, "Lock wait timeout exceeded; try restarting transaction");
            Check.True(timeout.IsTransient, "a lock wait timeout is transient");

            Matches(await DeadlockAsync(source, parent, cancellationToken).ConfigureAwait(false), 1213, Deadlock);
        }
        finally
        {
            await ScriptAsync(source, $"DROP TABLE IF EXISTS {child}, {parent}", CancellationToken.None).ConfigureAwait(false);
        }
    }

    private static async Task ExpectAsync(DatabaseCommand command, int number, string text, CancellationToken cancellationToken)
    {
        DatabaseServerException error = await Check
            .ThrowsAsync<DatabaseServerException>(() => command.ExecuteAsync(cancellationToken).AsTask(), $"error {number}")
            .ConfigureAwait(false);
        Matches(error, number, text);
    }

    private static void Matches(DatabaseServerException error, int number, string text)
    {
        Check.Equal(number, error.ErrorNumber, $"error {number}'s number");
        Check.Equal(text, error.MessageText, $"error {number}'s text");
        Check.True(error.Message.EndsWith(text, StringComparison.Ordinal), $"error {number}'s message carries its text");
    }

    // Two sessions each lock one row of table (ids 41 and 42, or 1 and 2), then each asks for the other's; InnoDB
    // rolls one back with 1213. Returns that session's error.
    private static async Task<DatabaseServerException> DeadlockAsync(
        MySqlSource source,
        string table,
        CancellationToken cancellationToken
    )
    {
        DatabaseConnection first = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (first.ConfigureAwait(false))
        {
            DatabaseConnection second = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (second.ConfigureAwait(false))
            {
                (int a, int b) = await IdsAsync(first, table, cancellationToken).ConfigureAwait(false);
                await StatementAsync(first, "START TRANSACTION", cancellationToken).ConfigureAwait(false);
                await StatementAsync(second, "START TRANSACTION", cancellationToken).ConfigureAwait(false);
                await UpdateAsync(first, table, a, cancellationToken).ConfigureAwait(false);
                await UpdateAsync(second, table, b, cancellationToken).ConfigureAwait(false);
                Task<Exception?> waiting = OutcomeAsync(UpdateAsync(first, table, b, cancellationToken));
                await Task.Delay(TimeSpan.FromMilliseconds(300), cancellationToken).ConfigureAwait(false);
                Exception? closing = await OutcomeAsync(UpdateAsync(second, table, a, cancellationToken)).ConfigureAwait(false);
                Exception? waited = await waiting.ConfigureAwait(false);
                await StatementAsync(first, "ROLLBACK", CancellationToken.None).ConfigureAwait(false);
                await StatementAsync(second, "ROLLBACK", CancellationToken.None).ConfigureAwait(false);
                Check.True((closing is null) != (waited is null), "exactly one session of the deadlock fails");
                return closing as DatabaseServerException
                    ?? waited as DatabaseServerException
                    ?? throw new BehaviourFailedException($"the deadlock victim threw {(closing ?? waited)?.GetType().Name}");
            }
        }
    }

    // One session holds a row lock; the other waits innodb_lock_wait_timeout (1 s) for it.
    private static async Task<DatabaseServerException> LockWaitTimeoutAsync(
        MySqlSource source,
        string table,
        CancellationToken cancellationToken
    )
    {
        DatabaseConnection holder = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (holder.ConfigureAwait(false))
        {
            DatabaseConnection waiter = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using (waiter.ConfigureAwait(false))
            {
                (int a, _) = await IdsAsync(holder, table, cancellationToken).ConfigureAwait(false);
                await StatementAsync(holder, "START TRANSACTION", cancellationToken).ConfigureAwait(false);
                await UpdateAsync(holder, table, a, cancellationToken).ConfigureAwait(false);
                await waiter
                    .ExecuteScriptAsync("SET SESSION innodb_lock_wait_timeout = 1", cancellationToken)
                    .ConfigureAwait(false);
                try
                {
                    return await Check
                        .ThrowsAsync<DatabaseServerException>(
                            () => UpdateAsync(waiter, table, a, cancellationToken),
                            "an update of a locked row"
                        )
                        .ConfigureAwait(false);
                }
                finally
                {
                    await StatementAsync(holder, "ROLLBACK", CancellationToken.None).ConfigureAwait(false);
                }
            }
        }
    }

    private static async Task<(int, int)> IdsAsync(
        DatabaseConnection connection,
        string table,
        CancellationToken cancellationToken
    )
    {
        var ids = new List<int>();
        await using RowReader reader = await connection
            .CreateCommand($"SELECT id FROM {table} ORDER BY id LIMIT 2")
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            ids.Add(reader.GetInt32(0));
        return (ids[0], ids[1]);
    }

    private static async Task UpdateAsync(
        DatabaseConnection connection,
        string table,
        int id,
        CancellationToken cancellationToken
    )
    {
        DatabaseCommand update = connection.CreateCommand($"UPDATE {table} SET n = n + 1 WHERE id = ?");
        update.Parameters.Add(id);
        await update.ExecuteAsync(cancellationToken).ConfigureAwait(false);
    }

    // One statement as a command: a script outside a transaction runs inside the driver's wrap, whose closing write
    // would end the transaction the statement opens.
    private static async Task StatementAsync(DatabaseConnection connection, string sql, CancellationToken cancellationToken) =>
        await connection.CreateCommand(sql).ExecuteAsync(cancellationToken).ConfigureAwait(false);

    private static async Task<Exception?> OutcomeAsync(Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
            return null;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return e;
        }
    }

    private static MySqlSourceOptions Unpooled(DatabaseServer server)
    {
        MySqlSourceOptions options = MySqlServers.Options(server);
        options.Pooling = false;
        return options;
    }

    private static async Task ScriptAsync(MySqlSource source, string sql, CancellationToken cancellationToken)
    {
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
            await connection.ExecuteScriptAsync(sql, cancellationToken).ConfigureAwait(false);
    }
}
#endif

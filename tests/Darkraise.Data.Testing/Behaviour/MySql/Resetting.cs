#if DATA_DRIVER_MYSQL
using System.Collections.Concurrent;
using System.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;

namespace Darkraise.Data.Testing.Behaviour.MySql;

// Spec §3.5's per-rent reset (the fallback ruled for Task 10): a pooled connection that ran anything is reset with its
// next command, so the next renter sees the defaults; each case runs on a pool of one connection, its first rent
// leaving state behind and its second rent, on the same session, checking it is gone.
public static class Resetting
{
    private const byte ComResetConnection = 0x1F;
    private const byte ComStmtPrepare = 0x16;
    private const byte ComStmtExecute = 0x17;

    public static async Task Mysql_resetting_next_renter_sees_defaults(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        string suffix = Guid.NewGuid().ToString("N")[..12];
        string table = $"rs_t_{suffix}";
        string other = $"rs_other_{suffix}";
        string temporary = $"rs_tmp_{suffix}";
        string procedure = $"rs_proc_{suffix}";
        await RunUnpooledAsync(
                server,
                cancellationToken,
                $"CREATE TABLE {table} (a INT)",
                $"INSERT INTO {table} VALUES (1)",
                $"CREATE TABLE {other} (a INT)",
                $"CREATE PROCEDURE {procedure}() BEGIN SET @v = 1; CREATE TEMPORARY TABLE {temporary} (a INT); SIGNAL SQLSTATE '45000'; END"
            )
            .ConfigureAwait(false);
        try
        {
            MySqlSourceOptions options = Pool(server);
            await using (var source = new MySqlSource(options))
            {
                await NextRentAsync(
                        source,
                        c => RunAsync(c, "SET SESSION sql_mode = ''", cancellationToken),
                        async c =>
                            Check.Equal(
                                1L,
                                await NumberAsync(c, "SELECT @@session.sql_mode = @@global.sql_mode", cancellationToken)
                                    .ConfigureAwait(false),
                                "a session variable is back to its global"
                            ),
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                await NextRentAsync(
                        source,
                        c => RunAsync(c, "SET @v = 1", cancellationToken),
                        c => UserVariableIsNullAsync(c, "a user variable", cancellationToken),
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                await NextRentAsync(
                        source,
                        c => RunAsync(c, $"CREATE TEMPORARY TABLE {temporary} (a INT)", cancellationToken),
                        c => TemporaryTableGoneAsync(c, temporary, cancellationToken),
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                await NextRentAsync(
                        source,
                        c => RunAsync(c, "USE information_schema", cancellationToken),
                        async c =>
                            Check.Equal(
                                server.Database,
                                await TextAsync(c, "SELECT DATABASE()", cancellationToken).ConfigureAwait(false),
                                "the default database is the options' one"
                            ),
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                await NextRentAsync(
                        source,
                        async c =>
                            Check.Equal(
                                1L,
                                await NumberAsync(c, $"SELECT GET_LOCK('rs_lock_{suffix}', 0)", cancellationToken)
                                    .ConfigureAwait(false),
                                "GET_LOCK takes the lock"
                            ),
                        async c =>
                            Check.Equal(
                                1L,
                                await NumberAsync(c, $"SELECT IS_USED_LOCK('rs_lock_{suffix}') IS NULL", cancellationToken)
                                    .ConfigureAwait(false),
                                "a GET_LOCK lock is released"
                            ),
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                await NextRentAsync(
                        source,
                        c => RunAsync(c, $"LOCK TABLES {table} WRITE", cancellationToken),
                        // Under LOCK TABLES a table not locked is refused (1100).
                        async c =>
                            Check.Equal(
                                0L,
                                await NumberAsync(c, $"SELECT COUNT(*) FROM {other}", cancellationToken).ConfigureAwait(false),
                                "LOCK TABLES is released"
                            ),
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                await NextRentAsync(
                        source,
                        async c =>
                            Check.Equal(
                                "45000",
                                (
                                    await Check
                                        .ThrowsAsync<DatabaseServerException>(
                                            () => RunAsync(c, $"CALL {procedure}()", cancellationToken),
                                            "the procedure signals"
                                        )
                                        .ConfigureAwait(false)
                                ).SqlState,
                                "the procedure's SQLSTATE"
                            ),
                        async c =>
                        {
                            await UserVariableIsNullAsync(c, "the procedure's user variable", cancellationToken)
                                .ConfigureAwait(false);
                            await TemporaryTableGoneAsync(c, temporary, cancellationToken).ConfigureAwait(false);
                        },
                        cancellationToken
                    )
                    .ConfigureAwait(false);

                // The four changes the tracker does not report (Task 10's ruling, item 1).
                await NextRentAsync(
                        source,
                        c => RunAsync(c, "SELECT @v := 1", cancellationToken),
                        c => UserVariableIsNullAsync(c, "a user variable set by an assignment", cancellationToken),
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                await NextRentAsync(
                        source,
                        c => RunAsync(c, $"HANDLER {table} OPEN", cancellationToken),
                        async c =>
                            Check.Equal(
                                1109,
                                await ErrorOfAsync(RunAsync(c, $"HANDLER {table} READ FIRST", cancellationToken))
                                    .ConfigureAwait(false),
                                "an open HANDLER is closed"
                            ),
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                string defaultIsolation = await DefaultIsolationAsync(server, cancellationToken).ConfigureAwait(false);
                await NextRentAsync(
                        source,
                        c => RunAsync(c, "SET TRANSACTION ISOLATION LEVEL SERIALIZABLE", cancellationToken),
                        async c =>
                            Check.Equal(
                                defaultIsolation,
                                await TransactionIsolationAsync(c, IsolationLevel.Unspecified, commit: false, cancellationToken)
                                    .ConfigureAwait(false),
                                "a one-shot isolation level does not reach the next renter's transaction"
                            ),
                        cancellationToken
                    )
                    .ConfigureAwait(false);
                await NextRentAsync(
                        source,
                        async c =>
                        {
                            await RunAsync(c, "SET SESSION session_track_state_change = OFF", cancellationToken)
                                .ConfigureAwait(false);
                            await RunAsync(c, "SET @v = 1", cancellationToken).ConfigureAwait(false);
                        },
                        async c =>
                            Check.Equal(
                                1L,
                                await NumberAsync(c, "SELECT @@session_track_state_change = 1 AND @v IS NULL", cancellationToken)
                                    .ConfigureAwait(false),
                                "state tracking is on again and the untracked @v is gone"
                            ),
                        cancellationToken
                    )
                    .ConfigureAwait(false);

                // An XA branch left open makes the return's ROLLBACK fail (1399): the connection is closed, and the
                // next renter gets a new one.
                long xaSession = 0;
                DatabaseConnection xa = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
                await using (xa.ConfigureAwait(false))
                {
                    xaSession = await NumberAsync(xa, "SELECT CONNECTION_ID()", cancellationToken).ConfigureAwait(false);
                    await RunAsync(xa, $"XA START 'rs_xa_{suffix}'", cancellationToken).ConfigureAwait(false);
                }

                DatabaseConnection next = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
                await using (next.ConfigureAwait(false))
                {
                    Check.True(
                        await NumberAsync(next, "SELECT CONNECTION_ID()", cancellationToken).ConfigureAwait(false) != xaSession,
                        "the connection an XA branch was left on is not handed out again"
                    );
                }
            }

            await RolesAsync(server, cancellationToken).ConfigureAwait(false);
            await CharacterSetsAsync(server, cancellationToken).ConfigureAwait(false);
            await BackupLockAsync(server, suffix, cancellationToken).ConfigureAwait(false);
            await PooledIsolationAsync(server, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await RunUnpooledAsync(
                    server,
                    CancellationToken.None,
                    $"DROP TABLE IF EXISTS {table}",
                    $"DROP TABLE IF EXISTS {other}",
                    $"DROP PROCEDURE IF EXISTS {procedure}"
                )
                .ConfigureAwait(false);
        }
    }

    // A19 last clauses under the fallback: after a rent that ran anything the next rent's first write leads with
    // COM_RESET_CONNECTION and prepares again (the cache lives one rent), so its command takes two writes; a rent that
    // ran nothing since its last reset owes none and keeps its cache: its statement is one execute write.
    public static async Task Mysql_resetting_rent_costs(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        const string sql = "SELECT CAST(? AS SIGNED)";
        var writes = new ConcurrentQueue<byte[]>();
        MySqlSourceOptions options = Pool(server);
        options.WriteObserver = bytes => writes.Enqueue(bytes.ToArray());
        await using var source = new MySqlSource(options);

        await RentAsync(source, c => SelectAsync(c, sql, 1, cancellationToken)).ConfigureAwait(false);

        writes.Clear();
        await RentAsync(source, c => SelectAsync(c, sql, 2, cancellationToken)).ConfigureAwait(false);
        byte[][] costs = [.. writes.Select(Commands)];
        Check.Equal(2, costs.Length, "writes of the first command after a used rent");
        Check.Equal(ComResetConnection, costs[0][0], "the first write's first command");
        Check.True(costs[0].Contains(ComStmtPrepare), "the statement is prepared again after the reset");
        Check.Equal(1, costs[1].Length, "commands of the second write");
        Check.Equal(ComStmtExecute, costs[1][0], "the second write is the execute");

        // A prepare whose command fails on its parameter count runs nothing: the rent owes no reset and keeps the
        // statement it cached.
        await RentAsync(
                source,
                async c =>
                    await Check
                        .ThrowsAsync<ArgumentException>(
                            async () => await c.CreateCommand(sql).ExecuteAsync(cancellationToken).ConfigureAwait(false),
                            "a command without its parameter"
                        )
                        .ConfigureAwait(false)
            )
            .ConfigureAwait(false);

        writes.Clear();
        await RentAsync(source, c => SelectAsync(c, sql, 3, cancellationToken)).ConfigureAwait(false);
        byte[] warm = Commands(Single(writes, "writes of a rent after one that ran nothing"));
        Check.Equal(1, warm.Length, "commands of that write");
        Check.Equal(ComStmtExecute, warm[0], "the write is the cached statement's execute");
    }

    // What the README documents: an idle connection keeps what its last session left until its next use; the per-rent
    // reset clears LAST_INSERT_ID(); and with global autocommit off, a lone INSERT after a reset still commits.
    public static async Task Mysql_resetting_documented_carry_over(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        string suffix = Guid.NewGuid().ToString("N")[..12];
        string lockName = $"rs_carry_{suffix}";
        string identity = $"rs_ai_{suffix}";
        string commits = $"rs_ac_{suffix}";
        await RunUnpooledAsync(
                server,
                cancellationToken,
                $"CREATE TABLE {identity} (id INT AUTO_INCREMENT PRIMARY KEY)",
                $"CREATE TABLE {commits} (a INT)"
            )
            .ConfigureAwait(false);
        try
        {
            await using (var source = new MySqlSource(Pool(server)))
            {
                await RentAsync(source, c => RunAsync(c, $"DO GET_LOCK('{lockName}', 0)", cancellationToken))
                    .ConfigureAwait(false);
                Check.Equal(
                    0L,
                    await FreeLockAsync(server, lockName, cancellationToken).ConfigureAwait(false),
                    "the lock while idle"
                );
                await RentAsync(source, c => RunAsync(c, "DO 1", cancellationToken)).ConfigureAwait(false);
                Check.Equal(
                    1L,
                    await FreeLockAsync(server, lockName, cancellationToken).ConfigureAwait(false),
                    "the lock after the next use"
                );

                await NextRentAsync(
                        source,
                        c => RunAsync(c, $"INSERT INTO {identity} () VALUES ()", cancellationToken),
                        async c =>
                            Check.Equal(
                                0L,
                                await NumberAsync(c, "SELECT LAST_INSERT_ID()", cancellationToken).ConfigureAwait(false),
                                "LAST_INSERT_ID() after the reset"
                            ),
                        cancellationToken
                    )
                    .ConfigureAwait(false);
            }

            await WithGlobalsAsync(
                    server,
                    ["autocommit"],
                    "SET GLOBAL autocommit = 0",
                    async () =>
                    {
                        await using var source = new MySqlSource(Pool(server));
                        await NextRentAsync(
                                source,
                                c => RunAsync(c, "DO 1", cancellationToken),
                                c => RunAsync(c, $"INSERT INTO {commits} VALUES (1)", cancellationToken),
                                cancellationToken
                            )
                            .ConfigureAwait(false);
                        Check.Equal(
                            1L,
                            await UnpooledNumberAsync(server, $"SELECT COUNT(*) FROM {commits}", cancellationToken)
                                .ConfigureAwait(false),
                            "a lone INSERT after a reset is committed under global autocommit off"
                        );
                    },
                    cancellationToken
                )
                .ConfigureAwait(false);
        }
        finally
        {
            await RunUnpooledAsync(
                    server,
                    CancellationToken.None,
                    $"DROP TABLE IF EXISTS {identity}",
                    $"DROP TABLE IF EXISTS {commits}"
                )
                .ConfigureAwait(false);
        }
    }

    // SET ROLE is undone, alone or followed by a failed statement; with activate_all_roles_on_login on, a reused
    // connection has the roles a fresh login gets.
    private static async Task RolesAsync(DatabaseServer server, CancellationToken cancellationToken)
    {
        await using (var source = new MySqlSource(Pool(server, "role_user")))
        {
            await NextRentAsync(
                    source,
                    c => RunAsync(c, "SET ROLE darkraise_extra", cancellationToken),
                    c => RoleIsAsync(c, "NONE", "a set role", cancellationToken),
                    cancellationToken
                )
                .ConfigureAwait(false);
            await NextRentAsync(
                    source,
                    async c =>
                    {
                        await RunAsync(c, "SET ROLE darkraise_extra", cancellationToken).ConfigureAwait(false);
                        Check.Equal(
                            1146,
                            await ErrorOfAsync(RunAsync(c, "SELECT * FROM rs_no_such_table", cancellationToken))
                                .ConfigureAwait(false),
                            "the statement after SET ROLE fails"
                        );
                    },
                    c => RoleIsAsync(c, "NONE", "a set role followed by a failed statement", cancellationToken),
                    cancellationToken
                )
                .ConfigureAwait(false);
        }

        await WithGlobalsAsync(
                server,
                ["activate_all_roles_on_login"],
                "SET GLOBAL activate_all_roles_on_login = ON",
                async () =>
                {
                    string fresh;
                    MySqlSourceOptions unpooled = MySqlServers.Options(server, "role_user");
                    unpooled.Pooling = false;
                    await using (var once = new MySqlSource(unpooled))
                    {
                        DatabaseConnection connection = await once.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
                        await using (connection.ConfigureAwait(false))
                        {
                            fresh = await TextAsync(connection, "SELECT CURRENT_ROLE()", cancellationToken).ConfigureAwait(false);
                        }
                    }

                    Check.True(
                        fresh.Contains("darkraise_extra", StringComparison.Ordinal),
                        $"a fresh login activates every role: {fresh}"
                    );
                    await using var source = new MySqlSource(Pool(server, "role_user"));
                    await NextRentAsync(
                            source,
                            c => RunAsync(c, "SET ROLE NONE", cancellationToken),
                            c => RoleIsAsync(c, fresh, "a reused connection's roles", cancellationToken),
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                },
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    // The reset takes the character set from the globals; the session setup it repeats restores utf8mb4.
    private static async Task CharacterSetsAsync(DatabaseServer server, CancellationToken cancellationToken)
    {
        const string text = "Grüße, 漢字";
        await WithGlobalsAsync(
                server,
                ["character_set_client", "character_set_connection", "character_set_results"],
                "SET GLOBAL character_set_client = latin1, character_set_connection = latin1, character_set_results = latin1",
                async () =>
                {
                    await using var source = new MySqlSource(Pool(server));
                    await NextRentAsync(
                            source,
                            c => RunAsync(c, "DO 1", cancellationToken),
                            async c =>
                            {
                                Check.Equal(
                                    text,
                                    await TextAsync(c, $"SELECT '{text}'", cancellationToken).ConfigureAwait(false),
                                    "a non-ASCII literal after a reset under latin1 globals"
                                );
                                DatabaseCommand command = c.CreateCommand("SELECT CONCAT(?, '')");
                                command.Parameters.Add(text);
                                RowReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                                await using (reader.ConfigureAwait(false))
                                {
                                    Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), "a row");
                                    Check.Equal(
                                        text,
                                        reader.GetString(0),
                                        "a non-ASCII parameter after a reset under latin1 globals"
                                    );
                                }
                            },
                            cancellationToken
                        )
                        .ConfigureAwait(false);
                },
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    // A backup lock left on a returned connection is held while it idles, and the next rent's first command frees it
    // (COM_RESET_CONNECTION releases it; UNLOCK INSTANCE needs BACKUP_ADMIN, so the reset does not send it).
    private static async Task BackupLockAsync(DatabaseServer server, string suffix, CancellationToken cancellationToken)
    {
        await using var source = new MySqlSource(Pool(server, "admin"));
        await RentAsync(source, c => RunAsync(c, "LOCK INSTANCE FOR BACKUP", cancellationToken)).ConfigureAwait(false);
        Check.True(
            await BackupLockHeldAsync(server, suffix, cancellationToken).ConfigureAwait(false),
            "the backup lock while idle"
        );
        await RentAsync(source, c => RunAsync(c, "DO 1", cancellationToken)).ConfigureAwait(false);
        Check.True(
            !await BackupLockHeldAsync(server, suffix, cancellationToken).ConfigureAwait(false),
            "the backup lock after the next rent's first command"
        );
    }

    // A14's next-rent clause: with the reset off, a driver transaction's one-shot isolation level, committed or rolled
    // back, does not reach the next rent of the same session.
    private static async Task PooledIsolationAsync(DatabaseServer server, CancellationToken cancellationToken)
    {
        string defaultIsolation = await DefaultIsolationAsync(server, cancellationToken).ConfigureAwait(false);
        MySqlSourceOptions options = Pool(server);
        options.ConnectionReset = false;
        await using var source = new MySqlSource(options);
        IsolationLevel[] levels =
        [
            IsolationLevel.Unspecified,
            IsolationLevel.ReadUncommitted,
            IsolationLevel.ReadCommitted,
            IsolationLevel.RepeatableRead,
            IsolationLevel.Serializable,
        ];
        foreach (IsolationLevel level in levels)
        {
            foreach (bool commit in (bool[])[true, false])
            {
                long session = 0;
                await RentAsync(
                        source,
                        async c =>
                        {
                            DatabaseTransaction transaction = await c.BeginTransactionAsync(level, cancellationToken)
                                .ConfigureAwait(false);
                            await using (transaction.ConfigureAwait(false))
                            {
                                session = await NumberAsync(c, "SELECT CONNECTION_ID()", cancellationToken).ConfigureAwait(false);
                                if (commit)
                                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                                else
                                    await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
                            }
                        }
                    )
                    .ConfigureAwait(false);
                await RentAsync(
                        source,
                        async c =>
                        {
                            Check.Equal(
                                session,
                                await NumberAsync(c, "SELECT CONNECTION_ID()", cancellationToken).ConfigureAwait(false),
                                $"the same session after {level} ({(commit ? "commit" : "rollback")})"
                            );
                            Check.Equal(
                                defaultIsolation,
                                (
                                    await TextAsync(c, "SELECT @@session.transaction_isolation", cancellationToken)
                                        .ConfigureAwait(false)
                                ).Replace('-', ' '),
                                $"the next rent's isolation level after {level} ({(commit ? "commit" : "rollback")})"
                            );
                        }
                    )
                    .ConfigureAwait(false);
            }
        }
    }

    private static MySqlSourceOptions Pool(DatabaseServer server, string? role = null)
    {
        MySqlSourceOptions options = MySqlServers.Options(server, role);
        options.MaximumPoolSize = 1;
        return options;
    }

    private static async Task RentAsync(MySqlSource source, Func<DatabaseConnection, Task> body)
    {
        DatabaseConnection connection = await source.OpenConnectionAsync().ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            await body(connection).ConfigureAwait(false);
        }
    }

    // One case: the first rent leaves state behind, the second runs on the same session and checks it is gone.
    private static async Task NextRentAsync(
        MySqlSource source,
        Func<DatabaseConnection, Task> leave,
        Func<DatabaseConnection, Task> check,
        CancellationToken cancellationToken
    )
    {
        long session = 0;
        await RentAsync(
                source,
                async c =>
                {
                    session = await NumberAsync(c, "SELECT CONNECTION_ID()", cancellationToken).ConfigureAwait(false);
                    await leave(c).ConfigureAwait(false);
                }
            )
            .ConfigureAwait(false);
        await RentAsync(
                source,
                async c =>
                {
                    await check(c).ConfigureAwait(false);
                    Check.Equal(
                        session,
                        await NumberAsync(c, "SELECT CONNECTION_ID()", cancellationToken).ConfigureAwait(false),
                        "the next rent runs on the same session"
                    );
                }
            )
            .ConfigureAwait(false);
    }

    private static async Task WithGlobalsAsync(
        DatabaseServer server,
        string[] names,
        string set,
        Func<Task> body,
        CancellationToken cancellationToken
    )
    {
        DatabaseConnection admin = await MySqlServers.Admin(server, cancellationToken).ConfigureAwait(false);
        await using (admin.ConfigureAwait(false))
        {
            var saved = new List<string>();
            foreach (string name in names)
                saved.Add(
                    await TextAsync(admin, $"SELECT CAST(@@global.{name} AS CHAR)", cancellationToken).ConfigureAwait(false)
                );
            await RunAsync(admin, set, cancellationToken).ConfigureAwait(false);
            try
            {
                await body().ConfigureAwait(false);
            }
            finally
            {
                for (int i = 0; i < names.Length; i++)
                {
                    string value = long.TryParse(saved[i], out _) ? saved[i] : $"'{saved[i]}'";
                    await RunAsync(admin, $"SET GLOBAL {names[i]} = {value}", CancellationToken.None).ConfigureAwait(false);
                }
            }
        }
    }

    private static async Task SelectAsync(
        DatabaseConnection connection,
        string sql,
        long value,
        CancellationToken cancellationToken
    )
    {
        DatabaseCommand command = connection.CreateCommand(sql);
        command.Parameters.Add(value);
        RowReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), $"{sql} returns a row");
            Check.Equal(value, reader.GetInt64(0), $"{sql} returns its parameter");
        }
    }

    private static async Task UserVariableIsNullAsync(
        DatabaseConnection connection,
        string what,
        CancellationToken cancellationToken
    ) =>
        Check.Equal(
            1L,
            await NumberAsync(connection, "SELECT @v IS NULL", cancellationToken).ConfigureAwait(false),
            $"{what} is gone"
        );

    private static async Task TemporaryTableGoneAsync(
        DatabaseConnection connection,
        string table,
        CancellationToken cancellationToken
    ) =>
        Check.Equal(
            1146,
            await ErrorOfAsync(RunAsync(connection, $"SELECT * FROM {table}", cancellationToken)).ConfigureAwait(false),
            "a temporary table is gone"
        );

    private static async Task RoleIsAsync(
        DatabaseConnection connection,
        string expected,
        string what,
        CancellationToken cancellationToken
    ) =>
        Check.Equal(
            expected,
            await TextAsync(connection, "SELECT CURRENT_ROLE()", cancellationToken).ConfigureAwait(false),
            $"the next renter's roles after {what}"
        );

    // The server's default isolation level, as events_transactions_current spells it.
    private static async Task<string> DefaultIsolationAsync(DatabaseServer server, CancellationToken cancellationToken)
    {
        MySqlSourceOptions options = MySqlServers.Options(server);
        options.Pooling = false;
        await using var source = new MySqlSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            return (
                await TextAsync(connection, "SELECT @@global.transaction_isolation", cancellationToken).ConfigureAwait(false)
            ).Replace('-', ' ');
        }
    }

    // The isolation level a driver transaction runs at, read from the performance schema inside it.
    private static async Task<string> TransactionIsolationAsync(
        DatabaseConnection connection,
        IsolationLevel level,
        bool commit,
        CancellationToken cancellationToken
    )
    {
        DatabaseTransaction transaction = await connection.BeginTransactionAsync(level, cancellationToken).ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            await RunAsync(connection, "DO 1", cancellationToken).ConfigureAwait(false);
            string isolation = await TextAsync(
                    connection,
                    "SELECT ISOLATION_LEVEL FROM performance_schema.events_transactions_current WHERE THREAD_ID = PS_CURRENT_THREAD_ID()",
                    cancellationToken
                )
                .ConfigureAwait(false);
            if (commit)
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            else
                await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return isolation;
        }
    }

    // Another session's DDL waits for the backup lock while any session holds it.
    private static async Task<bool> BackupLockHeldAsync(DatabaseServer server, string suffix, CancellationToken cancellationToken)
    {
        MySqlSourceOptions options = MySqlServers.Options(server);
        options.Pooling = false;
        await using var source = new MySqlSource(options);
        DatabaseConnection other = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (other.ConfigureAwait(false))
        {
            await RunAsync(other, "SET SESSION lock_wait_timeout = 1", cancellationToken).ConfigureAwait(false);
            int? error = await ErrorOfAsync(RunAsync(other, $"CREATE TABLE rs_backup_{suffix} (a INT)", cancellationToken))
                .ConfigureAwait(false);
            if (error is null)
                await RunAsync(other, $"DROP TABLE rs_backup_{suffix}", cancellationToken).ConfigureAwait(false);
            else
                Check.Equal(1205, error.Value, "another session's DDL fails only on the lock wait");
            return error is not null;
        }
    }

    private static Task<long> FreeLockAsync(DatabaseServer server, string name, CancellationToken cancellationToken) =>
        UnpooledNumberAsync(server, $"SELECT IS_FREE_LOCK('{name}')", cancellationToken);

    private static async Task<long> UnpooledNumberAsync(DatabaseServer server, string sql, CancellationToken cancellationToken)
    {
        MySqlSourceOptions options = MySqlServers.Options(server);
        options.Pooling = false;
        await using var source = new MySqlSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            return await NumberAsync(connection, sql, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task RunUnpooledAsync(
        DatabaseServer server,
        CancellationToken cancellationToken,
        params string[] statements
    )
    {
        MySqlSourceOptions options = MySqlServers.Options(server);
        options.Pooling = false;
        await using var source = new MySqlSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            foreach (string sql in statements)
                await RunAsync(connection, sql, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task RunAsync(DatabaseConnection connection, string sql, CancellationToken cancellationToken) =>
        await connection.CreateCommand(sql).ExecuteAsync(cancellationToken).ConfigureAwait(false);

    private static async Task<string> TextAsync(DatabaseConnection connection, string sql, CancellationToken cancellationToken)
    {
        RowReader reader = await connection.CreateCommand(sql).ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), $"{sql} returns a row");
            return reader.IsNull(0) ? "NULL" : reader.GetString(0);
        }
    }

    private static async Task<long> NumberAsync(DatabaseConnection connection, string sql, CancellationToken cancellationToken)
    {
        RowReader reader = await connection.CreateCommand(sql).ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), $"{sql} returns a row");
            return reader.GetInt64(0);
        }
    }

    private static async Task<int?> ErrorOfAsync(Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
            return null;
        }
        catch (DatabaseServerException e)
        {
            return e.ErrorNumber;
        }
    }

    private static byte[] Single(ConcurrentQueue<byte[]> writes, string what)
    {
        Check.Equal(1, writes.Count, what);
        return writes.First();
    }

    // The command byte of each packet in one write.
    private static byte[] Commands(byte[] write)
    {
        var commands = new List<byte>();
        for (int position = 0; position + 4 < write.Length; )
        {
            commands.Add(write[position + 4]);
            position += 4 + (write[position] | (write[position + 1] << 8) | (write[position + 2] << 16));
        }

        return [.. commands];
    }
}
#endif

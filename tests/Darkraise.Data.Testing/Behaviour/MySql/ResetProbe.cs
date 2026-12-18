#if DATA_DRIVER_MYSQL
using System.Diagnostics;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Data.Drivers.MySql.Protocol;

namespace Darkraise.Data.Testing.Behaviour.MySql;

// The riskiest assumption's probe (spec §Riskiest assumption, §3.4, §3.5): what the session-state tracker reports,
// what COM_RESET_CONNECTION keeps, and how a killed SLEEP ends, on each server. Findings the spec leaves open are
// written to standard error, which the test log keeps.
public static class ResetProbe
{
    private const byte ComQuery = 0x03;
    private const byte ComSetOption = 0x1B;
    private const byte ComResetConnection = 0x1F;

    private static readonly string[] CallerTransactionStatements = ["START TRANSACTION", "BEGIN"];

    private static readonly string[] AdminGlobals =
    [
        "activate_all_roles_on_login",
        "autocommit",
        "init_connect",
        "character_set_client",
        "character_set_connection",
        "character_set_results",
    ];

    public static async Task Mysql_reset_probe_driver_statements_leave_no_mark(
        DatabaseServer server,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(server);
        // With no cache every statement is prepared cold, executed once and closed, the close leading the next write.
        MySqlConnection uncached = await OpenAsync(server, null, cancellationToken, maxAutoPrepare: 0).ConfigureAwait(false);
        await using (uncached.ConfigureAwait(false))
        {
            await RunAsync(uncached, "DO 2", cancellationToken).ConfigureAwait(false);
            Check.True(!Marked(uncached.LastSessionState), $"a cold prepare's first execute is unmarked: {Describe(uncached)}");
            await RunAsync(uncached, "DO 1", cancellationToken).ConfigureAwait(false);
            Check.True(!Marked(uncached.LastSessionState), $"a close and a cold prepare leave no mark: {Describe(uncached)}");
        }

        MySqlConnection connection = await OpenAsync(server, null, cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            await RunAsync(connection, "DO 1", cancellationToken).ConfigureAwait(false);
            (string What, byte[] Packets)[] driverWrites =
            [
                ("the wrap's opening", Raw(Query("SET autocommit=0"), Query("START TRANSACTION"))),
                ("the wrap's commit", Raw(Query("COMMIT"), Query("SET autocommit=1"))),
                ("ROLLBACK", Raw(Query("ROLLBACK"))),
                ("COM_SET_OPTION on then off", Raw(SetOption(0), SetOption(1))),
                ("the session setup's write", Raw(Query(SessionSetup.Names), Query(SessionSetup.Settings))),
                // UNLOCK INSTANCE ends in 1227 for an account without BACKUP_ADMIN, so it leaves the reset (spec §3.5).
                ("the clean reset", Raw(Query("UNLOCK TABLES"), Query("DO RELEASE_ALL_LOCKS()"), Query("SET ROLE DEFAULT"))),
            ];
            foreach ((string what, byte[] packets) in driverWrites)
            {
                await connection.SendRawForTestAsync(packets, cancellationToken).ConfigureAwait(false);
                await RunAsync(connection, "DO 1", cancellationToken).ConfigureAwait(false);
                Check.True(
                    !Marked(connection.LastSessionState),
                    $"{what} leaves no mark on the next answer: {Describe(connection)}"
                );
            }
        }
    }

    public static async Task Mysql_reset_probe_caller_changes_are_tracked(
        DatabaseServer server,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(server);
        MySqlConnection setup = await OpenAsync(server, null, cancellationToken).ConfigureAwait(false);
        await using (setup.ConfigureAwait(false))
        {
            await RunAsync(setup, "DROP PROCEDURE IF EXISTS probe_set_v", cancellationToken).ConfigureAwait(false);
            await RunAsync(setup, "DROP PROCEDURE IF EXISTS probe_set_v_signal", cancellationToken).ConfigureAwait(false);
            await RunAsync(setup, "CREATE PROCEDURE probe_set_v() SET @v = 1", cancellationToken).ConfigureAwait(false);
            await RunAsync(
                    setup,
                    "CREATE PROCEDURE probe_set_v_signal() BEGIN SET @v = 1; SIGNAL SQLSTATE '45000'; END",
                    cancellationToken
                )
                .ConfigureAwait(false);
        }

        try
        {
            string[][] tracked =
            [
                ["SET SESSION sql_mode=''"],
                ["SET @v=1"],
                ["CREATE TEMPORARY TABLE probe_temporary(a INT)"],
                ["PREPARE s FROM 'SELECT 1'"],
                ["SET NAMES latin1"],
                ["SET SESSION session_track_system_variables='*'"],
                ["CALL probe_set_v()"],
            ];
            foreach (string[] statements in tracked)
            {
                MySqlConnection connection = await RunOnNewAsync(server, null, statements, cancellationToken)
                    .ConfigureAwait(false);
                await using (connection.ConfigureAwait(false))
                {
                    Check.True(StateChanged(connection), $"{statements[^1]} is tracked: {Describe(connection)}");
                }
            }

            MySqlConnection use = await RunOnNewAsync(server, null, ["USE information_schema"], cancellationToken)
                .ConfigureAwait(false);
            await using (use.ConfigureAwait(false))
            {
                Check.True(
                    use.LastSessionState.Any(e => e.Type == SessionTrack.Schema && e.ReadString() == "information_schema"),
                    $"USE yields a schema entry: {Describe(use)}"
                );
            }

            // Spec §Riskiest assumption: these send the design to §3.5's fallback (ruled for Task 10, item 1).
            string[][] untracked =
            [
                ["SELECT @v := 1"],
                ["SET TRANSACTION ISOLATION LEVEL SERIALIZABLE"],
                ["CREATE TEMPORARY TABLE probe_handler(a INT)", "HANDLER probe_handler OPEN"],
                ["SET SESSION session_track_state_change=OFF"],
            ];
            foreach (string[] statements in untracked)
            {
                MySqlConnection connection = await RunOnNewAsync(server, null, statements, cancellationToken)
                    .ConfigureAwait(false);
                await using (connection.ConfigureAwait(false))
                {
                    Finding(server, $"untracked {statements[^1]}: {Describe(connection)}");
                    Check.True(
                        !StateChanged(connection),
                        $"{statements[^1]} carries no state-change entry: {Describe(connection)}"
                    );
                }
            }

            MySqlConnection script = await OpenAsync(server, null, cancellationToken).ConfigureAwait(false);
            await using (script.ConfigureAwait(false))
            {
                await script.QueryTextAsync("SELECT @v := 2", cancellationToken).ConfigureAwait(false);
                Finding(server, $"untracked SELECT @v := 2 over COM_QUERY: {Describe(script)}");
                Check.True(
                    !StateChanged(script),
                    $"SELECT @v := 2 over COM_QUERY carries no state-change entry: {Describe(script)}"
                );
            }

            await WithTableAsync(
                    server,
                    "probe_handler_table",
                    "CREATE TABLE probe_handler_table (a INT)",
                    null,
                    async () =>
                    {
                        MySqlConnection handler = await RunOnNewAsync(
                                server,
                                null,
                                ["HANDLER probe_handler_table OPEN"],
                                cancellationToken
                            )
                            .ConfigureAwait(false);
                        await using (handler.ConfigureAwait(false))
                        {
                            Finding(server, $"untracked HANDLER OPEN on a regular table: {Describe(handler)}");
                            Check.True(
                                !StateChanged(handler),
                                $"HANDLER OPEN on a regular table carries no state-change entry: {Describe(handler)}"
                            );
                            await RunAsync(handler, "HANDLER probe_handler_table CLOSE", cancellationToken).ConfigureAwait(false);
                        }
                    }
                )
                .ConfigureAwait(false);

            MySqlConnection role = await RunOnNewAsync(server, "role_user", ["SET ROLE darkraise_extra"], cancellationToken)
                .ConfigureAwait(false);
            await using (role.ConfigureAwait(false))
            {
                Finding(server, $"SET ROLE darkraise_extra: {Describe(role)}");
            }

            MySqlConnection failing = await OpenAsync(server, null, cancellationToken).ConfigureAwait(false);
            await using (failing.ConfigureAwait(false))
            {
                DatabaseServerException? signal = null;
                try
                {
                    await RunAsync(failing, "CALL probe_set_v_signal()", cancellationToken).ConfigureAwait(false);
                }
                catch (DatabaseServerException e)
                {
                    signal = e;
                }

                Check.True(signal?.SqlState == "45000", "CALL probe_set_v_signal() ends in its SIGNAL");
                await RunAsync(failing, "DO 1", cancellationToken).ConfigureAwait(false);
                Finding(server, $"after a state change then an ERR, the next answer's entries: {Describe(failing)}");
            }
        }
        finally
        {
            MySqlConnection cleanup = await OpenAsync(server, null, CancellationToken.None).ConfigureAwait(false);
            await using (cleanup.ConfigureAwait(false))
            {
                await RunAsync(cleanup, "DROP PROCEDURE IF EXISTS probe_set_v", CancellationToken.None).ConfigureAwait(false);
                await RunAsync(cleanup, "DROP PROCEDURE IF EXISTS probe_set_v_signal", CancellationToken.None)
                    .ConfigureAwait(false);
            }
        }
    }

    public static async Task Mysql_reset_probe_reset_connection_effects(
        DatabaseServer server,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(server);
        MySqlConnection connection = await OpenAsync(server, null, cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            await RunAsync(connection, "SET NAMES latin1", cancellationToken).ConfigureAwait(false);
            await RunAsync(connection, "SET autocommit=0", cancellationToken).ConfigureAwait(false);
            await RunAsync(connection, "USE information_schema", cancellationToken).ConfigureAwait(false);
            await connection.SendRawForTestAsync(Raw([ComResetConnection]), cancellationToken).ConfigureAwait(false);

            Check.Equal(
                await TextAsync(connection, "SELECT @@global.character_set_client", cancellationToken).ConfigureAwait(false),
                await TextAsync(connection, "SELECT @@character_set_client", cancellationToken).ConfigureAwait(false),
                "the character set after the reset is the global one"
            );
            Check.Equal(
                "information_schema",
                await TextAsync(connection, "SELECT DATABASE()", cancellationToken).ConfigureAwait(false),
                "the reset keeps the default database"
            );
            Check.Equal(
                1L,
                await NumberAsync(connection, "SELECT @@autocommit = @@global.autocommit", cancellationToken)
                    .ConfigureAwait(false),
                "autocommit after the reset is the global one"
            );
        }

        MySqlConnection roles = await OpenAsync(server, "role_user", cancellationToken).ConfigureAwait(false);
        await using (roles.ConfigureAwait(false))
        {
            await RunAsync(roles, "SET ROLE darkraise_extra", cancellationToken).ConfigureAwait(false);
            await roles.SendRawForTestAsync(Raw([ComResetConnection]), cancellationToken).ConfigureAwait(false);
            string role = await TextAsync(roles, "SELECT CURRENT_ROLE()", cancellationToken).ConfigureAwait(false);
            Check.True(
                role.Contains("darkraise_extra", StringComparison.Ordinal),
                $"COM_RESET_CONNECTION keeps the active role: {role}"
            );
            await RunAsync(roles, "SET ROLE DEFAULT", cancellationToken).ConfigureAwait(false);
            Check.Equal(
                "NONE",
                await TextAsync(roles, "SELECT CURRENT_ROLE()", cancellationToken).ConfigureAwait(false),
                "SET ROLE DEFAULT after the reset clears the role"
            );
        }

        MySqlConnection admin = await OpenAsync(server, "admin", cancellationToken).ConfigureAwait(false);
        await using (admin.ConfigureAwait(false))
        {
            await RunAsync(admin, "LOCK INSTANCE FOR BACKUP", cancellationToken).ConfigureAwait(false);
            try
            {
                Check.True(await BackupLockHeldAsync(server, cancellationToken).ConfigureAwait(false), "the backup lock is held");
                await admin.SendRawForTestAsync(Raw([ComResetConnection]), cancellationToken).ConfigureAwait(false);
                Check.True(
                    !await BackupLockHeldAsync(server, cancellationToken).ConfigureAwait(false),
                    "COM_RESET_CONNECTION releases the backup lock"
                );
            }
            finally
            {
                await RunAsync(admin, "UNLOCK INSTANCE", CancellationToken.None).ConfigureAwait(false);
            }
        }

        await FallbackResetClearsUntrackedChangesAsync(server, cancellationToken).ConfigureAwait(false);
    }

    // Spec §3.5's fallback, ruled for Task 10 (item 1): COM_RESET_CONNECTION and the session setup's write clear the
    // caller changes the tracker does not report.
    private static async Task FallbackResetClearsUntrackedChangesAsync(DatabaseServer server, CancellationToken cancellationToken)
    {
        await WithTableAsync(
                server,
                "probe_reset",
                "CREATE TABLE probe_reset (id INT AUTO_INCREMENT PRIMARY KEY)",
                null,
                async () =>
                {
                    MySqlConnection connection = await OpenAsync(server, null, cancellationToken).ConfigureAwait(false);
                    await using (connection.ConfigureAwait(false))
                    {
                        await RunAsync(connection, "SELECT @v := 1", cancellationToken).ConfigureAwait(false);
                        await RunAsync(connection, "INSERT INTO probe_reset () VALUES ()", cancellationToken)
                            .ConfigureAwait(false);
                        await RunAsync(connection, "HANDLER probe_reset OPEN", cancellationToken).ConfigureAwait(false);
                        await RunAsync(connection, "HANDLER probe_reset READ FIRST", cancellationToken).ConfigureAwait(false);
                        await RunAsync(connection, "SET SESSION session_track_state_change=OFF", cancellationToken)
                            .ConfigureAwait(false);
                        Check.Equal(
                            1L,
                            await NumberAsync(
                                    connection,
                                    "SELECT @v = 1 AND LAST_INSERT_ID() > 0 AND @@session_track_state_change = 0",
                                    cancellationToken
                                )
                                .ConfigureAwait(false),
                            "the changes are in effect before the reset"
                        );
                        await RunAsync(connection, "SET TRANSACTION ISOLATION LEVEL SERIALIZABLE", cancellationToken)
                            .ConfigureAwait(false);

                        await connection
                            .SendRawForTestAsync(
                                Raw([ComResetConnection], Query(SessionSetup.Names), Query(SessionSetup.Settings)),
                                cancellationToken
                            )
                            .ConfigureAwait(false);

                        await connection
                            .SendRawForTestAsync(Raw(Query("START TRANSACTION")), cancellationToken)
                            .ConfigureAwait(false);
                        await RunAsync(connection, "DO 1", cancellationToken).ConfigureAwait(false);
                        string isolation = await TextAsync(
                                connection,
                                "SELECT ISOLATION_LEVEL FROM performance_schema.events_transactions_current WHERE THREAD_ID = PS_CURRENT_THREAD_ID()",
                                cancellationToken
                            )
                            .ConfigureAwait(false);
                        string session = await TextAsync(connection, "SELECT @@session.transaction_isolation", cancellationToken)
                            .ConfigureAwait(false);
                        await connection.SendRawForTestAsync(Raw(Query("ROLLBACK")), cancellationToken).ConfigureAwait(false);
                        Check.Equal(
                            session,
                            isolation.Replace(' ', '-'),
                            "a one-shot isolation level does not survive the reset"
                        );

                        Check.Equal(
                            1L,
                            await NumberAsync(connection, "SELECT @v IS NULL", cancellationToken).ConfigureAwait(false),
                            "a user variable set by an assignment does not survive the reset"
                        );
                        Check.Equal(
                            1L,
                            await NumberAsync(connection, "SELECT LAST_INSERT_ID() = 0", cancellationToken).ConfigureAwait(false),
                            "LAST_INSERT_ID() is 0 after the reset"
                        );
                        Check.Equal(
                            1L,
                            await NumberAsync(connection, "SELECT @@session_track_state_change = 1", cancellationToken)
                                .ConfigureAwait(false),
                            "state tracking is on again after the reset"
                        );
                        Check.Equal(
                            1109,
                            await ErrorOfAsync(RunAsync(connection, "HANDLER probe_reset READ FIRST", cancellationToken))
                                .ConfigureAwait(false),
                            "an open HANDLER does not survive the reset"
                        );
                    }
                }
            )
            .ConfigureAwait(false);
    }

    public static async Task Mysql_reset_probe_transaction_tracker_strings(
        DatabaseServer server,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(server);
        await WithTableAsync(
                server,
                "probe_deadlock",
                "CREATE TABLE probe_deadlock (id INT PRIMARY KEY, v INT NOT NULL)",
                "INSERT INTO probe_deadlock VALUES (1, 0), (2, 0)",
                async () =>
                {
                    MySqlConnection first = await OpenAsync(server, null, cancellationToken).ConfigureAwait(false);
                    MySqlConnection second = await OpenAsync(server, null, cancellationToken).ConfigureAwait(false);
                    await using (first.ConfigureAwait(false))
                    await using (second.ConfigureAwait(false))
                    {
                        foreach (MySqlConnection connection in new[] { first, second })
                        {
                            await connection
                                .SendRawForTestAsync(
                                    Raw(Query("SET autocommit=0"), Query("START TRANSACTION")),
                                    cancellationToken
                                )
                                .ConfigureAwait(false);
                        }

                        await RunAsync(first, "UPDATE probe_deadlock SET v = v + 1 WHERE id = 1", cancellationToken)
                            .ConfigureAwait(false);
                        await RunAsync(second, "UPDATE probe_deadlock SET v = v + 1 WHERE id = 2", cancellationToken)
                            .ConfigureAwait(false);
                        Task blocked = RunAsync(first, "UPDATE probe_deadlock SET v = v + 1 WHERE id = 2", cancellationToken);
                        await Task.Delay(500, cancellationToken).ConfigureAwait(false);
                        Task<int?> other = ErrorOfAsync(
                            RunAsync(second, "UPDATE probe_deadlock SET v = v + 1 WHERE id = 1", cancellationToken)
                        );
                        int? firstError = await ErrorOfAsync(blocked).ConfigureAwait(false);
                        int? secondError = await other.ConfigureAwait(false);
                        Check.True(
                            (firstError, secondError) is (1213, null) or (null, 1213),
                            $"one of the two ends in a deadlock (1213): {firstError}, {secondError}"
                        );
                        MySqlConnection victim = firstError == 1213 ? first : second;
                        MySqlConnection survivor = firstError == 1213 ? second : first;
                        await RunAsync(victim, "DO 1", cancellationToken).ConfigureAwait(false);
                        Finding(server, $"after a real 1213: {Describe(victim)}");
                        Check.True(Gone(victim), $"the driver transaction is gone after 1213: {Describe(victim)}");
                        await survivor
                            .SendRawForTestAsync(Raw(Query("ROLLBACK"), Query("SET autocommit=1")), cancellationToken)
                            .ConfigureAwait(false);
                        await victim
                            .SendRawForTestAsync(Raw(Query("ROLLBACK"), Query("SET autocommit=1")), cancellationToken)
                            .ConfigureAwait(false);
                    }

                    MySqlConnection ddl = await OpenAsync(server, null, cancellationToken).ConfigureAwait(false);
                    await using (ddl.ConfigureAwait(false))
                    {
                        await ddl.SendRawForTestAsync(
                                Raw(Query("SET autocommit=0"), Query("START TRANSACTION")),
                                cancellationToken
                            )
                            .ConfigureAwait(false);
                        await RunAsync(ddl, "UPDATE probe_deadlock SET v = v + 1 WHERE id = 1", cancellationToken)
                            .ConfigureAwait(false);
                        int? exists = await ErrorOfAsync(RunAsync(ddl, "CREATE TABLE probe_deadlock (a INT)", cancellationToken))
                            .ConfigureAwait(false);
                        Check.Equal(1050, exists, "CREATE TABLE of an existing table");
                        await RunAsync(ddl, "DO 1", cancellationToken).ConfigureAwait(false);
                        Finding(server, $"after a failed CREATE TABLE (1050): {Describe(ddl)}");
                        Check.True(Gone(ddl), $"the driver transaction is gone after a failed DDL: {Describe(ddl)}");
                        await ddl.SendRawForTestAsync(Raw(Query("ROLLBACK"), Query("SET autocommit=1")), cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
            )
            .ConfigureAwait(false);

        MySqlConnection xa = await OpenAsync(server, null, cancellationToken).ConfigureAwait(false);
        await using (xa.ConfigureAwait(false))
        {
            await RunAsync(xa, "XA START 'probe'", cancellationToken).ConfigureAwait(false);
            bool inTransaction = (xa.StatusFlags & ServerStatus.InTransaction) != 0;
            await RunAsync(xa, "XA END 'probe'", cancellationToken).ConfigureAwait(false);
            await RunAsync(xa, "XA ROLLBACK 'probe'", cancellationToken).ConfigureAwait(false);
            Check.True(inTransaction, "XA START sets SERVER_STATUS_IN_TRANS");
        }
    }

    public static async Task Mysql_reset_probe_caller_start_transaction_inside_driver_transaction(
        DatabaseServer server,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(server);
        await WithTableAsync(
                server,
                "probe_rows",
                "CREATE TABLE probe_rows (a INT)",
                null,
                async () =>
                {
                    foreach (string statement in CallerTransactionStatements)
                    {
                        MySqlConnection connection = await OpenAsync(server, null, cancellationToken).ConfigureAwait(false);
                        await using (connection.ConfigureAwait(false))
                        {
                            await connection
                                .SendRawForTestAsync(
                                    Raw(Query("SET autocommit=0"), Query("START TRANSACTION")),
                                    cancellationToken
                                )
                                .ConfigureAwait(false);
                            await RunAsync(connection, "INSERT INTO probe_rows VALUES (1)", cancellationToken)
                                .ConfigureAwait(false);
                            string before = Describe(connection);
                            await RunAsync(connection, statement, cancellationToken).ConfigureAwait(false);
                            Finding(
                                server,
                                $"the caller's {statement} inside a driver transaction: before {before}; after {Describe(connection)}"
                            );
                            await connection
                                .SendRawForTestAsync(Raw(Query("ROLLBACK"), Query("SET autocommit=1")), cancellationToken)
                                .ConfigureAwait(false);
                        }
                    }
                }
            )
            .ConfigureAwait(false);
    }

    public static async Task Mysql_reset_probe_sleep_forms(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        await WithTableAsync(
                server,
                "probe_one",
                "CREATE TABLE probe_one (a INT)",
                "INSERT INTO probe_one VALUES (1)",
                async () =>
                {
                    MySqlConnection sleeper = await OpenAsync(server, null, cancellationToken).ConfigureAwait(false);
                    MySqlConnection killer = await OpenAsync(server, null, cancellationToken).ConfigureAwait(false);
                    await using (sleeper.ConfigureAwait(false))
                    await using (killer.ConfigureAwait(false))
                    {
                        var clock = Stopwatch.StartNew();
                        Task<long> bare = NumberAsync(sleeper, "SELECT SLEEP(10)", cancellationToken);
                        await KillAfterAsync(killer, sleeper, cancellationToken).ConfigureAwait(false);
                        Check.Equal(1L, await bare.ConfigureAwait(false), "a killed bare SELECT SLEEP(10) returns 1");
                        Check.True(clock.Elapsed < TimeSpan.FromSeconds(8), "the bare SLEEP ends at the kill");

                        clock.Restart();
                        Task<int?> part = ErrorOfAsync(
                            NumberAsync(sleeper, "SELECT 1 FROM probe_one WHERE SLEEP(10) = 0", cancellationToken)
                        );
                        await KillAfterAsync(killer, sleeper, cancellationToken).ConfigureAwait(false);
                        Check.Equal(1317, await part.ConfigureAwait(false), "a killed SLEEP in a WHERE clause ends in 1317");
                        Check.True(clock.Elapsed < TimeSpan.FromSeconds(8), "the WHERE-clause SLEEP ends at the kill");
                    }
                }
            )
            .ConfigureAwait(false);
    }

    public static async Task Mysql_reset_probe_preconditions(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        MySqlConnection admin = await OpenAsync(server, "admin", cancellationToken).ConfigureAwait(false);
        await using (admin.ConfigureAwait(false))
        {
            // Each global is set to its own value: the privilege is proven and nothing needs restoring.
            foreach (string global in AdminGlobals)
            {
                await RunAsync(admin, $"SET GLOBAL {global} = @@global.{global}", cancellationToken).ConfigureAwait(false);
            }

            await RunAsync(admin, "LOCK INSTANCE FOR BACKUP", cancellationToken).ConfigureAwait(false);
            await RunAsync(admin, "UNLOCK INSTANCE", cancellationToken).ConfigureAwait(false);
        }

        MySqlConnection plain = await OpenAsync(server, "sha2_plain", cancellationToken).ConfigureAwait(false);
        await using (plain.ConfigureAwait(false))
        {
            // Spec §3.5: an account without BACKUP_ADMIN cannot run UNLOCK INSTANCE, so it leaves both resets.
            Check.Equal(
                1227,
                await ErrorOfAsync(RunAsync(plain, "UNLOCK INSTANCE", cancellationToken)).ConfigureAwait(false),
                "UNLOCK INSTANCE without BACKUP_ADMIN"
            );
        }

        MySqlConnection connection = await OpenAsync(server, null, cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            await connection.SendRawForTestAsync(Raw(Query("START TRANSACTION")), cancellationToken).ConfigureAwait(false);
            await RunAsync(connection, "DO 1", cancellationToken).ConfigureAwait(false);
            long rows = await NumberAsync(
                    connection,
                    "SELECT COUNT(*) FROM performance_schema.events_transactions_current WHERE THREAD_ID = PS_CURRENT_THREAD_ID()",
                    cancellationToken
                )
                .ConfigureAwait(false);
            await connection.SendRawForTestAsync(Raw(Query("ROLLBACK")), cancellationToken).ConfigureAwait(false);
            Check.Equal(1L, rows, "events_transactions_current has the session's row");
        }
    }

    private static async Task<MySqlConnection> OpenAsync(
        DatabaseServer server,
        string? role,
        CancellationToken cancellationToken,
        int maxAutoPrepare = 64
    )
    {
        MySqlSourceOptions options = MySqlServers.Options(server, role);
        options.MaxAutoPrepare = maxAutoPrepare;
        options.Pooling = false;
        await using var source = new MySqlSource(options);
        return (MySqlConnection)await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
    }

    // A failure names its statement; a server error stays a DatabaseServerException, which ErrorOfAsync reads.
    private static async Task RunAsync(MySqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        try
        {
            await connection.CreateCommand(sql).ExecuteAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DatabaseProtocolException e)
        {
            throw new InvalidOperationException($"{sql}: {e.Message}", e);
        }
        catch (DatabaseServerException e)
        {
            Console.Error.WriteLine($"reset probe: {sql} ended in {e.ErrorNumber}");
            throw;
        }
    }

    private static async Task<string> TextAsync(MySqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using RowReader reader = await connection
            .CreateCommand(sql)
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);
        Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), $"{sql} returns a row");
        return reader.IsNull(0) ? "NULL" : reader.GetString(0);
    }

    private static async Task<long> NumberAsync(MySqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using RowReader reader = await connection
            .CreateCommand(sql)
            .ExecuteReaderAsync(cancellationToken)
            .ConfigureAwait(false);
        Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), $"{sql} returns a row");
        long value = reader.GetInt64(0);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) { }
        return value;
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

    private static async Task KillAfterAsync(MySqlConnection killer, MySqlConnection target, CancellationToken cancellationToken)
    {
        await Task.Delay(1000, cancellationToken).ConfigureAwait(false);
        await RunAsync(killer, $"KILL QUERY {target.ConnectionId}", cancellationToken).ConfigureAwait(false);
    }

    // A DDL statement of another session waits for the backup lock while any session holds it.
    private static async Task<bool> BackupLockHeldAsync(DatabaseServer server, CancellationToken cancellationToken)
    {
        MySqlConnection other = await OpenAsync(server, null, cancellationToken).ConfigureAwait(false);
        await using (other.ConfigureAwait(false))
        {
            await RunAsync(other, "SET SESSION lock_wait_timeout = 1", cancellationToken).ConfigureAwait(false);
            int? error = await ErrorOfAsync(RunAsync(other, "CREATE TABLE probe_backup (a INT)", cancellationToken))
                .ConfigureAwait(false);
            if (error is null)
            {
                await RunAsync(other, "DROP TABLE probe_backup", cancellationToken).ConfigureAwait(false);
            }
            else
            {
                Check.Equal(1205, error.Value, "another session's DDL fails only on the lock wait");
            }

            return error is not null;
        }
    }

    private static async Task WithTableAsync(DatabaseServer server, string table, string create, string? fill, Func<Task> body)
    {
        MySqlConnection setup = await OpenAsync(server, null, CancellationToken.None).ConfigureAwait(false);
        await using (setup.ConfigureAwait(false))
        {
            await RunAsync(setup, $"DROP TABLE IF EXISTS {table}", CancellationToken.None).ConfigureAwait(false);
            await RunAsync(setup, create, CancellationToken.None).ConfigureAwait(false);
            if (fill is not null)
                await RunAsync(setup, fill, CancellationToken.None).ConfigureAwait(false);
            try
            {
                await body().ConfigureAwait(false);
            }
            finally
            {
                await RunAsync(setup, $"DROP TABLE IF EXISTS {table}", CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    // Spec §3.5's dirty test: a state-change entry, whose data is the raw byte '1', or a schema entry.
    private static bool Marked(IEnumerable<SessionStateEntry> entries) =>
        entries.Any(e => IsStateChange(e) || e.Type == SessionTrack.Schema);

    private static bool StateChanged(MySqlConnection connection) => connection.LastSessionState.Any(IsStateChange);

    private static bool IsStateChange(SessionStateEntry entry) =>
        entry.Type == SessionTrack.StateChange && entry.Data.Span.SequenceEqual("1"u8);

    private static async Task<MySqlConnection> RunOnNewAsync(
        DatabaseServer server,
        string? role,
        string[] statements,
        CancellationToken cancellationToken
    )
    {
        MySqlConnection connection = await OpenAsync(server, role, cancellationToken).ConfigureAwait(false);
        try
        {
            foreach (string statement in statements)
            {
                await RunAsync(connection, statement, cancellationToken).ConfigureAwait(false);
            }

            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    // Spec §3.4's lost state: no SERVER_STATUS_IN_TRANS, or a transaction-state entry other than an explicit one.
    private static bool Gone(MySqlConnection connection) =>
        (connection.StatusFlags & ServerStatus.InTransaction) == 0
        || connection.LastSessionState.Any(e => e.Type == SessionTrack.TransactionState && !e.ReadString().StartsWith('T'));

    private static string Describe(MySqlConnection connection)
    {
        var text = new StringBuilder();
        text.Append("status 0x").Append(connection.StatusFlags.ToString("x4", System.Globalization.CultureInfo.InvariantCulture));
        foreach (SessionStateEntry entry in connection.LastSessionState)
        {
            text.Append(", ").Append(entry.Type).Append('=');
            text.Append(Convert.ToHexString(entry.Data.Span));
        }

        return text.ToString();
    }

    private static void Finding(DatabaseServer server, string finding) =>
        Console.Error.WriteLine($"reset probe {server.Id}: {finding}");

    private static byte[] Query(string sql) => [ComQuery, .. Encoding.UTF8.GetBytes(sql)];

    private static byte[] SetOption(ushort option) => [ComSetOption, (byte)option, (byte)(option >> 8)];

    // Each payload as one command packet (sequence id 0), all in one write.
    private static byte[] Raw(params byte[][] payloads)
    {
        var packets = new List<byte>();
        foreach (byte[] payload in payloads)
        {
            packets.AddRange([(byte)payload.Length, (byte)(payload.Length >> 8), (byte)(payload.Length >> 16), 0]);
            packets.AddRange(payload);
        }

        return [.. packets];
    }
}
#endif

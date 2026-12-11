#if DATA_DRIVER_POSTGRES
using System.Data;
using System.Diagnostics;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

// What PostgreSQL does with the system column xmin, the keyed UPDATE ... FROM and DELETE ... USING forms and named
// savepoints, which concurrency tokens, bulk statements and user savepoints rely on (spec §5, probes P1 to P6).
// A probe that changes rows runs in a transaction it rolls back, except the lock probe, which needs two sessions.
public static class ConcurrencyProbes
{
    private static string Table(string schema) =>
        $"CREATE TABLE {schema}.t (id int PRIMARY KEY, n int NOT NULL, m int NOT NULL DEFAULT 0)";

    public static async Task Xid_casts_on_the_wire(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await TableAsync(server, "INSERT INTO t (id, n) VALUES (1, 0)", cancellation)
            .ConfigureAwait(false);
        DatabaseConnection connection = await scope.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            Check.Equal(
                "42846",
                await FailsAsync(connection, "SELECT xmin::bigint FROM t", null, cancellation).ConfigureAwait(false),
                "xid cast straight to bigint"
            );
            Check.Equal(
                "42846",
                await FailsAsync(connection, "SELECT id FROM t WHERE xmin = $1::xid", p => p.Add(1L), cancellation)
                    .ConfigureAwait(false),
                "an Int64 parameter cast straight to xid"
            );

            long version = await Int64Async(connection, "SELECT xmin::text::bigint FROM t", null, cancellation)
                .ConfigureAwait(false);
            Check.True(version > 0, "xmin read through text is above 0");

            // Three runs of one text: the third is a prepared execution, so the binary Int64 is bound to a prepared
            // statement as well as to a fresh one.
            for (int run = 0; run < 3; run++)
            {
                Check.Equal(
                    1,
                    await RowsAsync(connection, "SELECT id FROM t WHERE xmin = $1::text::xid", p => p.Add(version), cancellation)
                        .ConfigureAwait(false),
                    $"= with the row's value, run {run}"
                );
                Check.Equal(
                    1,
                    await RowsAsync(
                            connection,
                            "SELECT id FROM t WHERE xmin IS NOT DISTINCT FROM $1::text::xid",
                            p => p.Add(version),
                            cancellation
                        )
                        .ConfigureAwait(false),
                    $"IS NOT DISTINCT FROM with the row's value, run {run}"
                );
                Check.Equal(
                    0,
                    await RowsAsync(
                            connection,
                            "SELECT id FROM t WHERE xmin = $1::text::xid",
                            p => p.Add(version + 1),
                            cancellation
                        )
                        .ConfigureAwait(false),
                    $"= with another value, run {run}"
                );
            }
        }
    }

    public static async Task Row_version_statements(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await TableAsync(server, "INSERT INTO t (id, n) VALUES (1, 0)", cancellation)
            .ConfigureAwait(false);
        DatabaseConnection connection = await scope.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            const string Update = "UPDATE t SET n = $1 WHERE id = $2 AND xmin = $3::text::xid RETURNING xmin::text::bigint";
            long old = await Int64Async(connection, "SELECT xmin::text::bigint FROM t", null, cancellation).ConfigureAwait(false);

            long written = await Int64Async(
                    connection,
                    Update,
                    p =>
                    {
                        p.Add(1);
                        p.Add(1);
                        p.Add(old);
                    },
                    cancellation
                )
                .ConfigureAwait(false);
            Check.True(written != old, "the update returns a new row version");
            Check.Equal(
                0,
                await RowsAsync(
                        connection,
                        Update,
                        p =>
                        {
                            p.Add(2);
                            p.Add(1);
                            p.Add(old);
                        },
                        cancellation
                    )
                    .ConfigureAwait(false),
                "the update with the old row version"
            );

            Check.Equal(
                written,
                await Int64Async(
                        connection,
                        "SELECT s.xmin FROM (SELECT xmin::text::bigint AS xmin FROM t) AS s",
                        null,
                        cancellation
                    )
                    .ConfigureAwait(false),
                "the row version through a derived table"
            );

            RowReader reader = await Command(
                    connection,
                    $"WITH c0 AS ({Update}) SELECT (SELECT count(*) FROM c0), (SELECT xmin FROM c0)",
                    p =>
                    {
                        p.Add(3);
                        p.Add(1);
                        p.Add(written);
                    }
                )
                .ExecuteReaderAsync(cancellation)
                .ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), "the chain returns a row");
                Check.Equal(1L, reader.GetInt64(0), "the chained update's count");
                Check.True(reader.GetInt64(1) != written, "the chained update returns a new row version");
            }
        }
    }

    public static async Task Row_version_outcomes(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await TableAsync(server, "INSERT INTO t (id, n) VALUES (1, 0)", cancellation)
            .ConfigureAwait(false);
        DatabaseConnection connection = await scope.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            string name = await InRolledBackTransactionAsync(
                    connection,
                    async () =>
                    {
                        RowReader returning = await connection
                            .CreateCommand("UPDATE t SET n = n + 1 WHERE id = 1 RETURNING \"xmin\"::text::bigint")
                            .ExecuteReaderAsync(cancellation)
                            .ConfigureAwait(false);
                        await using (returning.ConfigureAwait(false))
                        {
                            Check.True(await returning.ReadAsync(cancellation).ConfigureAwait(false), "the update returns");
                            return returning.GetFieldName(0);
                        }
                    },
                    cancellation
                )
                .ConfigureAwait(false);
            Check.Equal("xmin", name, "the read-back column's name");

            long version = await Int64Async(connection, "SELECT xmin::text::bigint FROM t", null, cancellation)
                .ConfigureAwait(false);
            Check.Equal(
                version + 1,
                await Int64Async(connection, "SELECT xmin::text::bigint + 1 FROM t", null, cancellation).ConfigureAwait(false),
                "arithmetic on the cast row version"
            );

            // Each form is counted from a derived table, so the reader never decodes a raw xid column.
            string[] forms =
            [
                "SELECT DISTINCT xmin::text::bigint FROM t",
                "SELECT xmin::text::bigint FROM t UNION SELECT xmin::text::bigint FROM t",
                "SELECT xmin::text::bigint, count(*) FROM t GROUP BY xmin::text::bigint",
                "SELECT DISTINCT xmin FROM t",
                "SELECT xmin FROM t UNION SELECT xmin FROM t",
                "SELECT xmin, count(*) FROM t GROUP BY xmin",
            ];
            foreach (string form in forms)
            {
                Check.Equal(
                    1L,
                    await Int64Async(connection, $"SELECT count(*) FROM ({form}) AS d", null, cancellation).ConfigureAwait(false),
                    form
                );
            }

            Check.Equal(
                1,
                await RowsAsync(
                        connection,
                        "SELECT id FROM t WHERE xmin = ANY($1::text[]::xid[])",
                        p => p.AddArray<long>([version]),
                        cancellation
                    )
                    .ConfigureAwait(false),
                "ANY over an Int64 array holding the row's value"
            );
            Check.Equal(
                0,
                await RowsAsync(
                        connection,
                        "SELECT id FROM t WHERE xmin = ANY($1::text[]::xid[])",
                        p => p.AddArray<long>([version + 1]),
                        cancellation
                    )
                    .ConfigureAwait(false),
                "ANY over an Int64 array holding another value"
            );

            string ordered = await FailsAsync(connection, "SELECT id FROM t ORDER BY xmin", null, cancellation)
                .ConfigureAwait(false);
            Check.True(ordered.StartsWith("42", StringComparison.Ordinal), $"ORDER BY xmin fails in class 42 ({ordered})");
            string less = await FailsAsync(
                    connection,
                    "SELECT id FROM t WHERE xmin < $1::text::xid",
                    p => p.Add(version),
                    cancellation
                )
                .ConfigureAwait(false);
            Check.True(less.StartsWith("42", StringComparison.Ordinal), $"xmin < fails in class 42 ({less})");
        }
    }

    public static async Task Xmin_within_one_transaction(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await TableAsync(server, "INSERT INTO t (id, n) VALUES (1, 0)", cancellation)
            .ConfigureAwait(false);
        DatabaseConnection connection = await scope.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            const string Update = "UPDATE t SET n = n + 1 WHERE id = 1 RETURNING xmin::text::bigint";
            (long first, long second, long afterSavepoint) = await InRolledBackTransactionAsync(
                    connection,
                    async () =>
                    {
                        long a = await Int64Async(connection, Update, null, cancellation).ConfigureAwait(false);
                        long b = await Int64Async(connection, Update, null, cancellation).ConfigureAwait(false);
                        await connection.CreateCommand("SAVEPOINT a").ExecuteAsync(cancellation).ConfigureAwait(false);
                        long c = await Int64Async(connection, Update, null, cancellation).ConfigureAwait(false);
                        return (a, b, c);
                    },
                    cancellation
                )
                .ConfigureAwait(false);

            Check.Equal(first, second, "two updates of one row in one transaction");
            Check.True(afterSavepoint != second, "an update after a savepoint takes another xmin");
        }
    }

    public static async Task Keyed_statements(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope.ExecuteAsync(Table(scope.Schema), cancellation).ConfigureAwait(false);
        await scope.ExecuteAsync("INSERT INTO t (id, n) VALUES (1, 10), (2, 10), (3, 10)", cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync($"CREATE TABLE {scope.Schema}.b (id int PRIMARY KEY, r int NOT NULL)", cancellation)
            .ConfigureAwait(false);
        await scope.ExecuteAsync("INSERT INTO b VALUES (1, 5), (2, 7)", cancellation).ConfigureAwait(false);
        DatabaseConnection connection = await scope.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            (long updated, string values) = await InRolledBackTransactionAsync(
                    connection,
                    async () =>
                    {
                        long count = await connection
                            .CreateCommand(
                                "UPDATE t SET n = t.n + s.v0 FROM (SELECT a.id AS k0, b.r AS v0 FROM t AS a "
                                    + "LEFT JOIN b ON b.id = a.id ORDER BY a.id LIMIT 2) AS s WHERE t.id = s.k0"
                            )
                            .ExecuteAsync(cancellation)
                            .ConfigureAwait(false);
                        return (count, await NsAsync(connection, cancellation).ConfigureAwait(false));
                    },
                    cancellation
                )
                .ConfigureAwait(false);
            Check.Equal(2L, updated, "the keyed update's count");
            Check.Equal("15,17,10", values, "the keyed update changes the two selected rows");

            (long deleted, string left) = await InRolledBackTransactionAsync(
                    connection,
                    async () =>
                    {
                        long count = await connection
                            .CreateCommand(
                                "DELETE FROM t AS u USING (SELECT a.id AS k0 FROM t AS a ORDER BY a.id LIMIT 1) AS s "
                                    + "WHERE u.id = s.k0"
                            )
                            .ExecuteAsync(cancellation)
                            .ConfigureAwait(false);
                        return (count, await NsAsync(connection, cancellation).ConfigureAwait(false));
                    },
                    cancellation
                )
                .ConfigureAwait(false);
            Check.Equal(1L, deleted, "the keyed delete's count");
            Check.Equal("10,10", left, "the keyed delete removes the first row");

            long aliased = await InRolledBackTransactionAsync(
                    connection,
                    async () =>
                        await connection
                            .CreateCommand("UPDATE t AS a SET n = a.n + 1")
                            .ExecuteAsync(cancellation)
                            .ConfigureAwait(false),
                    cancellation
                )
                .ConfigureAwait(false);
            Check.Equal(3L, aliased, "an aliased update with an unqualified SET target");
            Check.Equal(
                "42703",
                await InRolledBackTransactionAsync(
                        connection,
                        () => FailsAsync(connection, "UPDATE t AS a SET a.n = 1", null, cancellation),
                        cancellation
                    )
                    .ConfigureAwait(false),
                "a qualified SET target"
            );

            (long twice, string once) = await InRolledBackTransactionAsync(
                    connection,
                    async () =>
                    {
                        long count = await connection
                            .CreateCommand(
                                "UPDATE t SET n = t.n + 1 FROM (SELECT 1 AS k0 UNION ALL SELECT 1) AS s WHERE t.id = s.k0"
                            )
                            .ExecuteAsync(cancellation)
                            .ConfigureAwait(false);
                        return (count, await NsAsync(connection, cancellation).ConfigureAwait(false));
                    },
                    cancellation
                )
                .ConfigureAwait(false);
            Check.Equal(1L, twice, "a key the derived table holds twice counts once");
            Check.Equal("11,10,10", once, "a key the derived table holds twice is updated once");
        }
    }

    public static async Task Savepoint_rules(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await TableAsync(server, "INSERT INTO t (id, n) VALUES (1, 0)", cancellation)
            .ConfigureAwait(false);
        DatabaseConnection connection = await scope.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            await InRolledBackTransactionAsync(
                    connection,
                    async () =>
                    {
                        await ExecuteAsync(connection, "SAVEPOINT a", cancellation).ConfigureAwait(false);
                        Check.Equal(
                            "22012",
                            await FailsAsync(connection, "SELECT 1 / 0", null, cancellation).ConfigureAwait(false),
                            "the failing statement"
                        );
                        Check.Equal(
                            "25P02",
                            await FailsAsync(connection, "RELEASE SAVEPOINT a", null, cancellation).ConfigureAwait(false),
                            "a release in a failed transaction"
                        );
                        await ExecuteAsync(connection, "ROLLBACK TO SAVEPOINT a", cancellation).ConfigureAwait(false);
                        Check.Equal(
                            1L,
                            await Int64Async(connection, "SELECT 1::bigint", null, cancellation).ConfigureAwait(false),
                            "a statement after the rollback to the savepoint"
                        );
                        return 0;
                    },
                    cancellation
                )
                .ConfigureAwait(false);

            (long inner, long outer) = await InRolledBackTransactionAsync(
                    connection,
                    async () =>
                    {
                        await ExecuteAsync(connection, "SAVEPOINT a", cancellation).ConfigureAwait(false);
                        await ExecuteAsync(connection, "UPDATE t SET n = 1", cancellation).ConfigureAwait(false);
                        await ExecuteAsync(connection, "SAVEPOINT a", cancellation).ConfigureAwait(false);
                        await ExecuteAsync(connection, "UPDATE t SET n = 2", cancellation).ConfigureAwait(false);
                        await ExecuteAsync(connection, "ROLLBACK TO SAVEPOINT a", cancellation).ConfigureAwait(false);
                        long first = await Int64Async(connection, "SELECT n::bigint FROM t", null, cancellation)
                            .ConfigureAwait(false);
                        await ExecuteAsync(connection, "RELEASE SAVEPOINT a", cancellation).ConfigureAwait(false);
                        await ExecuteAsync(connection, "ROLLBACK TO SAVEPOINT a", cancellation).ConfigureAwait(false);
                        long second = await Int64Async(connection, "SELECT n::bigint FROM t", null, cancellation)
                            .ConfigureAwait(false);
                        return (first, second);
                    },
                    cancellation
                )
                .ConfigureAwait(false);
            Check.Equal(1L, inner, "a rollback to a repeated name reaches the later savepoint");
            Check.Equal(0L, outer, "after releasing it, the name reaches the earlier one");

            await InRolledBackTransactionAsync(
                    connection,
                    async () =>
                    {
                        await ExecuteAsync(connection, "SAVEPOINT a", cancellation).ConfigureAwait(false);
                        await ExecuteAsync(connection, "SAVEPOINT b", cancellation).ConfigureAwait(false);
                        await ExecuteAsync(connection, "RELEASE SAVEPOINT a", cancellation).ConfigureAwait(false);
                        Check.Equal(
                            "3B001",
                            await FailsAsync(connection, "ROLLBACK TO SAVEPOINT b", null, cancellation).ConfigureAwait(false),
                            "a rollback to a savepoint created after a released one"
                        );
                        Check.Equal(
                            "25P02",
                            await FailsAsync(connection, "SELECT 1", null, cancellation).ConfigureAwait(false),
                            "a statement after that failure"
                        );
                        return 0;
                    },
                    cancellation
                )
                .ConfigureAwait(false);
        }
    }

    public static async Task Keyed_update_under_a_lock(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await TableAsync(server, "INSERT INTO t (id, n) VALUES (1, 10), (2, 20)", cancellation)
            .ConfigureAwait(false);
        DatabaseConnection a = await scope.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (a.ConfigureAwait(false))
        {
            DatabaseConnection b = await scope.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
            await using (b.ConfigureAwait(false))
            {
                DatabaseConnection watcher = await scope.Source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
                await using (watcher.ConfigureAwait(false))
                {
                    RowReader pidReader = await a.CreateCommand("SELECT pg_backend_pid()")
                        .ExecuteReaderAsync(cancellation)
                        .ConfigureAwait(false);
                    int pid;
                    await using (pidReader.ConfigureAwait(false))
                    {
                        Check.True(await pidReader.ReadAsync(cancellation).ConfigureAwait(false), "the backend pid");
                        pid = pidReader.GetInt32(0);
                    }

                    Task<long>? keyed = null;
                    try
                    {
                        DatabaseTransaction holding = await b.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellation)
                            .ConfigureAwait(false);
                        await using (holding.ConfigureAwait(false))
                        {
                            await ExecuteAsync(b, "UPDATE t SET n = n + 100 WHERE id = 1", cancellation).ConfigureAwait(false);
                            keyed = a.CreateCommand(
                                    "UPDATE t SET n = t.n * s.v0, m = s.v1 FROM (SELECT a.id AS k0, 2 AS v0, a.n AS v1 FROM t AS a) "
                                        + "AS s WHERE t.id = s.k0"
                                )
                                .ExecuteAsync(cancellation)
                                .AsTask();

                            // The watcher is outside a transaction, so each poll reads a fresh pg_stat_activity.
                            var waited = Stopwatch.StartNew();
                            bool blocked = false;
                            while (!blocked && waited.Elapsed < TimeSpan.FromSeconds(30))
                            {
                                blocked =
                                    await Int64Async(
                                            watcher,
                                            "SELECT count(*) FROM pg_stat_activity WHERE pid = $1 AND wait_event_type = 'Lock'",
                                            p => p.Add(pid),
                                            cancellation
                                        )
                                        .ConfigureAwait(false) == 1;
                                if (!blocked)
                                    await Task.Delay(20, cancellation).ConfigureAwait(false);
                            }
                            Check.True(blocked, "the keyed update waits on the locked row");
                            await holding.CommitAsync(cancellation).ConfigureAwait(false);
                        }
                    }
                    catch
                    {
                        // The holding transaction is disposed by now, so the lock is released: the update ends here,
                        // before its connection is disposed under it.
                        if (keyed is not null)
                            await ((Task)keyed).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                        throw;
                    }

                    Check.Equal(2L, await keyed!.ConfigureAwait(false), "the keyed update's count");
                    RowReader rows = await watcher
                        .CreateCommand("SELECT n, m FROM t ORDER BY id")
                        .ExecuteReaderAsync(cancellation)
                        .ConfigureAwait(false);
                    await using (rows.ConfigureAwait(false))
                    {
                        Check.True(await rows.ReadAsync(cancellation).ConfigureAwait(false), "the locked row");
                        Check.Equal(220, rows.GetInt32(0), "the locked row's n is (old + 100) * 2");
                        Check.Equal(10, rows.GetInt32(1), "the locked row's m is the derived table's old n");
                        Check.True(await rows.ReadAsync(cancellation).ConfigureAwait(false), "the other row");
                        Check.Equal(40, rows.GetInt32(0), "the other row's n");
                        Check.Equal(20, rows.GetInt32(1), "the other row's m");
                    }
                }
            }
        }
    }

    private static async Task<SchemaScope> TableAsync(DatabaseServer server, string rows, CancellationToken cancellation)
    {
        SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        try
        {
            await scope.ExecuteAsync(Table(scope.Schema), cancellation).ConfigureAwait(false);
            await scope.ExecuteAsync(rows, cancellation).ConfigureAwait(false);
            return scope;
        }
        catch
        {
            await scope.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static async Task<T> InRolledBackTransactionAsync<T>(
        DatabaseConnection connection,
        Func<Task<T>> probe,
        CancellationToken cancellation
    )
    {
        DatabaseTransaction transaction = await connection
            .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellation)
            .ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            T result = await probe().ConfigureAwait(false);
            await transaction.RollbackAsync(cancellation).ConfigureAwait(false);
            return result;
        }
    }

    private static DatabaseCommand Command(DatabaseConnection connection, string sql, Action<ParameterWriter>? bind)
    {
        DatabaseCommand command = connection.CreateCommand(sql);
        bind?.Invoke(command.Parameters);
        return command;
    }

    private static async Task ExecuteAsync(DatabaseConnection connection, string sql, CancellationToken cancellation) =>
        await connection.CreateCommand(sql).ExecuteAsync(cancellation).ConfigureAwait(false);

    private static async Task<long> Int64Async(
        DatabaseConnection connection,
        string sql,
        Action<ParameterWriter>? bind,
        CancellationToken cancellation
    )
    {
        RowReader reader = await Command(connection, sql, bind).ExecuteReaderAsync(cancellation).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), $"{sql} returns a row");
            return reader.GetInt64(0);
        }
    }

    private static async Task<int> RowsAsync(
        DatabaseConnection connection,
        string sql,
        Action<ParameterWriter>? bind,
        CancellationToken cancellation
    )
    {
        RowReader reader = await Command(connection, sql, bind).ExecuteReaderAsync(cancellation).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            int rows = 0;
            while (await reader.ReadAsync(cancellation).ConfigureAwait(false))
                rows++;
            return rows;
        }
    }

    private static async Task<string> FailsAsync(
        DatabaseConnection connection,
        string sql,
        Action<ParameterWriter>? bind,
        CancellationToken cancellation
    )
    {
        DatabaseServerException failure = await Check
            .ThrowsAsync<DatabaseServerException>(() => RowsAsync(connection, sql, bind, cancellation), sql)
            .ConfigureAwait(false);
        return failure.SqlState;
    }

    private static async Task<string> NsAsync(DatabaseConnection connection, CancellationToken cancellation)
    {
        RowReader reader = await connection
            .CreateCommand("SELECT n FROM t ORDER BY id")
            .ExecuteReaderAsync(cancellation)
            .ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            var values = new List<string>();
            while (await reader.ReadAsync(cancellation).ConfigureAwait(false))
                values.Add(reader.GetInt32(0).ToString(System.Globalization.CultureInfo.InvariantCulture));
            return string.Join(',', values);
        }
    }
}
#endif

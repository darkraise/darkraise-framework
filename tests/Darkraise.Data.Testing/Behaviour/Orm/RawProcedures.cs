#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Testing.Behaviour.Orm;

// Procedures called by a raw text, part of RawExecuting's rows. "Attempts" counts the runs outside any transaction: a
// sequence on PostgreSQL, a MyISAM table on MySQL.
internal static class RawProcedures
{
    private static readonly string[] Procedures = ["writes", "commits"];

    // A procedure that writes and then deadlocks, and one that commits before it does, fail on their first run only. Each
    // is sent once with retries on, whatever the raw form, because a second run could apply its writes twice; a plain
    // statement that deadlocks is still retried.
    internal static async Task SentOnceAsync(DatabaseServer server, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        if (scope.By(postgres: false, mysql: false, sqlserver: true))
            return;
        const string fail = "IF nextval('\"Attempts\"') = 1 THEN RAISE EXCEPTION 'deadlock' USING ERRCODE = '40P01'; END IF;";
        const string signal =
            "INSERT INTO `Attempts` VALUES (1); IF (SELECT COUNT(*) FROM `Attempts`) = 1 THEN "
            + "SIGNAL SQLSTATE '40001' SET MYSQL_ERRNO = 1213, MESSAGE_TEXT = 'deadlock'; END IF;";
        string[] statements =
        [
            $"CREATE TABLE {Q(scope, "Calls")} ({Q(scope, "Value")} int)",
            scope.Ddl("CREATE SEQUENCE \"Attempts\"", "CREATE TABLE `Attempts` (`Run` int) ENGINE = MyISAM", ""),
            scope.Ddl(
                "CREATE PROCEDURE writes(INOUT \"Value\" int, INOUT \"Id\" int, INOUT \"Code\" text) LANGUAGE plpgsql AS "
                    + $"$$ BEGIN INSERT INTO \"Calls\" VALUES (\"Value\"); {fail} END $$",
                $"CREATE PROCEDURE writes(IN x int, IN id int, IN code text) BEGIN INSERT INTO `Calls` VALUES (x); {signal} SELECT x AS `Value`, id AS `Id`, code AS `Code`; END",
                ""
            ),
            scope.Ddl(
                "CREATE PROCEDURE commits(INOUT \"Value\" int, INOUT \"Id\" int, INOUT \"Code\" text) LANGUAGE plpgsql AS "
                    + $"$$ BEGIN INSERT INTO \"Calls\" VALUES (\"Value\"); COMMIT; {fail} END $$",
                "CREATE PROCEDURE commits(IN x int, IN id int, IN code text) BEGIN INSERT INTO `Calls` VALUES (x); COMMIT; "
                    + $"{signal} SELECT x AS `Value`, id AS `Id`, code AS `Code`; END",
                ""
            ),
            scope.Ddl(
                $"CREATE FUNCTION fails_once(x int) RETURNS int LANGUAGE plpgsql AS $$ BEGIN {fail} RETURN x; END $$",
                $"CREATE FUNCTION fails_once(x int) RETURNS int NOT DETERMINISTIC MODIFIES SQL DATA BEGIN {signal} RETURN x; END",
                ""
            ),
        ];
        foreach (string statement in statements)
            await scope.ExecuteAsync(statement, cancellation).ConfigureAwait(false);
        await using var context = new SavingContext(
            scope.Options<SavingContext>(builder => builder.EnableRetryOnFailure(3, TimeSpan.FromMilliseconds(10)))
        );
        (string Name, Func<string, Task> Run)[] forms =
        [
            ("ExecuteSql with a hole", p => context.Database.ExecuteSqlRawAsync($"CALL {p}({{0}}, 1, 'a')", [7], cancellation)),
            ("ExecuteSql without a hole", p => context.Database.ExecuteSqlRawAsync($"/* a */ call {p}(7, 1, 'a')", cancellation)),
            ("SqlQuery", p => context.Database.SqlQueryRaw<int>($"CALL {p}({{0}}, 1, 'a')", 7).ToListAsync(cancellation)),
            ("SqlQuery as a stream", p => StreamAsync(context.Database.SqlQueryRaw<int>($"CALL {p}(7, 1, 'a')"), cancellation)),
            ("FromSql", p => context.Coded.FromSqlRaw($"CALL {p}({{0}}, 1, 'a')", 7).ToListAsync(cancellation)),
        ];

        foreach (string procedure in Procedures)
        {
            foreach ((string form, Func<string, Task> run) in forms)
            {
                string what = $"{form} of the procedure that {procedure}";
                await ResetAsync(scope, cancellation).ConfigureAwait(false);
                DatabaseServerException failure = await Check
                    .ThrowsAsync<DatabaseServerException>(() => run(procedure), what)
                    .ConfigureAwait(false);
                SavingFailures.CheckError(scope, failure, "40P01", 1213, 0, what);
                Check.Equal((true, false), (failure.OutcomeUnknown, failure.IsTransient), $"{what}: OutcomeUnknown, IsTransient");
                Check.Equal(1L, await AttemptsAsync(scope, cancellation).ConfigureAwait(false), $"{what}: runs");
                if (procedure == "commits")
                {
                    long rows = await SavingFailures.CountAsync(scope, "Calls", cancellation).ConfigureAwait(false);
                    Check.Equal(1L, rows, $"{what}: rows it committed");
                }
            }
        }

        if (scope.By(postgres: true, mysql: false, sqlserver: false))
        {
            const string what = "a DO block that commits and then deadlocks";
            await ResetAsync(scope, cancellation).ConfigureAwait(false);
            DatabaseServerException failure = await Check
                .ThrowsAsync<DatabaseServerException>(
                    () =>
                        context.Database.ExecuteSqlRawAsync(
                            $"DO $$ BEGIN INSERT INTO \"Calls\" VALUES (7); COMMIT; {fail} END $$",
                            cancellation
                        ),
                    what
                )
                .ConfigureAwait(false);
            Check.Equal((true, false), (failure.OutcomeUnknown, failure.IsTransient), $"{what}: OutcomeUnknown, IsTransient");
            Check.Equal(1L, await AttemptsAsync(scope, cancellation).ConfigureAwait(false), $"{what}: runs");
            long rows = await SavingFailures.CountAsync(scope, "Calls", cancellation).ConfigureAwait(false);
            Check.Equal(1L, rows, $"{what}: rows it committed");
        }

        await ResetAsync(scope, cancellation).ConfigureAwait(false);
        string insert = $"INSERT INTO {Q(scope, "Calls")} SELECT fails_once({{0}})";
        int inserted = await context.Database.ExecuteSqlRawAsync(insert, [7], cancellation).ConfigureAwait(false);
        Check.Equal(1, inserted, "rows of a plain statement that deadlocked once");
        Check.Equal(2L, await AttemptsAsync(scope, cancellation).ConfigureAwait(false), "runs of that statement");
        Check.Equal(
            1L,
            await SavingFailures.CountAsync(scope, "Calls", cancellation).ConfigureAwait(false),
            "rows that statement left"
        );
    }

    // A procedure that fails after its first result set fails the query, buffered or streamed, and is still sent once. On
    // SQL Server the failure is hidden only once a second result set has begun. A PostgreSQL procedure has one result.
    internal static async Task LateFailureAsync(DatabaseServer server, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        if (scope.By(postgres: true, mysql: false, sqlserver: false))
            return;
        // A SQL Server login of a scope may create no procedure; its statements answer the same on their own.
        string call = scope.Ddl("", "CALL late()", "SELECT 7 AS [Value]; SELECT 8 AS [Value]; THROW 50001, 'late', 1");
        if (scope.By(postgres: false, mysql: true, sqlserver: false))
        {
            await scope.ExecuteAsync("CREATE TABLE `Attempts` (`Run` int) ENGINE = MyISAM", cancellation).ConfigureAwait(false);
            await scope
                .ExecuteAsync(
                    "CREATE PROCEDURE late() BEGIN SELECT 7 AS `Value`; INSERT INTO `Attempts` VALUES (1); "
                        + "SIGNAL SQLSTATE '40001' SET MYSQL_ERRNO = 1213, MESSAGE_TEXT = 'deadlock'; END",
                    cancellation
                )
                .ConfigureAwait(false);
        }
        await using var context = new SavingContext(
            scope.Options<SavingContext>(builder => builder.EnableRetryOnFailure(3, TimeSpan.FromMilliseconds(10)))
        );

        DatabaseServerException buffered = await Check
            .ThrowsAsync<DatabaseServerException>(
                () => context.Database.SqlQueryRaw<int>(call).ToListAsync(cancellation),
                "a list of a procedure that fails after its first result set"
            )
            .ConfigureAwait(false);
        SavingFailures.CheckError(scope, buffered, "", 1213, 50001, "the list's error");
        Check.True(buffered.OutcomeUnknown, "the list's failure leaves the outcome unknown");

        List<int> read = [];
        DatabaseServerException streamed = await Check
            .ThrowsAsync<DatabaseServerException>(
                async () =>
                {
                    IAsyncEnumerable<int> rows = context.Database.SqlQueryRaw<int>(call).AsAsyncEnumerable();
                    await foreach (int value in rows.WithCancellation(cancellation).ConfigureAwait(false))
                        read.Add(value);
                },
                "a stream of a procedure that fails after its first result set"
            )
            .ConfigureAwait(false);
        SavingFailures.CheckError(scope, streamed, "", 1213, 50001, "the stream's error");
        Check.Equal("7", string.Join(',', read), "the rows streamed before the failure");
        if (scope.By(postgres: false, mysql: true, sqlserver: false))
            Check.Equal(2L, await AttemptsAsync(scope, cancellation).ConfigureAwait(false), "runs, one for each query");
        List<int> after = await context
            .Database.SqlQueryRaw<int>($"SELECT 1 AS {Q(scope, "Value")}")
            .ToListAsync(cancellation)
            .ConfigureAwait(false);
        Check.Equal(1, after.Single(), "the context's next query");
    }

    private static async Task ResetAsync(ServerScope scope, CancellationToken cancellation)
    {
        await scope.ExecuteAsync($"DELETE FROM {Q(scope, "Calls")}", cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(scope.Ddl("ALTER SEQUENCE \"Attempts\" RESTART", "DELETE FROM `Attempts`", ""), cancellation)
            .ConfigureAwait(false);
    }

    private static async Task<long> AttemptsAsync(ServerScope scope, CancellationToken cancellation)
    {
        IReadOnlyList<object?[]> rows = await scope
            .ReadAsync(
                scope.Ddl(
                    "SELECT CASE WHEN is_called THEN last_value ELSE 0 END FROM \"Attempts\"",
                    "SELECT COUNT(*) FROM `Attempts`",
                    ""
                ),
                cancellation
            )
            .ConfigureAwait(false);
        return (long)rows[0][0]!;
    }

    private static async Task StreamAsync(IQueryable<int> query, CancellationToken cancellation)
    {
        await foreach (int _ in query.AsAsyncEnumerable().WithCancellation(cancellation).ConfigureAwait(false)) { }
    }

    private static string Q(ServerScope scope, string identifier) => SavingFailures.Q(scope, identifier);
}
#endif

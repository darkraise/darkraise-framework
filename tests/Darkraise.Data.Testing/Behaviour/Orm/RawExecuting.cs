#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using Darkraise.Data.Drivers;

namespace Darkraise.Data.Testing.Behaviour.Orm;

// ExecuteSqlAsync and ExecuteSqlRawAsync against the server, over SavingContext's Coded table.
public static class RawExecuting
{
    public static async Task Rows_affected_and_rollback(DatabaseServer server, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE TABLE {Q(scope, "Coded")} ({Q(scope, "Id")} int PRIMARY KEY, "
                    + $"{Q(scope, "Code")} {scope.Ddl("text", "varchar(100)",
"nvarchar(100)")} NOT NULL)",
                cancellation
            )
            .ConfigureAwait(false);
        await scope
            .ExecuteAsync($"INSERT INTO {Q(scope, "Coded")} VALUES (1, 'a'), (2, 'a'), (3, 'b')", cancellation)
            .ConfigureAwait(false);
        await using var context = new SavingContext(scope.Options<SavingContext>());

        string from = "a";
        string to = "c";
        // ExecuteSqlAsync's holes are the format's arguments; the identifiers are part of its format.
        int updated = await context
            .Database.ExecuteSqlAsync(
                FormattableStringFactory.Create(
                    $"UPDATE {Q(scope, "Coded")} SET {Q(scope, "Code")} = {{0}} WHERE {Q(scope, "Code")} = {{1}}",
                    to,
                    from
                ),
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal(2, updated, "the rows the UPDATE affected");
        Check.Equal(2L, await CountAsync(scope, "c", cancellation).ConfigureAwait(false), "rows updated on the server");

        int id = 3;
        IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            int inside = await context
                .Database.ExecuteSqlRawAsync(
                    $"UPDATE {Q(scope, "Coded")} SET {Q(scope, "Code")} = {{0}} WHERE {Q(scope, "Id")} = {{1}}",
                    [to, id],
                    cancellation
                )
                .ConfigureAwait(false);
            Check.Equal(1, inside, "the rows the UPDATE affected inside the transaction");
            List<string> seen = await context
                .Database.SqlQueryRaw<string>(
                    $"SELECT {Q(scope, "Code")} AS {Q(scope, "Value")} FROM {Q(scope, "Coded")} WHERE {Q(scope, "Id")} = {{0}}",
                    id
                )
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            Check.Equal("c", seen.Single(), "the transaction sees its own UPDATE");
            await transaction.RollbackAsync(cancellation).ConfigureAwait(false);
        }
        Check.Equal(1L, await CountAsync(scope, "b", cancellation).ConfigureAwait(false), "the rollback undid the UPDATE");
        Check.Equal(2L, await CountAsync(scope, "c", cancellation).ConfigureAwait(false), "rows changed outside the transaction");
    }

    // A29: a script of two statements runs as one, and a text with a hole is one prepared statement.
    public static async Task Script_sums_and_holes_are_one_statement(DatabaseServer server, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE TABLE {Q(scope, "Coded")} ({Q(scope, "Id")} int PRIMARY KEY, "
                    + $"{Q(scope, "Code")} {scope.Ddl("text", "varchar(100)",
"nvarchar(100)")} NOT NULL)",
                cancellation
            )
            .ConfigureAwait(false);
        await scope
            .ExecuteAsync($"INSERT INTO {Q(scope, "Coded")} VALUES (1, 'a'), (2, 'a'), (3, 'a')", cancellation)
            .ConfigureAwait(false);
        await using var context = new SavingContext(scope.Options<SavingContext>());

        int sum = await context
            .Database.ExecuteSqlRawAsync(
                $"UPDATE {Q(scope, "Coded")} SET {Q(scope, "Code")} = 'b' WHERE {Q(scope, "Id")} <= 2; "
                    + $"DELETE FROM {Q(scope, "Coded")} WHERE {Q(scope, "Id")} = 3",
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal(3, sum, "the script's two statements affected 2 and 1 rows");
        Check.Equal(2L, await CountAsync(scope, "b", cancellation).ConfigureAwait(false), "rows the script's UPDATE changed");

        string two =
            $"UPDATE {Q(scope, "Coded")} SET {Q(scope, "Code")} = {{0}} WHERE {Q(scope, "Id")} <= 2; "
            + $"DELETE FROM {Q(scope, "Coded")}";
        // A parameterized text is a whole batch on SQL Server, as EF Core sends it, in a transaction of the driver's.
        if (scope.By(postgres: false, mysql: false, sqlserver: true))
        {
            int both = await context.Database.ExecuteSqlRawAsync(two, ["c"], cancellation).ConfigureAwait(false);
            Check.Equal(4, both, "the two statements of a text with a hole affected 2 and 2 rows");
            Check.Equal(0L, await CountAsync(scope, "c", cancellation).ConfigureAwait(false), "rows left after both");

            await scope.ExecuteAsync("INSERT INTO [Coded] VALUES (2, 'a')", cancellation).ConfigureAwait(false);

            DatabaseServerException half = await Check
                .ThrowsAsync<DatabaseServerException>(
                    () =>
                        context.Database.ExecuteSqlRawAsync(
                            "UPDATE [Coded] SET [Code] = {0}; INSERT INTO [Coded] VALUES (2, {0})",
                            ["d"],
                            cancellation
                        ),
                    "a text with a hole whose second statement fails"
                )
                .ConfigureAwait(false);
            Check.Equal(2627, half.ErrorNumber, "the second statement's error");
            Check.True(!half.OutcomeUnknown, "a failure after a finished statement leaves nothing");
            Check.Equal(0L, await CountAsync(scope, "d", cancellation).ConfigureAwait(false), "rows of the first statement");
            return;
        }

        DatabaseException failure = await Check
            .ThrowsAsync<DatabaseException>(
                () => context.Database.ExecuteSqlRawAsync(two, ["c"], cancellation),
                "a two-statement text with a hole"
            )
            .ConfigureAwait(false);
        CheckError(scope, failure, "42601", 1064, 0, "a text with a hole is one prepared statement");
        Check.Equal(2L, await CountAsync(scope, "b", cancellation).ConfigureAwait(false), "the refused text changed nothing");
    }

    public static async Task Token_binds(DatabaseServer server, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await using var context = new SavingContext(scope.Options<SavingContext>());
        string sleep = scope.Ddl("SELECT pg_sleep(5)", "SELECT SLEEP(5)", "WAITFOR DELAY '00:00:05'");

        using var token = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        token.CancelAfter(TimeSpan.FromMilliseconds(100));
        var clock = Stopwatch.StartNew();
        await Check
            .ThrowsAsync<OperationCanceledException>(
                () => context.Database.ExecuteSqlRawAsync(sleep, token.Token),
                $"{sleep} with a token cancelled after 100 ms"
            )
            .ConfigureAwait(false);
        Check.True(clock.Elapsed < TimeSpan.FromSeconds(4), $"the token ended the statement after {clock.Elapsed}");
        // A SELECT affects no row; only PostgreSQL counts the row it returns.
        Check.Equal(
            scope.By(postgres: 1, mysql: 0, sqlserver: 0),
            await context.Database.ExecuteSqlRawAsync("SELECT 1", cancellation).ConfigureAwait(false),
            "the context runs a statement after the cancel"
        );
    }

    public static async Task Failure_keeps_transaction_usable(DatabaseServer server, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync(
                $"CREATE TABLE {Q(scope, "Coded")} ({Q(scope, "Id")} int PRIMARY KEY, "
                    + $"{Q(scope, "Code")} {scope.Ddl("text", "varchar(100)",
"nvarchar(100)")} NOT NULL)",
                cancellation
            )
            .ConfigureAwait(false);
        await scope.ExecuteAsync($"INSERT INTO {Q(scope, "Coded")} VALUES (1, 'a')", cancellation).ConfigureAwait(false);
        await using var context = new SavingContext(scope.Options<SavingContext>());

        IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            int taken = 1;
            DatabaseException failure = await Check
                .ThrowsAsync<DatabaseException>(
                    () =>
                        context.Database.ExecuteSqlRawAsync(
                            $"INSERT INTO {Q(scope, "Coded")} VALUES ({{0}}, 'b')",
                            [taken],
                            cancellation
                        ),
                    "an INSERT of a taken key inside the transaction"
                )
                .ConfigureAwait(false);
            CheckError(scope, failure, "23505", 1062, 2627, "the failing statement's unique violation");

            context.Coded.Add(new Coded { Id = 2, Code = "saved" });
            await context.SaveChangesAsync(cancellation).ConfigureAwait(false);
            await transaction.CommitAsync(cancellation).ConfigureAwait(false);
        }
        Check.Equal(1L, await CountAsync(scope, "saved", cancellation).ConfigureAwait(false), "the save after the failure");
        Check.Equal(
            1L,
            await CountAsync(scope, "a", cancellation).ConfigureAwait(false),
            "the row the failed INSERT collided with"
        );
        Check.Equal(0L, await CountAsync(scope, "b", cancellation).ConfigureAwait(false), "rows the failed INSERT wrote");

        await RawProcedures.SentOnceAsync(server, cancellation).ConfigureAwait(false);
        await RawProcedures.LateFailureAsync(server, cancellation).ConfigureAwait(false);
    }

    private static async Task<long> CountAsync(ServerScope scope, string code, CancellationToken cancellation)
    {
        IReadOnlyList<object?[]> rows = await scope
            .ReadAsync($"SELECT count(*) FROM {Q(scope, "Coded")} WHERE {Q(scope, "Code")} = '{code}'", cancellation)
            .ConfigureAwait(false);
        return Convert.ToInt64(rows[0][0], CultureInfo.InvariantCulture);
    }

    private static void CheckError(
        ServerScope scope,
        Exception error,
        string sqlState,
        int mySqlError,
        int sqlServerError,
        string what
    ) => SavingFailures.CheckError(scope, ServerError(error), sqlState, mySqlError, sqlServerError, what);

    private static string Q(ServerScope scope, string identifier) => SavingFailures.Q(scope, identifier);

    private static DatabaseServerException ServerError(Exception error)
    {
        for (Exception? current = error; current is not null; current = current.InnerException)
        {
            if (current is DatabaseServerException server)
                return server;
        }
        throw new BehaviourFailedException($"{error.GetType().Name} carries no server error: {error.Message}");
    }
}
#endif

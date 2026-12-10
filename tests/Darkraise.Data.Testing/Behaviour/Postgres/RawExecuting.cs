#if DATA_DRIVER_POSTGRES
using System.Diagnostics;
using Darkraise.Data.Drivers;
using Darkraise.Data.Testing.Behaviour.Orm;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

// ExecuteSqlAsync and ExecuteSqlRawAsync against the server, over SavingContext's Coded table.
public static class RawExecuting
{
    public static async Task Rows_affected_and_rollback(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync($"CREATE TABLE {scope.Schema}.\"Coded\" (\"Id\" int PRIMARY KEY, \"Code\" text NOT NULL)", cancellation)
            .ConfigureAwait(false);
        await scope.ExecuteAsync("INSERT INTO \"Coded\" VALUES (1, 'a'), (2, 'a'), (3, 'b')", cancellation).ConfigureAwait(false);
        await using var context = new SavingContext(scope.Options<SavingContext>());

        string from = "a";
        string to = "c";
        int updated = await context
            .Database.ExecuteSqlAsync($"UPDATE \"Coded\" SET \"Code\" = {to} WHERE \"Code\" = {from}", cancellation)
            .ConfigureAwait(false);
        Check.Equal(2, updated, "the rows the UPDATE affected");
        Check.Equal(2L, await CountAsync(scope, "c", cancellation).ConfigureAwait(false), "rows updated on the server");

        int id = 3;
        IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            int inside = await context
                .Database.ExecuteSqlAsync($"UPDATE \"Coded\" SET \"Code\" = {to} WHERE \"Id\" = {id}", cancellation)
                .ConfigureAwait(false);
            Check.Equal(1, inside, "the rows the UPDATE affected inside the transaction");
            List<string> seen = await context
                .Database.SqlQuery<string>($"SELECT \"Code\" AS \"Value\" FROM \"Coded\" WHERE \"Id\" = {id}")
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            Check.Equal("c", seen.Single(), "the transaction sees its own UPDATE");
            await transaction.RollbackAsync(cancellation).ConfigureAwait(false);
        }
        Check.Equal(1L, await CountAsync(scope, "b", cancellation).ConfigureAwait(false), "the rollback undid the UPDATE");
        Check.Equal(2L, await CountAsync(scope, "c", cancellation).ConfigureAwait(false), "rows changed outside the transaction");
    }

    public static async Task Script_sums_and_holes_are_one_statement(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync($"CREATE TABLE {scope.Schema}.\"Coded\" (\"Id\" int PRIMARY KEY, \"Code\" text NOT NULL)", cancellation)
            .ConfigureAwait(false);
        await scope.ExecuteAsync("INSERT INTO \"Coded\" VALUES (1, 'a'), (2, 'a'), (3, 'a')", cancellation).ConfigureAwait(false);
        await using var context = new SavingContext(scope.Options<SavingContext>());

        int sum = await context
            .Database.ExecuteSqlRawAsync(
                "UPDATE \"Coded\" SET \"Code\" = 'b' WHERE \"Id\" <= 2; DELETE FROM \"Coded\" WHERE \"Id\" = 3",
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal(3, sum, "the script's two statements affected 2 and 1 rows");
        Check.Equal(2L, await CountAsync(scope, "b", cancellation).ConfigureAwait(false), "rows the script's UPDATE changed");

        DatabaseException failure = await Check
            .ThrowsAsync<DatabaseException>(
                () =>
                    context.Database.ExecuteSqlRawAsync(
                        "UPDATE \"Coded\" SET \"Code\" = {0} WHERE \"Id\" <= 2; DELETE FROM \"Coded\"",
                        ["c"],
                        cancellation
                    ),
                "a two-statement text with a hole"
            )
            .ConfigureAwait(false);
        Check.Equal("42601", ServerError(failure).SqlState, "a text with a hole is one prepared statement");
        Check.Equal(2L, await CountAsync(scope, "b", cancellation).ConfigureAwait(false), "the refused text changed nothing");
    }

    public static async Task Token_binds(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using var context = new SavingContext(scope.Options<SavingContext>());

        using var token = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        token.CancelAfter(TimeSpan.FromMilliseconds(100));
        var clock = Stopwatch.StartNew();
        await Check
            .ThrowsAsync<OperationCanceledException>(
                () => context.Database.ExecuteSqlRawAsync("SELECT pg_sleep(5)", token.Token),
                "pg_sleep(5) with a token cancelled after 100 ms"
            )
            .ConfigureAwait(false);
        Check.True(clock.Elapsed < TimeSpan.FromSeconds(4), $"the token ended the statement after {clock.Elapsed}");
        Check.Equal(
            1,
            await context.Database.ExecuteSqlRawAsync("SELECT 1", cancellation).ConfigureAwait(false),
            "the context runs a statement after the cancel"
        );
    }

    public static async Task Failure_keeps_transaction_usable(DatabaseServer server, CancellationToken cancellation)
    {
        await using SchemaScope scope = await SchemaScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync($"CREATE TABLE {scope.Schema}.\"Coded\" (\"Id\" int PRIMARY KEY, \"Code\" text NOT NULL)", cancellation)
            .ConfigureAwait(false);
        await scope.ExecuteAsync("INSERT INTO \"Coded\" VALUES (1, 'a')", cancellation).ConfigureAwait(false);
        await using var context = new SavingContext(scope.Options<SavingContext>());

        IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            int taken = 1;
            DatabaseException failure = await Check
                .ThrowsAsync<DatabaseException>(
                    () => context.Database.ExecuteSqlAsync($"INSERT INTO \"Coded\" VALUES ({taken}, 'b')", cancellation),
                    "an INSERT of a taken key inside the transaction"
                )
                .ConfigureAwait(false);
            Check.Equal("23505", ServerError(failure).SqlState, "the failing statement's unique violation");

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
    }

    private static Task<long> CountAsync(SchemaScope scope, string code, CancellationToken cancellation) =>
        SavingFailures.ScalarAsync(
            scope,
            $"SELECT count(*) FROM \"Coded\" WHERE \"Code\" = '{code}'",
            r => r.GetInt64(0),
            cancellation
        );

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

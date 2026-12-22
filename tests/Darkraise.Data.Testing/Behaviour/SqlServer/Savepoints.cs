#if DATA_DRIVER_SQLSERVER
using System.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Testing.Behaviour.Orm;

namespace Darkraise.Data.Testing.Behaviour.SqlServer;

// SQL Server's savepoints end with one rollback, have no release and take names of 32 characters at most; a user's
// savepoints behave as PostgreSQL's all the same. An error that ends the transaction leaves nothing to return to.
public static class Savepoints
{
    // A7.
    public static async Task Sqlserver_savepoints(DatabaseServer server, CancellationToken cancellation)
    {
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation).ConfigureAwait(false);
        await scope
            .ExecuteAsync("CREATE TABLE [Items] ([Id] int IDENTITY PRIMARY KEY, [Name] nvarchar(100))", cancellation)
            .ConfigureAwait(false);
        await using var context = new ScopeContext(scope.Options<ScopeContext>());
        string longName = "a savepoint name of sixty characters, " + new string('x', 22);
        Check.Equal(60, longName.Length, "the long name's length");

        IDbContextTransaction transaction = await context.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            await AddAsync("kept").ConfigureAwait(false);
            await transaction.CreateSavepointAsync(longName, cancellation).ConfigureAwait(false);
            for (int round = 1; round <= 2; round++)
            {
                await AddAsync($"round {round}").ConfigureAwait(false);
                await transaction.RollbackToSavepointAsync(longName, cancellation).ConfigureAwait(false);
                await NamesAsync("kept", $"rollback {round} to one savepoint").ConfigureAwait(false);
            }

            await transaction.CreateSavepointAsync("twice", cancellation).ConfigureAwait(false);
            await AddAsync("outer").ConfigureAwait(false);
            await transaction.CreateSavepointAsync("twice", cancellation).ConfigureAwait(false);
            await AddAsync("inner").ConfigureAwait(false);
            await transaction.ReleaseSavepointAsync("twice", cancellation).ConfigureAwait(false);
            await NamesAsync("inner,kept,outer", "the release keeps the rows").ConfigureAwait(false);
            await transaction.RollbackToSavepointAsync("twice", cancellation).ConfigureAwait(false);
            await NamesAsync("kept", "the rollback reaches the outer savepoint of the name").ConfigureAwait(false);
            await transaction.CommitAsync(cancellation).ConfigureAwait(false);
        }
        await NamesAsync("kept", "the committed rows").ConfigureAwait(false);

        transaction = await context.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            await AddAsync("lost").ConfigureAwait(false);
            await transaction.CreateSavepointAsync("before", cancellation).ConfigureAwait(false);
            string text = "not a number";
            await Check
                .ThrowsAsync<DatabaseServerException>(
                    () =>
                        context.Database.ExecuteSqlAsync(
                            $"UPDATE [Items] SET [Name] = CAST(CAST({text} AS int) AS nvarchar(100))",
                            cancellation
                        ),
                    "a conversion error, which ends the transaction"
                )
                .ConfigureAwait(false);

            await RefusedAsync("a query", () => context.Items.AsNoTracking().ToListAsync(cancellation)).ConfigureAwait(false);
            context.Items.Add(new ScopeItem { Name = "after" });
            await RefusedAsync("a save", () => context.SaveChangesAsync(cancellation)).ConfigureAwait(false);
            await RefusedAsync("a rollback to a savepoint", () => transaction.RollbackToSavepointAsync("before", cancellation))
                .ConfigureAwait(false);
            await transaction.RollbackAsync(cancellation).ConfigureAwait(false);
        }
        Check.Equal(1, await context.SaveChangesAsync(cancellation).ConfigureAwait(false), "the save after the rollback");
        await NamesAsync("after,kept", "the rows after the lost transaction").ConfigureAwait(false);

        transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Snapshot, cancellation).ConfigureAwait(false);
        await using (transaction.ConfigureAwait(false))
        {
            DatabaseServerException snapshot = await Check
                .ThrowsAsync<DatabaseServerException>(
                    () => context.Items.AsNoTracking().ToListAsync(cancellation),
                    "a Snapshot read in a database that does not allow snapshot isolation"
                )
                .ConfigureAwait(false);
            Check.Equal(3952, snapshot.ErrorNumber, "the server's error");
        }

        async Task AddAsync(string name)
        {
            context.Items.Add(new ScopeItem { Name = name });
            Check.Equal(1, await context.SaveChangesAsync(cancellation).ConfigureAwait(false), $"the save of {name}");
        }

        async Task NamesAsync(string expected, string what)
        {
            List<ScopeItem> rows = await context.Items.AsNoTracking().ToListAsync(cancellation).ConfigureAwait(false);
            Check.Equal(expected, string.Join(',', rows.Select(row => row.Name).Order(StringComparer.Ordinal)), what);
        }

        async Task RefusedAsync(string what, Func<Task> command)
        {
            InvalidOperationException refused = await Check
                .ThrowsAsync<InvalidOperationException>(command, $"{what} on the ended transaction")
                .ConfigureAwait(false);
            Check.True(
                refused.Message.Contains("RollbackAsync", StringComparison.Ordinal),
                $"{what}: the refusal names RollbackAsync: {refused.Message}"
            );
        }
    }
}
#endif

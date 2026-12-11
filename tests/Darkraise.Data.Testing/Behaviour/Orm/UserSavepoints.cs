#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Testing.Query;
using Bank = Darkraise.Data.Testing.Model.Concurrency;

namespace Darkraise.Data.Testing.Behaviour.Orm;

// A user transaction's named savepoints over the bank model's seeded rows (BankOracle). Inside the transaction the rows
// are read through its own context, untracked; after the commit through the oracle, from another session.
public static class UserSavepoints
{
    private const string NotHeld = "The transaction holds no savepoint with that name.";

    public static async Task Rollback_and_release(DatabaseServer server, CancellationToken cancellation)
    {
        await using BankOracle oracle = await BankOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        // MySQL's SAVEPOINT deletes an older savepoint of its name; PostgreSQL's shadows it until the newer is released.
        bool replaces = oracle.Scope.Provider == "mysql";

        await using (Bank.BankContext bank = oracle.Bank())
        {
            await using IDbContextTransaction transaction = await bank
                .Database.BeginTransactionAsync(cancellation)
                .ConfigureAwait(false);
            Check.True(transaction.SupportsSavepoints, "a PostgreSQL transaction supports savepoints");
            await AddAsync(bank, "Fay", cancellation).ConfigureAwait(false);
            await transaction.CreateSavepointAsync("a", cancellation).ConfigureAwait(false);
            await AddAsync(bank, "Gus", cancellation).ConfigureAwait(false);
            await HoldersAsync(bank, ["Fay", "Gus"], "the rows saved before and after the savepoint", cancellation)
                .ConfigureAwait(false);

            await transaction.RollbackToSavepointAsync("a", cancellation).ConfigureAwait(false);
            await HoldersAsync(bank, ["Fay"], "after the rollback the row saved before the savepoint stays", cancellation)
                .ConfigureAwait(false);

            await AddAsync(bank, "Hal", cancellation).ConfigureAwait(false);
            await transaction.RollbackToSavepointAsync("a", cancellation).ConfigureAwait(false);
            await HoldersAsync(bank, ["Fay"], "a second rollback to the same savepoint", cancellation).ConfigureAwait(false);

            await AddAsync(bank, "Ivy", cancellation).ConfigureAwait(false);
            await transaction.CommitAsync(cancellation).ConfigureAwait(false);
        }
        await CommittedAsync(oracle, ["Fay", "Ivy"], "the commit keeps what no rollback undid", cancellation)
            .ConfigureAwait(false);

        await using (Bank.BankContext bank = oracle.Bank())
        {
            await using IDbContextTransaction transaction = await bank
                .Database.BeginTransactionAsync(cancellation)
                .ConfigureAwait(false);
            await AddAsync(bank, "Jo", cancellation).ConfigureAwait(false);
            await transaction.CreateSavepointAsync("a", cancellation).ConfigureAwait(false);
            await AddAsync(bank, "Kim", cancellation).ConfigureAwait(false);
            await transaction.ReleaseSavepointAsync("a", cancellation).ConfigureAwait(false);
            await HoldersAsync(bank, ["Fay", "Ivy", "Jo", "Kim"], "after the release the rows stay", cancellation)
                .ConfigureAwait(false);

            InvalidOperationException released = await Check
                .ThrowsAsync<InvalidOperationException>(
                    () => transaction.RollbackToSavepointAsync("a", cancellation),
                    "a rollback to a released savepoint"
                )
                .ConfigureAwait(false);
            Check.Equal(NotHeld, released.Message, "the refusal of a released name");

            await AddAsync(bank, "Lee", cancellation).ConfigureAwait(false);
            await transaction.CommitAsync(cancellation).ConfigureAwait(false);
        }
        await CommittedAsync(
                oracle,
                ["Fay", "Ivy", "Jo", "Kim", "Lee"],
                "the refused rollback left the transaction",
                cancellation
            )
            .ConfigureAwait(false);

        await using (Bank.BankContext bank = oracle.Bank())
        {
            const string Odd = "my \"save\" point";
            string[] before = ["Fay", "Ivy", "Jo", "Kim", "Lee"];
            await using IDbContextTransaction transaction = await bank
                .Database.BeginTransactionAsync(cancellation)
                .ConfigureAwait(false);
            await transaction.CreateSavepointAsync(Odd, cancellation).ConfigureAwait(false);
            await AddAsync(bank, "Mo", cancellation).ConfigureAwait(false);
            await transaction.RollbackToSavepointAsync(Odd, cancellation).ConfigureAwait(false);
            await HoldersAsync(bank, before, "a rollback to a name with a space and a double quote", cancellation)
                .ConfigureAwait(false);
            await transaction.ReleaseSavepointAsync(Odd, cancellation).ConfigureAwait(false);

            await transaction.CreateSavepointAsync("a", cancellation).ConfigureAwait(false);
            await AddAsync(bank, "Ned", cancellation).ConfigureAwait(false);
            await transaction.CreateSavepointAsync("a", cancellation).ConfigureAwait(false);
            await AddAsync(bank, "Oz", cancellation).ConfigureAwait(false);
            await transaction.RollbackToSavepointAsync("a", cancellation).ConfigureAwait(false);
            await HoldersAsync(bank, [.. before, "Ned"], "a rollback to a name created twice reaches the newer", cancellation)
                .ConfigureAwait(false);
            await transaction.ReleaseSavepointAsync("a", cancellation).ConfigureAwait(false);
            await HoldersAsync(bank, [.. before, "Ned"], "releasing the newer keeps its rows", cancellation)
                .ConfigureAwait(false);
            if (replaces)
            {
                InvalidOperationException replaced = await Check
                    .ThrowsAsync<InvalidOperationException>(
                        () => transaction.RollbackToSavepointAsync("a", cancellation),
                        "a rollback to a name whose newer savepoint replaced the older and was released"
                    )
                    .ConfigureAwait(false);
                Check.Equal(NotHeld, replaced.Message, "the refusal once the replacing savepoint is released");
            }
            else
            {
                await transaction.RollbackToSavepointAsync("a", cancellation).ConfigureAwait(false);
                await HoldersAsync(bank, before, "the release exposed the older savepoint of the name", cancellation)
                    .ConfigureAwait(false);
                await transaction.ReleaseSavepointAsync("a", cancellation).ConfigureAwait(false);
                InvalidOperationException gone = await Check
                    .ThrowsAsync<InvalidOperationException>(
                        () => transaction.ReleaseSavepointAsync("a", cancellation),
                        "a release of a name released twice"
                    )
                    .ConfigureAwait(false);
                Check.Equal(NotHeld, gone.Message, "the refusal once both savepoints of the name are released");
            }

            await AddAsync(bank, "Pat", cancellation).ConfigureAwait(false);
            await transaction.CommitAsync(cancellation).ConfigureAwait(false);
        }
        await CommittedAsync(
                oracle,
                replaces ? ["Fay", "Ivy", "Jo", "Kim", "Lee", "Ned", "Pat"] : ["Fay", "Ivy", "Jo", "Kim", "Lee", "Pat"],
                "the third transaction's commit",
                cancellation
            )
            .ConfigureAwait(false);
    }

    private static async Task AddAsync(Bank.BankContext bank, string name, CancellationToken cancellation)
    {
        bank.Holders.Add(new Bank.Holder { Name = name });
        Check.Equal(1, await bank.SaveChangesAsync(cancellation).ConfigureAwait(false), $"the save of {name}");
    }

    // The holders the transaction sees, by name; the oracle seeds none, and the server generates their keys.
    private static async Task HoldersAsync(Bank.BankContext bank, string[] expected, string what, CancellationToken cancellation)
    {
        List<Bank.Holder> rows = await bank.Holders.AsNoTracking().ToListAsync(cancellation).ConfigureAwait(false);
        BankOracle.SameRows(expected, rows.Select(h => h.Name), what);
    }

    // The committed holders, read from another session.
    private static async Task CommittedAsync(BankOracle oracle, string[] expected, string what, CancellationToken cancellation)
    {
        await using Bank.BankContext other = oracle.Bank();
        await HoldersAsync(other, expected, what, cancellation).ConfigureAwait(false);
    }
}
#endif

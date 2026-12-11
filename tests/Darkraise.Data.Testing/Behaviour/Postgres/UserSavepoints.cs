#if DATA_DRIVER_POSTGRES
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Testing.Query;
using Bank = Darkraise.Data.Testing.Model.Concurrency;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

// A user transaction's named savepoints over the bank model's seeded rows (BankOracle). Inside the transaction the rows
// are read through its own context, untracked; after the commit through the oracle, from another session.
public static class UserSavepoints
{
    public static async Task Recovery_of_an_aborted_transaction(DatabaseServer server, CancellationToken cancellation)
    {
        await using BankOracle oracle = await BankOracle.CreateAsync(server, cancellation).ConfigureAwait(false);

        await using (Bank.BankContext bank = oracle.Bank())
        {
            await using IDbContextTransaction transaction = await bank
                .Database.BeginTransactionAsync(cancellation)
                .ConfigureAwait(false);
            await AddAsync(bank, "Fay", cancellation).ConfigureAwait(false);
            await transaction.CreateSavepointAsync("a", cancellation).ConfigureAwait(false);
            await AddAsync(bank, "Gus", cancellation).ConfigureAwait(false);
            await AbortAsync(bank, cancellation).ConfigureAwait(false);

            DatabaseServerException later = await Check
                .ThrowsAsync<DatabaseServerException>(
                    () => bank.Accounts.AsNoTracking().ToListAsync(cancellation),
                    "a query in the aborted transaction"
                )
                .ConfigureAwait(false);
            Check.Equal("25P02", later.SqlState, "a later query's SQLSTATE");
            DatabaseServerException release = await Check
                .ThrowsAsync<DatabaseServerException>(
                    () => transaction.ReleaseSavepointAsync("a", cancellation),
                    "a release in the aborted transaction"
                )
                .ConfigureAwait(false);
            Check.Equal("25P02", release.SqlState, "the release's SQLSTATE");

            await transaction.RollbackToSavepointAsync("a", cancellation).ConfigureAwait(false);
            await HoldersAsync(bank, ["Fay"], "the recovered transaction holds the row from before the savepoint", cancellation)
                .ConfigureAwait(false);
            await AddAsync(bank, "Hal", cancellation).ConfigureAwait(false);
            await transaction.CommitAsync(cancellation).ConfigureAwait(false);
        }
        await CommittedAsync(oracle, ["Fay", "Hal"], "the recovered transaction's commit", cancellation).ConfigureAwait(false);

        await using (Bank.BankContext bank = oracle.Bank())
        {
            await using IDbContextTransaction transaction = await bank
                .Database.BeginTransactionAsync(cancellation)
                .ConfigureAwait(false);
            await AddAsync(bank, "Ivy", cancellation).ConfigureAwait(false);
            await transaction.CreateSavepointAsync("a", cancellation).ConfigureAwait(false);
            await AbortAsync(bank, cancellation).ConfigureAwait(false);

            bank.Holders.Add(new Bank.Holder { Name = "Jo" });
            DbUpdateException failed = await Check
                .ThrowsAsync<DbUpdateException>(() => bank.SaveChangesAsync(cancellation), "a save in the aborted transaction")
                .ConfigureAwait(false);
            Check.Equal("25P02", (failed.InnerException as DatabaseServerException)?.SqlState, "the failed save's SQLSTATE");
            await Check
                .ThrowsAsync<InvalidOperationException>(
                    () => transaction.ReleaseSavepointAsync("a", cancellation),
                    "a release once the save marked the transaction failed"
                )
                .ConfigureAwait(false);

            await transaction.RollbackToSavepointAsync("a", cancellation).ConfigureAwait(false);
            await HoldersAsync(bank, ["Fay", "Hal", "Ivy"], "the rollback is accepted after the failed save", cancellation)
                .ConfigureAwait(false);
            Check.Equal(1, await bank.SaveChangesAsync(cancellation).ConfigureAwait(false), "the save after the recovery");
            await transaction.CommitAsync(cancellation).ConfigureAwait(false);
        }
        await CommittedAsync(oracle, ["Fay", "Hal", "Ivy", "Jo"], "the commit after a failed save was recovered", cancellation)
            .ConfigureAwait(false);
    }

    // A query the server refuses while it runs, outside any save savepoint, which aborts the transaction.
    private static async Task AbortAsync(Bank.BankContext bank, CancellationToken cancellation)
    {
        DatabaseServerException refused = await Check
            .ThrowsAsync<DatabaseServerException>(
                () =>
                    bank
                        .Database.SqlQueryRaw<int>("SELECT 1 / (\"Id\" - \"Id\") AS \"Value\" FROM \"Accounts\"")
                        .ToListAsync(cancellation),
                "a division by zero"
            )
            .ConfigureAwait(false);
        Check.Equal("22012", refused.SqlState, "the failing query's SQLSTATE");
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

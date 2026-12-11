#if DATA_DRIVER_POSTGRES
using System.Data;
using System.Diagnostics;
using System.Globalization;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Testing.Query;
using Bank = Darkraise.Data.Testing.Model.Concurrency;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

// How a bulk statement behaves beside the tracker, a user transaction and its savepoints, the server's refusals, the
// concurrency tokens and another session's lock, over the bank model's seeded rows (BankOracle).
public static class BulkExecution
{
    public static async Task Under_a_lock(DatabaseServer server, CancellationToken cancellation)
    {
        await using BankOracle oracle = await BankOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        Bank.Account locked = oracle.Accounts.First(a => a.Branch is not null);
        int id = locked.Id;
        string n = locked.Branch!.Name;
        decimal branchRate = locked.Branch.Rate;
        decimal rate = 1.5m;
        int siblings = oracle.Accounts.Count(a => a.Branch?.Name == n);
        Check.True(siblings > 1, "the keyed statement changes the locked row and others");

        decimal old = locked.Balance;
        int changed = await BlockedAsync(
                oracle,
                id,
                bank =>
                    bank.Accounts.Where(a => a.Branch!.Name == n)
                        .ExecuteUpdateAsync(
                            set => set.SetProperty(a => a.Balance, a => a.Balance * a.Branch!.Rate),
                            cancellation
                        ),
                "the keyed statement",
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal(siblings, changed, "the keyed statement's count");
        List<Bank.Account> rows = await oracle.ReadAccountsAsync(cancellation).ConfigureAwait(false);
        Check.Equal(
            (old + Held) * branchRate,
            rows.Single(a => a.Id == id).Balance,
            "the keyed set value reads the target row's committed Balance"
        );
        BankOracle.SameRows(
            oracle
                .Accounts.Where(a => a.Id != id)
                .Select(a => (a.Id, Balance: a.Branch?.Name == n ? a.Balance * branchRate : a.Balance)),
            rows.Where(a => a.Id != id).Select(a => (a.Id, a.Balance)),
            "the rows no session locked"
        );

        old = rows.Single(a => a.Id == id).Balance;
        changed = await BlockedAsync(
                oracle,
                id,
                bank =>
                    bank.Accounts.Where(a => a.Id == id)
                        .ExecuteUpdateAsync(set => set.SetProperty(a => a.Balance, a => a.Balance * rate), cancellation),
                "the direct statement",
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal(1, changed, "the direct statement's count");
        rows = await oracle.ReadAccountsAsync(cancellation).ConfigureAwait(false);
        Check.Equal(
            (old + Held) * rate,
            rows.Single(a => a.Id == id).Balance,
            "the direct set value reads the target row's committed Balance"
        );

        old = rows.Single(a => a.Id == id).Balance;
        changed = await BlockedAsync(
                oracle,
                id,
                bank =>
                    bank.Accounts.FromSql($"SELECT * FROM \"Accounts\"")
                        .Where(a => a.Id == id)
                        .ExecuteUpdateAsync(set => set.SetProperty(a => a.Balance, a => a.Balance * rate), cancellation),
                "the keyed statement over a FromSql root",
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal(1, changed, "the count of the keyed statement over a FromSql root");
        rows = await oracle.ReadAccountsAsync(cancellation).ConfigureAwait(false);
        Check.Equal(
            old * rate,
            rows.Single(a => a.Id == id).Balance,
            "over a FromSql root the set value reads the root's snapshot, so the other session's change is lost"
        );
    }

    // What the holding session adds to the locked account's Balance.
    private const decimal Held = 100m;

    // Runs `statement` in a user transaction of its own context while another session holds an uncommitted update of
    // account `id`: waits until the statement's backend waits on a lock, commits the other session, then the statement's
    // transaction. The watcher is outside a transaction, so each poll reads a fresh pg_stat_activity.
    private static async Task<int> BlockedAsync(
        BankOracle oracle,
        int id,
        Func<Bank.BankContext, Task<int>> statement,
        string what,
        CancellationToken cancellation
    )
    {
        await using Bank.BankContext bank = oracle.Bank();
        await using IDbContextTransaction transaction = await bank
            .Database.BeginTransactionAsync(cancellation)
            .ConfigureAwait(false);
        int pid = (
            await bank
                .Database.SqlQuery<int>($"SELECT pg_backend_pid() AS \"Value\"")
                .ToListAsync(cancellation)
                .ConfigureAwait(false)
        ).Single();

        DatabaseConnection holder = await oracle.Connection(cancellation).ConfigureAwait(false);
        await using (holder.ConfigureAwait(false))
        {
            DatabaseConnection watcher = await oracle.Connection(cancellation).ConfigureAwait(false);
            await using (watcher.ConfigureAwait(false))
            {
                Task<int>? running = null;
                try
                {
                    DatabaseTransaction holding = await holder
                        .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellation)
                        .ConfigureAwait(false);
                    await using (holding.ConfigureAwait(false))
                    {
                        await holder
                            .CreateCommand(
                                string.Create(
                                    CultureInfo.InvariantCulture,
                                    $"UPDATE \"Accounts\" SET \"Balance\" = \"Balance\" + {Held} WHERE \"Id\" = {id}"
                                )
                            )
                            .ExecuteAsync(cancellation)
                            .ConfigureAwait(false);
                        running = statement(bank);

                        string waiting = string.Create(
                            CultureInfo.InvariantCulture,
                            $"SELECT count(*) FROM pg_stat_activity WHERE pid = {pid} AND wait_event_type = 'Lock'"
                        );
                        var waited = Stopwatch.StartNew();
                        bool blocked = false;
                        while (!blocked && !running.IsCompleted && waited.Elapsed < TimeSpan.FromSeconds(30))
                        {
                            RowReader reader = await watcher
                                .CreateCommand(waiting)
                                .ExecuteReaderAsync(cancellation)
                                .ConfigureAwait(false);
                            await using (reader.ConfigureAwait(false))
                            {
                                Check.True(
                                    await reader.ReadAsync(cancellation).ConfigureAwait(false),
                                    "the count of waiting sessions"
                                );
                                blocked = reader.GetInt64(0) == 1;
                            }
                            if (!blocked)
                                await Task.Delay(20, cancellation).ConfigureAwait(false);
                        }
                        await holding.CommitAsync(cancellation).ConfigureAwait(false);
                        int changed = await running.ConfigureAwait(false);
                        Check.True(blocked, $"{what} waits on the row the other session locked");
                        await transaction.CommitAsync(cancellation).ConfigureAwait(false);
                        return changed;
                    }
                }
                catch
                {
                    // The other session's transaction is disposed by now, so the lock is released: the statement ends
                    // here, before its context is disposed under it.
                    if (running is not null)
                        await ((Task)running).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                    throw;
                }
            }
        }
    }
}
#endif

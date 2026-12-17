#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
using System.Data;
using System.Diagnostics;
using System.Globalization;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Testing.Query;
using Bank = Darkraise.Data.Testing.Model.Concurrency;

namespace Darkraise.Data.Testing.Behaviour.Orm;

// How a bulk statement behaves beside the tracker, a user transaction and its savepoints, the server's refusals, the
// concurrency tokens and another session's lock, over the bank model's seeded rows (BankOracle).
public static class BulkExecution
{
    public static async Task Tracker_and_transactions(DatabaseServer server, CancellationToken cancellation)
    {
        await using BankOracle oracle = await BankOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        decimal rate = 1.5m;

        await using (Bank.BankContext bank = oracle.Bank())
        {
            const string Owner = "Fay";
            await using IDbContextTransaction transaction = await bank
                .Database.BeginTransactionAsync(cancellation)
                .ConfigureAwait(false);
            bank.Accounts.Add(
                new Bank.Account
                {
                    Id = 60,
                    Owner = Owner,
                    Balance = 20m,
                }
            );
            Check.Equal(1, await bank.SaveChangesAsync(cancellation).ConfigureAwait(false), "the save inside the transaction");
            int changed = await bank
                .Accounts.Where(a => a.Owner == Owner)
                .ExecuteUpdateAsync(set => set.SetProperty(a => a.Balance, a => a.Balance * rate), cancellation)
                .ConfigureAwait(false);
            Check.Equal(1, changed, "a bulk update sees the row the transaction saved");
            List<Bank.Account> inside = await bank.Accounts.AsNoTracking().ToListAsync(cancellation).ConfigureAwait(false);
            Check.Equal(30m, inside.Single(a => a.Owner == Owner).Balance, "the transaction reads the bulk update's value");
            await oracle
                .Scope.UnseenElsewhereAsync(
                    "Accounts",
                    async () =>
                        Check.True(
                            (await oracle.ReadAccountsAsync(cancellation).ConfigureAwait(false)).All(a => a.Owner != Owner),
                            "another session sees nothing of the open transaction"
                        ),
                    cancellation
                )
                .ConfigureAwait(false);
            int removed = await bank
                .Accounts.Where(a => a.Owner == Owner || a.Id == 1)
                .ExecuteDeleteAsync(cancellation)
                .ConfigureAwait(false);
            Check.Equal(2, removed, "a bulk delete removes the saved row and a seeded one");
            Check.Equal(
                oracle.Accounts.Count - 1,
                await bank.Accounts.CountAsync(cancellation).ConfigureAwait(false),
                "the transaction's accounts after the delete"
            );
            await transaction.RollbackAsync(cancellation).ConfigureAwait(false);
        }
        await SeedAsync(oracle, "the rollback undid the save and both bulk statements", cancellation).ConfigureAwait(false);

        await using (Bank.BankContext bank = oracle.Bank())
        {
            Bank.Account tracked = await FindAsync(bank.Accounts, 1, cancellation).ConfigureAwait(false);
            decimal old = tracked.Balance;
            int changed = await bank
                .Accounts.ExecuteUpdateAsync(set => set.SetProperty(a => a.Balance, a => a.Balance * rate), cancellation)
                .ConfigureAwait(false);
            Check.Equal(oracle.Accounts.Count, changed, "the bulk update's count");
            Check.Equal(old, tracked.Balance, "the tracked account keeps its Balance");
            Check.Equal(old, bank.Entry(tracked).OriginalValues.GetValue<decimal>("Balance"), "its snapshot keeps the value");
            Check.Equal(EntityState.Unchanged, bank.Entry(tracked).State, "the tracked account's state");
            Check.Equal(0, await bank.SaveChangesAsync(cancellation).ConfigureAwait(false), "a save sends nothing for it");
            BankOracle.SameRows(
                oracle.Accounts.Select(a => a.Balance * rate),
                (await oracle.ReadAccountsAsync(cancellation).ConfigureAwait(false)).Select(a => a.Balance),
                "the rows hold the bulk update's values"
            );
        }

        await using (Bank.BankContext bank = oracle.Bank())
        {
            Bank.Account busy = await FindAsync(bank.Accounts, 4, cancellation).ConfigureAwait(false);
            Bank.Account idle = await FindAsync(bank.Accounts, 5, cancellation).ConfigureAwait(false);
            Bank.Entry entry = await FindAsync(bank.Entries, 4, cancellation).ConfigureAwait(false);
            Check.Equal(busy.Id, entry.AccountId, "the tracked entry belongs to the account the delete removes");
            int from = busy.Id;
            int removed = await bank.Accounts.Where(a => a.Id >= from).ExecuteDeleteAsync(cancellation).ConfigureAwait(false);
            Check.Equal(2, removed, "the bulk delete's count is the accounts', not the cascaded entries'");
            Check.Equal(EntityState.Unchanged, bank.Entry(busy).State, "a deleted account stays tracked");
            Check.Equal(EntityState.Unchanged, bank.Entry(idle).State, "a deleted account with no entry stays tracked");
            Check.Equal(EntityState.Unchanged, bank.Entry(entry).State, "an entry the cascade removed stays tracked");
            Check.True(
                ReferenceEquals(busy, await FindAsync(bank.Accounts, from, cancellation).ConfigureAwait(false)),
                "the context still finds the deleted account in its tracker"
            );
            BankOracle.SameRows(
                oracle.Accounts.Where(a => a.Id < from).Select(a => a.Id),
                (await oracle.ReadAccountsAsync(cancellation).ConfigureAwait(false)).Select(a => a.Id),
                "the accounts the delete left"
            );
            BankOracle.SameRows(
                oracle.Entries.Where(e => e.AccountId < from).Select(e => e.Id),
                (await oracle.ReadEntriesAsync(cancellation).ConfigureAwait(false)).Select(e => e.Id),
                "the server removed the deleted accounts' entries"
            );
        }
    }

    public static async Task Server_refusals(DatabaseServer server, CancellationToken cancellation)
    {
        await using BankOracle oracle = await BankOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await oracle
            .Scope.ExecuteAsync(
                // Owner is longtext on MySQL, whose index takes a prefix length.
                oracle.Scope.Ddl(
                    "CREATE UNIQUE INDEX \"IX_Accounts_Owner\" ON \"Accounts\" (\"Owner\")",
                    "CREATE UNIQUE INDEX `IX_Accounts_Owner` ON `Accounts` (`Owner`(255))",
                    "ALTER TABLE [Accounts] ALTER COLUMN [Owner] nvarchar(255) NOT NULL; "
                        + "CREATE UNIQUE INDEX [IX_Accounts_Owner] ON [Accounts] ([Owner])"
                ),
                cancellation
            )
            .ConfigureAwait(false);
        Check.True(oracle.Accounts.Any(a => a.Note is null), "the seed holds an account whose Note is NULL");
        Check.True(oracle.Accounts.Any(a => a.Branch is not null), "the seed holds accounts that reference a branch");

        await using (Bank.BankContext bank = oracle.Bank())
            await RefusalsAsync(oracle.Scope, bank, cancellation).ConfigureAwait(false);
        await SeedAsync(oracle, "outside a transaction nothing of a refused statement is applied", cancellation)
            .ConfigureAwait(false);

        await using (Bank.BankContext bank = oracle.Bank())
        {
            await using IDbContextTransaction transaction = await bank
                .Database.BeginTransactionAsync(cancellation)
                .ConfigureAwait(false);
            bank.Holders.Add(new Bank.Holder { Name = "Fay" });
            Check.Equal(1, await bank.SaveChangesAsync(cancellation).ConfigureAwait(false), "the save before the refusals");
            await RefusalsAsync(oracle.Scope, bank, cancellation).ConfigureAwait(false);
            List<Bank.Account> inside = await bank
                .Accounts.AsNoTracking()
                .OrderBy(a => a.Id)
                .ToListAsync(cancellation)
                .ConfigureAwait(false);
            BankOracle.SameRows(
                oracle.Accounts.Select(a => (a.Id, a.Owner)),
                inside.Select(a => (a.Id, a.Owner)),
                "the transaction sees nothing of a refused statement"
            );
            Check.Equal(
                oracle.Branches.Count,
                await bank.Branches.CountAsync(cancellation).ConfigureAwait(false),
                "the transaction still sees every branch"
            );
            bank.Holders.Add(new Bank.Holder { Name = "Gus" });
            Check.Equal(1, await bank.SaveChangesAsync(cancellation).ConfigureAwait(false), "the save after the refusals");
            await transaction.CommitAsync(cancellation).ConfigureAwait(false);
        }
        await SeedAsync(oracle, "the commit applied nothing of a refused statement", cancellation).ConfigureAwait(false);
        await using (Bank.BankContext other = oracle.Bank())
        {
            List<Bank.Holder> holders = await other.Holders.AsNoTracking().ToListAsync(cancellation).ConfigureAwait(false);
            BankOracle.SameRows(["Fay", "Gus"], holders.Select(h => h.Name), "the commit kept both saves");
        }
    }

    public static async Task Tokens(DatabaseServer server, CancellationToken cancellation)
    {
        await using BankOracle oracle = await BankOracle.CreateAsync(server, cancellation).ConfigureAwait(false);

        await using (Bank.BankContext reader = oracle.Bank())
        {
            Bank.Document old = await FindAsync(reader.Documents, 1, cancellation).ConfigureAwait(false);
            uint seeded = old.Version;
            string title = "Charter, in bulk";
            await using (Bank.BankContext writer = oracle.Bank())
            {
                int changed = await writer
                    .Documents.Where(d => d.Id == 1)
                    .ExecuteUpdateAsync(set => set.SetProperty(d => d.Title, title), cancellation)
                    .ConfigureAwait(false);
                Check.Equal(1, changed, "the bulk update of the document");
            }
            Bank.Document row = (await oracle.ReadDocumentsAsync(cancellation).ConfigureAwait(false)).Single(d => d.Id == 1);
            Check.True(row.Version != seeded, "the bulk update changed the document's row version");
            old.Title = "Charter, stale";
            DbUpdateConcurrencyException conflict = await Check
                .ThrowsAsync<DbUpdateConcurrencyException>(
                    () => reader.SaveChangesAsync(cancellation),
                    "a save of a document a bulk update changed"
                )
                .ConfigureAwait(false);
            Check.True(
                conflict.Entries.Count == 1 && ReferenceEquals(conflict.Entries[0].Entity, old),
                "the conflict names the document"
            );
            Check.Equal(
                title,
                (await oracle.ReadDocumentsAsync(cancellation).ConfigureAwait(false)).Single(d => d.Id == 1).Title,
                "the row keeps the bulk update's title"
            );
        }

        await using (Bank.BankContext reader = oracle.Bank())
        {
            Bank.Account old = await FindAsync(reader.Accounts, 1, cancellation).ConfigureAwait(false);
            int id = old.Id;
            int version = old.Version;
            decimal rate = 1.5m;
            await using Bank.BankContext writer = oracle.Bank();

            int changed = await writer
                .Accounts.Where(a => a.Id == id)
                .ExecuteUpdateAsync(set => set.SetProperty(a => a.Balance, a => a.Balance * rate), cancellation)
                .ConfigureAwait(false);
            Check.Equal(1, changed, "the bulk update of the account");
            Bank.Account row = (await oracle.ReadAccountsAsync(cancellation).ConfigureAwait(false)).Single(a => a.Id == id);
            Check.Equal(version, row.Version, "a bulk update that sets no Version leaves it");
            Check.Equal(old.Balance * rate, row.Balance, "the account's Balance after the bulk update");
            old.Note = "saved over the bulk update";
            Check.Equal(
                1,
                await reader.SaveChangesAsync(cancellation).ConfigureAwait(false),
                "a save holding the unchanged Version succeeds"
            );

            changed = await writer
                .Accounts.Where(a => a.Id == id && a.Version == version)
                .ExecuteUpdateAsync(
                    set => set.SetProperty(a => a.Balance, a => a.Balance + 1m).SetProperty(a => a.Version, a => a.Version + 1),
                    cancellation
                )
                .ConfigureAwait(false);
            Check.Equal(1, changed, "a bulk update filtered on the current Version");
            row = (await oracle.ReadAccountsAsync(cancellation).ConfigureAwait(false)).Single(a => a.Id == id);
            Check.Equal(version + 1, row.Version, "a SetProperty on Version changes it");

            changed = await writer
                .Accounts.Where(a => a.Id == id && a.Version == version)
                .ExecuteUpdateAsync(
                    set => set.SetProperty(a => a.Balance, a => a.Balance + 1m).SetProperty(a => a.Version, a => a.Version + 1),
                    cancellation
                )
                .ConfigureAwait(false);
            Check.Equal(0, changed, "a bulk update filtered on a stale Version changes no row and throws nothing");
            Bank.Account after = (await oracle.ReadAccountsAsync(cancellation).ConfigureAwait(false)).Single(a => a.Id == id);
            Check.Equal(row.Balance, after.Balance, "the stale statement left the Balance");
            Check.Equal(row.Version, after.Version, "the stale statement left the Version");

            old.Note = "stale";
            await Check
                .ThrowsAsync<DbUpdateConcurrencyException>(
                    () => reader.SaveChangesAsync(cancellation),
                    "a save holding the Version a bulk update replaced"
                )
                .ConfigureAwait(false);
        }
    }

    public static async Task Between_savepoints(DatabaseServer server, CancellationToken cancellation)
    {
        await using BankOracle oracle = await BankOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        string note = "between";
        decimal bonus = 5m;
        int kept = oracle.Accounts[0].Id;

        await using (Bank.BankContext bank = oracle.Bank())
        {
            await using IDbContextTransaction transaction = await bank
                .Database.BeginTransactionAsync(cancellation)
                .ConfigureAwait(false);
            await transaction.CreateSavepointAsync("a", cancellation).ConfigureAwait(false);
            int changed = await bank
                .Accounts.ExecuteUpdateAsync(set => set.SetProperty(a => a.Note, note), cancellation)
                .ConfigureAwait(false);
            Check.Equal(oracle.Accounts.Count, changed, "the bulk update after the savepoint");
            int removed = await bank.Entries.ExecuteDeleteAsync(cancellation).ConfigureAwait(false);
            Check.Equal(oracle.Entries.Count, removed, "the bulk delete after the savepoint");
            List<Bank.Account> inside = await bank.Accounts.AsNoTracking().ToListAsync(cancellation).ConfigureAwait(false);
            Check.True(inside.All(a => a.Note == note), "the transaction reads the bulk update");

            await transaction.RollbackToSavepointAsync("a", cancellation).ConfigureAwait(false);
            inside = await bank.Accounts.AsNoTracking().ToListAsync(cancellation).ConfigureAwait(false);
            BankOracle.SameRows(
                oracle.Accounts.Select(a => (a.Id, a.Note)),
                inside.Select(a => (a.Id, a.Note)),
                "the rollback to the savepoint undid the bulk update"
            );
            Check.Equal(
                oracle.Entries.Count,
                await bank.Entries.CountAsync(cancellation).ConfigureAwait(false),
                "the rollback to the savepoint undid the bulk delete"
            );

            changed = await bank
                .Accounts.Where(a => a.Id == kept)
                .ExecuteUpdateAsync(set => set.SetProperty(a => a.Balance, a => a.Balance + bonus), cancellation)
                .ConfigureAwait(false);
            Check.Equal(1, changed, "the transaction's next bulk statement");
            bank.Holders.Add(new Bank.Holder { Name = "Fay" });
            Check.Equal(1, await bank.SaveChangesAsync(cancellation).ConfigureAwait(false), "the transaction's next save");
            await transaction.CommitAsync(cancellation).ConfigureAwait(false);
        }

        List<Bank.Account> committed = await oracle.ReadAccountsAsync(cancellation).ConfigureAwait(false);
        BankOracle.SameRows(
            oracle.Accounts.Select(a => (a.Id, a.Note, Balance: a.Id == kept ? a.Balance + bonus : a.Balance)),
            committed.Select(a => (a.Id, a.Note, a.Balance)),
            "the commit kept the later bulk statement only"
        );
        Check.Equal(
            oracle.Entries.Count,
            (await oracle.ReadEntriesAsync(cancellation).ConfigureAwait(false)).Count,
            "the commit kept every entry"
        );
        await using Bank.BankContext other = oracle.Bank();
        List<Bank.Holder> holders = await other.Holders.AsNoTracking().ToListAsync(cancellation).ConfigureAwait(false);
        BankOracle.SameRows(["Fay"], holders.Select(h => h.Name), "the commit kept the save");
    }

    // The three refusals of the server, each a DatabaseServerException with its SQLSTATE (elsewhere its error number, since
    // there SQLSTATE 23000 covers every integrity violation) and never a DbUpdateException.
    private static async Task RefusalsAsync(ServerScope scope, Bank.BankContext bank, CancellationToken cancellation)
    {
        string owner = "same";
        await RefusedAsync(
                scope,
                ("23505", 1062, 2601),
                () => bank.Accounts.ExecuteUpdateAsync(set => set.SetProperty(a => a.Owner, owner), cancellation),
                "two accounts set to one unique Owner"
            )
            .ConfigureAwait(false);
        await RefusedAsync(
                scope,
                ("23502", 1048, 515),
                () => bank.Accounts.ExecuteUpdateAsync(set => set.SetProperty(a => a.Owner, a => a.Note!), cancellation),
                "a NULL into Owner"
            )
            .ConfigureAwait(false);
        await RefusedAsync(
                scope,
                ("23503", 1451, 547),
                () => bank.Branches.ExecuteDeleteAsync(cancellation),
                "a delete of branches accounts reference"
            )
            .ConfigureAwait(false);
    }

    private static async Task RefusedAsync(
        ServerScope scope,
        (string SqlState, int MySqlError, int SqlServerError) expected,
        Func<Task<int>> statement,
        string what
    )
    {
        Exception? thrown = null;
        try
        {
            await statement().ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            thrown = exception;
        }
        Check.True(thrown is not null, $"{what} throws");
        Check.Equal(typeof(DatabaseServerException), thrown!.GetType(), $"{what}: the exception is the driver's own");
        var refusal = (DatabaseServerException)thrown;
        SavingFailures.CheckError(scope, refusal, expected.SqlState, expected.MySqlError, expected.SqlServerError, what);
    }

    // The accounts, entries and branches another session reads are the seed's.
    private static async Task SeedAsync(BankOracle oracle, string what, CancellationToken cancellation)
    {
        BankOracle.SameRows(
            oracle.Accounts.Select(a => (a.Id, a.Owner, a.Balance, a.Note, a.BranchId, a.Version)),
            (await oracle.ReadAccountsAsync(cancellation).ConfigureAwait(false)).Select(a =>
                (a.Id, a.Owner, a.Balance, a.Note, a.BranchId, a.Version)
            ),
            $"{what}: the accounts"
        );
        BankOracle.SameRows(
            oracle.Entries.Select(e => (e.Id, e.AccountId, e.Amount)),
            (await oracle.ReadEntriesAsync(cancellation).ConfigureAwait(false)).Select(e => (e.Id, e.AccountId, e.Amount)),
            $"{what}: the entries"
        );
        await using Bank.BankContext other = oracle.Bank();
        Check.Equal(
            oracle.Branches.Count,
            await other.Branches.CountAsync(cancellation).ConfigureAwait(false),
            $"{what}: the branches"
        );
    }

    private static async Task<TEntity> FindAsync<TEntity>(DbSet<TEntity> set, int id, CancellationToken cancellation)
        where TEntity : class =>
        await set.FindAsync([id], cancellation).ConfigureAwait(false)
        ?? throw new BehaviourFailedException($"{typeof(TEntity).Name} {id} is not found");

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
                    (bank.Accounts.FromSqlRaw(oracle.Scope.Quoted("SELECT * FROM \"Accounts\"")))
                        .Where(a => a.Id == id)
                        .ExecuteUpdateAsync(set => set.SetProperty(a => a.Balance, a => a.Balance * rate), cancellation),
                "the keyed statement over a FromSql root",
                cancellation
            )
            .ConfigureAwait(false);
        Check.Equal(1, changed, "the count of the keyed statement over a FromSql root");
        rows = await oracle.ReadAccountsAsync(cancellation).ConfigureAwait(false);
        // InnoDB reads the derived table of a multi-table UPDATE with a locking read, after the lock is released, and so does
        // SQL Server, which keeps no snapshot under READ COMMITTED here.
        if (oracle.Scope.By(postgres: false, mysql: true, sqlserver: true))
            Check.Equal(
                (old + Held) * rate,
                rows.Single(a => a.Id == id).Balance,
                "over a FromSql root the set value reads the root's row as committed when the lock is released"
            );
        else
            Check.Equal(
                old * rate,
                rows.Single(a => a.Id == id).Balance,
                "over a FromSql root the set value reads the root's snapshot, so the other session's change is lost"
            );
    }

    // What the holding session adds to the locked account's Balance.
    private const decimal Held = 100m;

    // Runs `statement` in a user transaction of its own context while another session holds an uncommitted update of
    // account `id`: waits until the statement's session waits on a lock, commits the other session, then the statement's
    // transaction. The watcher is outside a transaction, so each poll reads a fresh pg_stat_activity. MySQL shows no lock
    // wait to a user without PROCESS, but a user sees its own sessions in PROCESSLIST: the statement is still running a
    // query while the other session holds the row, and InnoDB's update cannot finish before it takes the row's lock.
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
        ServerScope scope = oracle.Scope;
        long pid = scope.By(postgres: true, mysql: false, sqlserver: false)
            ? (
                await bank
                    .Database.SqlQuery<int>($"SELECT pg_backend_pid() AS \"Value\"")
                    .ToListAsync(cancellation)
                    .ConfigureAwait(false)
            ).Single()
            : (
                await bank
                    .Database.SqlQueryRaw<long>(
                        scope.Ddl("", "SELECT CAST(CONNECTION_ID() AS SIGNED) AS Value", "SELECT CAST(@@SPID AS bigint) AS Value")
                    )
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
                                scope.Quoted(
                                    string.Create(
                                        CultureInfo.InvariantCulture,
                                        $"UPDATE \"Accounts\" SET \"Balance\" = \"Balance\" + {Held} WHERE \"Id\" = {id}"
                                    )
                                )
                            )
                            .ExecuteAsync(cancellation)
                            .ConfigureAwait(false);
                        running = statement(bank);

                        string session = pid.ToString(CultureInfo.InvariantCulture);
                        string waiting = scope.Ddl(
                            $"SELECT count(*) FROM pg_stat_activity WHERE pid = {session} AND wait_event_type = 'Lock'",
                            $"SELECT count(*) FROM information_schema.PROCESSLIST WHERE ID = {session} AND COMMAND <> 'Sleep'",
                            $"SELECT count(*) FROM sys.dm_exec_requests WHERE session_id = {session} AND blocking_session_id <> 0"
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

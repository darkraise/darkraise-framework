#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL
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
            Check.True(
                (await oracle.ReadAccountsAsync(cancellation).ConfigureAwait(false)).All(a => a.Owner != Owner),
                "another session sees nothing of the open transaction"
            );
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
                    "CREATE UNIQUE INDEX `IX_Accounts_Owner` ON `Accounts` (`Owner`(255))"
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

    // The three refusals of the server, each a DatabaseServerException with its SQLSTATE (MySQL: its error number, since
    // its SQLSTATE 23000 covers every integrity violation) and never a DbUpdateException.
    private static async Task RefusalsAsync(ServerScope scope, Bank.BankContext bank, CancellationToken cancellation)
    {
        string owner = "same";
        await RefusedAsync(
                scope,
                ("23505", 1062),
                () => bank.Accounts.ExecuteUpdateAsync(set => set.SetProperty(a => a.Owner, owner), cancellation),
                "two accounts set to one unique Owner"
            )
            .ConfigureAwait(false);
        await RefusedAsync(
                scope,
                ("23502", 1048),
                () => bank.Accounts.ExecuteUpdateAsync(set => set.SetProperty(a => a.Owner, a => a.Note!), cancellation),
                "a NULL into Owner"
            )
            .ConfigureAwait(false);
        await RefusedAsync(
                scope,
                ("23503", 1451),
                () => bank.Branches.ExecuteDeleteAsync(cancellation),
                "a delete of branches accounts reference"
            )
            .ConfigureAwait(false);
    }

    private static async Task RefusedAsync(
        ServerScope scope,
        (string SqlState, int MySqlError) expected,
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
        if (scope.Provider == "mysql")
            Check.Equal(expected.MySqlError, refusal.ErrorNumber, $"{what}: the error number");
        else
            Check.Equal(expected.SqlState, refusal.SqlState, $"{what}: the SQLSTATE");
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
}
#endif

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
    private const string NotHeld = "The transaction holds no savepoint with that name.";

    public static async Task Rollback_and_release(DatabaseServer server, CancellationToken cancellation)
    {
        await using BankOracle oracle = await BankOracle.CreateAsync(server, cancellation).ConfigureAwait(false);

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

            await AddAsync(bank, "Pat", cancellation).ConfigureAwait(false);
            await transaction.CommitAsync(cancellation).ConfigureAwait(false);
        }
        await CommittedAsync(oracle, ["Fay", "Ivy", "Jo", "Kim", "Lee", "Pat"], "the third transaction's commit", cancellation)
            .ConfigureAwait(false);
    }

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

    public static async Task Saves_between_savepoints(DatabaseServer server, CancellationToken cancellation)
    {
        await using BankOracle oracle = await BankOracle.CreateAsync(server, cancellation).ConfigureAwait(false);
        await using Bank.BankContext bank = oracle.Bank();
        Bank.Account ann = await FindAsync(bank.Accounts, 1, cancellation).ConfigureAwait(false);
        Bank.Document charter = await FindAsync(bank.Documents, 1, cancellation).ConfigureAwait(false);
        uint seededVersion = charter.Version;

        await using (
            IDbContextTransaction transaction = await bank.Database.BeginTransactionAsync(cancellation).ConfigureAwait(false)
        )
        {
            await transaction.CreateSavepointAsync("a", cancellation).ConfigureAwait(false);
            var fay = new Bank.Holder { Name = "Fay" };
            bank.Holders.Add(fay);
            ann.Balance = 90m;
            ann.Version++;
            charter.Title = "Charter, revised";
            Check.Equal(3, await bank.SaveChangesAsync(cancellation).ConfigureAwait(false), "the save after the savepoint");
            int key = fay.Id;
            uint savedVersion = charter.Version;
            Check.True(key > 0 && savedVersion != seededVersion, "the save read the key and the row version back");

            await transaction.RollbackToSavepointAsync("a", cancellation).ConfigureAwait(false);
            await HoldersAsync(bank, [], "the rolled back save's row is gone", cancellation).ConfigureAwait(false);
            Check.Equal(
                (EntityState.Unchanged, key),
                (bank.Entry(fay).State, fay.Id),
                "the entity the rolled back save inserted stays tracked with its key"
            );
            Check.Equal(
                (90m, 1, "Charter, revised", savedVersion),
                (ann.Balance, ann.Version, charter.Title, charter.Version),
                "the entities keep the rolled back save's values and tokens"
            );

            await AddAsync(bank, "Gus", cancellation).ConfigureAwait(false);
            await HoldersAsync(bank, ["Gus"], "the next save after the rollback", cancellation).ConfigureAwait(false);

            ann.Balance = 80m;
            ann.Version++;
            DbUpdateConcurrencyException account = await Check
                .ThrowsAsync<DbUpdateConcurrencyException>(
                    () => bank.SaveChangesAsync(cancellation),
                    "a save of the account the rolled back save updated"
                )
                .ConfigureAwait(false);
            Check.True(
                account.Entries.Count == 1 && ReferenceEquals(account.Entries[0].Entity, ann),
                "the conflict names the account"
            );
            await bank.Entry(ann).ReloadAsync(cancellation).ConfigureAwait(false);
            Check.Equal((100m, 0), (ann.Balance, ann.Version), "the reloaded account holds the row the rollback restored");
            ann.Balance = 80m;
            ann.Version++;
            Check.Equal(1, await bank.SaveChangesAsync(cancellation).ConfigureAwait(false), "the reloaded account saves");

            charter.Title = "Charter, again";
            DbUpdateConcurrencyException document = await Check
                .ThrowsAsync<DbUpdateConcurrencyException>(
                    () => bank.SaveChangesAsync(cancellation),
                    "a save of the document the rolled back save updated"
                )
                .ConfigureAwait(false);
            Check.True(
                document.Entries.Count == 1 && ReferenceEquals(document.Entries[0].Entity, charter),
                "the conflict names the document"
            );
            await bank.Entry(charter).ReloadAsync(cancellation).ConfigureAwait(false);
            Check.Equal(
                ("Charter", seededVersion),
                (charter.Title, charter.Version),
                "the reloaded document holds the row the rollback restored"
            );
            charter.Title = "Charter, again";
            Check.Equal(1, await bank.SaveChangesAsync(cancellation).ConfigureAwait(false), "the reloaded document saves");

            await transaction.CreateSavepointAsync("b", cancellation).ConfigureAwait(false);
            string note = "raw";
            Check.Equal(
                1,
                await bank
                    .Database.ExecuteSqlAsync($"UPDATE \"Accounts\" SET \"Note\" = {note} WHERE \"Id\" = {2}", cancellation)
                    .ConfigureAwait(false),
                "the statement between the savepoint and the rollback"
            );
            Check.Equal("raw", await NoteAsync(bank, 2, cancellation).ConfigureAwait(false), "the statement's row");
            await transaction.RollbackToSavepointAsync("b", cancellation).ConfigureAwait(false);
            Check.True(await NoteAsync(bank, 2, cancellation).ConfigureAwait(false) is null, "the statement is undone");
            Check.Equal(
                1,
                await bank
                    .Database.ExecuteSqlAsync($"UPDATE \"Accounts\" SET \"Note\" = {note} WHERE \"Id\" = {4}", cancellation)
                    .ConfigureAwait(false),
                "a statement after the rollback"
            );
            await transaction.CommitAsync(cancellation).ConfigureAwait(false);
        }

        await CommittedAsync(oracle, ["Gus"], "the committed holders", cancellation).ConfigureAwait(false);
        List<Bank.Account> accounts = await oracle.ReadAccountsAsync(cancellation).ConfigureAwait(false);
        BankOracle.SameRows(
            [
                ("Ann", 80m, "vip", 1),
                ("Bob", 250.5m, null, 0),
                ("Cid", 0m, "dormant", 0),
                ("Dee", 75m, "raw", 0),
                ("Eve", 10m, null, 0),
            ],
            accounts.Select(a => (a.Owner, a.Balance, a.Note, a.Version)),
            "the committed accounts"
        );
        Bank.Document saved = (await oracle.ReadDocumentsAsync(cancellation).ConfigureAwait(false))[0];
        Check.Equal(("Charter, again", charter.Version), (saved.Title, saved.Version), "the committed document");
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

    private static async Task<string?> NoteAsync(Bank.BankContext bank, int id, CancellationToken cancellation) =>
        (await bank.Accounts.AsNoTracking().ToListAsync(cancellation).ConfigureAwait(false)).Single(a => a.Id == id).Note;

    private static async Task<TEntity> FindAsync<TEntity>(DbSet<TEntity> set, int id, CancellationToken cancellation)
        where TEntity : class =>
        await set.FindAsync([id], cancellation).ConfigureAwait(false)
        ?? throw new BehaviourFailedException($"{typeof(TEntity).Name} {id} is not found");
}
#endif
